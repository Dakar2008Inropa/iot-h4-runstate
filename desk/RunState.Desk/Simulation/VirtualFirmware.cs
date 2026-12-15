using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace RunState.Desk.Simulation;

/// <summary>
/// Tiny TCP twin of the ESP firmware (protocol v1).
/// Bridge/Desk connect to tcp://127.0.0.1:5180 — no hardware needed.
/// </summary>
public sealed class VirtualFirmware : IDisposable
{
    public const int DefaultPort = 5180;

    public int Port { get; private set; } = DefaultPort;

    static readonly string[] Roles =
        ["RED", "GREEN", "RGB1_R", "RGB1_G", "RGB1_B", "RGB2_R", "RGB2_G", "RGB2_B"];

    static readonly int[] AllowedPins =
        [4, 13, 14, 16, 17, 18, 19, 21, 22, 23, 25, 26, 27, 32, 33];

    static readonly Dictionary<string, int> Defaults = new()
    {
        ["RED"] = 26, ["GREEN"] = 25,
        // RGB1 red die dead; blue wired to D14 on breadboard.
        ["RGB1_R"] = 0, ["RGB1_G"] = 27, ["RGB1_B"] = 14,
        ["RGB2_R"] = 33, ["RGB2_G"] = 18, ["RGB2_B"] = 19,
    };

    readonly object _gate = new();
    TcpListener? _listener;
    CancellationTokenSource? _cts;
    Task? _loop;

    static readonly Dictionary<string, string> NamedToHex = new(StringComparer.OrdinalIgnoreCase)
    {
        ["RED"] = "FF0000", ["GREEN"] = "00FF00", ["BLUE"] = "0000FF",
        ["YELLOW"] = "FFDC00", ["ORANGE"] = "FF7800", ["CYAN"] = "00DCFF",
        ["MAGENTA"] = "C800FF", ["PURPLE"] = "C800FF", ["PINK"] = "FF50A0",
        ["WHITE"] = "FFFFFF",
    };

    string _state = "IDLE";
    Dictionary<string, int> _pins = new(Defaults);
    Dictionary<string, int>? _nvs; // null = FROM=DEFAULT
    // Discrete RGB defaults blue-locked; STRIP unlocks free colors.
    string _rgb1 = "0000FF";
    string _rgb2 = "0000FF";
    string _mode = "SEQ"; // SEQ | SYNC
    string _middle = "RGB"; // RGB | STRIP
    int _runMs = 800;
    int _failMs = 700;
    int _redPwm = 255;
    int _greenPwm = 255;
    (string rgb1, string rgb2, string mode, string middle, int runMs, int failMs, int redPwm, int greenPwm)? _lightNvs;

    public bool IsRunning => _listener is not null;

    public void Start(int? port = null)
    {
        if (port is int p && p is >= 1 and <= 65535)
            Port = p;

        if (_listener is not null) return;

        _listener = new TcpListener(IPAddress.Loopback, Port);
        _listener.Start();
        _cts = new CancellationTokenSource();
        _loop = Task.Run(() => AcceptLoop(_cts.Token));
    }

    public void Stop()
    {
        _cts?.Cancel();
        try { _listener?.Stop(); } catch { /* ignore */ }
        _listener = null;
        try { _loop?.Wait(1000); } catch { /* ignore */ }
        _cts?.Dispose();
        _cts = null;
        _loop = null;
    }

    /// <summary>Restart listener on a new TCP port (Simulator).</summary>
    public void Restart(int port)
    {
        Stop();
        Port = port is >= 1 and <= 65535 ? port : DefaultPort;
        Start();
    }

    public void Dispose() => Stop();

    async Task AcceptLoop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient? client = null;
            try
            {
                client = await _listener!.AcceptTcpClientAsync(ct);
                // One client at a time — Bridge release/attach reconnects here.
                await HandleClient(client, ct);
            }
            catch (OperationCanceledException) { break; }
            catch
            {
                try { client?.Dispose(); } catch { /* ignore */ }
                await Task.Delay(200, ct).ConfigureAwait(false);
            }
        }
    }

    async Task HandleClient(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            await using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII);
            await using var writer = new StreamWriter(stream, Encoding.ASCII) { NewLine = "\n", AutoFlush = true };

            await writer.WriteLineAsync("READY RunState/1.0 HW=SIM ID=SIM000000001");

            while (!ct.IsCancellationRequested && client.Connected)
            {
                string? line;
                try { line = await reader.ReadLineAsync(ct); }
                catch { break; }
                if (line is null) break;

                line = line.Trim();
                if (line.Length == 0 || line.StartsWith('#')) continue;

                var reply = HandleLine(line);
                await writer.WriteLineAsync(reply);
            }
        }
    }

    string HandleLine(string line)
    {
        lock (_gate)
        {
            if (line.Length > 32)
                return "ERR TOO_LONG";

            if (line == "PING")
                return $"PONG RunState/1.0 HW=SIM ID=SIM000000001 STATE={_state}";

            if (line is "IDLE" or "RUNNING" or "OK" or "FAIL")
            {
                _state = line;
                return $"ACK {line}";
            }

            if (line == "GETPINS")
            {
                if (_state != "IDLE") return "ERR BUSY";
                var parts = Roles.Select(r => $"{r}={_pins[r]}");
                var from = _nvs is null ? "DEFAULT" : "NVS";
                return "PINS " + string.Join(' ', parts) + $" FROM={from}";
            }

            if (line.StartsWith("SETPIN ", StringComparison.Ordinal))
            {
                if (_state != "IDLE") return "ERR BUSY";
                var bits = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (bits.Length != 3) return "ERR UNKNOWN_COMMAND";
                var role = bits[1];
                if (!Defaults.ContainsKey(role)) return "ERR BAD_ROLE";
                if (!int.TryParse(bits[2], out var gpio)) return "ERR BAD_PIN";
                // 0 = unused. Else allow-list. Steal: other roles on same GPIO → 0.
                if (gpio != 0 && !AllowedPins.Contains(gpio)) return "ERR BAD_PIN";
                if (gpio != 0)
                {
                    foreach (var key in _pins.Keys.ToList())
                    {
                        if (key != role && _pins[key] == gpio) _pins[key] = 0;
                    }
                }
                _pins[role] = gpio;
                return "ACK SETPIN";
            }

            if (line == "SAVEPINS")
            {
                if (_state != "IDLE") return "ERR BUSY";
                _nvs = new Dictionary<string, int>(_pins);
                return "ACK SAVEPINS";
            }

            if (line == "LOADPINS")
            {
                if (_state != "IDLE") return "ERR BUSY";
                _pins = _nvs is null ? new Dictionary<string, int>(Defaults) : new Dictionary<string, int>(_nvs);
                return "ACK LOADPINS";
            }

            if (line == "RESETPINS")
            {
                if (_state != "IDLE") return "ERR BUSY";
                _nvs = null;
                _pins = new Dictionary<string, int>(Defaults);
                return "ACK RESETPINS";
            }

            if (line == "TEST OFF" || line.StartsWith("TEST ", StringComparison.Ordinal))
            {
                if (_state != "IDLE") return "ERR BUSY";
                if (line != "TEST OFF")
                {
                    var role = line["TEST ".Length..].Trim();
                    // RGB1/RGB2 = composite lamp-test (whole LED); else single pin role.
                    if (role is not ("RGB1" or "RGB2") && !Defaults.ContainsKey(role))
                        return "ERR BAD_ROLE";
                }
                return "ACK TEST";
            }

            if (line == "GETLIGHT")
            {
                if (_state != "IDLE") return "ERR BUSY";
                var from = _lightNvs is null ? "DEFAULT" : "NVS";
                return $"LIGHT {_rgb1} {_rgb2} {_mode} MIDDLE={_middle} RUNMS={_runMs} FAILMS={_failMs} REDPWM={_redPwm} GREENPWM={_greenPwm} FROM={from}";
            }

            if (line.StartsWith("SETLIGHT ", StringComparison.Ordinal))
            {
                if (_state != "IDLE") return "ERR BUSY";
                var bits = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (bits.Length != 3) return "ERR UNKNOWN_COMMAND";
                if (bits[1] is "RGB1" or "RGB2")
                {
                    if (!TryParseColor(bits[2], out var hex)) return "ERR BAD_COLOR";
                    // Discrete RGB: blue lock — keep blue byte as brightness, zero R/G.
                    if (_middle == "RGB")
                        hex = "0000" + (hex.Length >= 6 ? hex[^2..] : "FF");
                    if (bits[1] == "RGB1") _rgb1 = hex; else _rgb2 = hex;
                    return "ACK SETLIGHT";
                }
                if (bits[1] == "MODE")
                {
                    if (bits[2] is not ("SEQ" or "SYNC")) return "ERR BAD_MODE";
                    _mode = bits[2];
                    return "ACK SETLIGHT";
                }
                if (bits[1] == "MIDDLE")
                {
                    if (bits[2] is not ("RGB" or "STRIP")) return "ERR BAD_MIDDLE";
                    _middle = bits[2];
                    if (_middle == "RGB")
                    {
                        var b1 = _rgb1.Length >= 6 ? _rgb1[^2..] : "FF";
                        var b2 = _rgb2.Length >= 6 ? _rgb2[^2..] : "FF";
                        if (b1 == "00") b1 = "FF";
                        if (b2 == "00") b2 = "FF";
                        _rgb1 = "0000" + b1;
                        _rgb2 = "0000" + b2;
                    }
                    return "ACK SETLIGHT";
                }
                if (bits[1] is "RUNMS" or "FAILMS")
                {
                    if (!int.TryParse(bits[2], out var ms) || ms < 100 || ms > 5000)
                        return "ERR BAD_PERIOD";
                    if (bits[1] == "RUNMS") _runMs = ms; else _failMs = ms;
                    return "ACK SETLIGHT";
                }
                if (bits[1] is "REDPWM" or "GREENPWM")
                {
                    if (!int.TryParse(bits[2], out var duty) || duty < 0 || duty > 255)
                        return "ERR BAD_DUTY";
                    if (bits[1] == "REDPWM") _redPwm = duty; else _greenPwm = duty;
                    return "ACK SETLIGHT";
                }
                return "ERR UNKNOWN_COMMAND";
            }

            if (line == "SAVELIGHT")
            {
                if (_state != "IDLE") return "ERR BUSY";
                _lightNvs = (_rgb1, _rgb2, _mode, _middle, _runMs, _failMs, _redPwm, _greenPwm);
                return "ACK SAVELIGHT";
            }

            if (line == "LOADLIGHT")
            {
                if (_state != "IDLE") return "ERR BUSY";
                if (_lightNvs is { } saved)
                {
                    _middle = saved.middle;
                    _mode = saved.mode;
                    _runMs = saved.runMs;
                    _failMs = saved.failMs;
                    _redPwm = saved.redPwm;
                    _greenPwm = saved.greenPwm;
                    if (_middle == "RGB")
                    {
                        var b1 = saved.rgb1.Length >= 6 ? saved.rgb1[^2..] : "FF";
                        var b2 = saved.rgb2.Length >= 6 ? saved.rgb2[^2..] : "FF";
                        _rgb1 = "0000" + b1;
                        _rgb2 = "0000" + b2;
                    }
                    else
                    {
                        _rgb1 = saved.rgb1;
                        _rgb2 = saved.rgb2;
                    }
                }
                else
                {
                    _rgb1 = "0000FF";
                    _rgb2 = "0000FF";
                    _mode = "SEQ";
                    _middle = "RGB";
                    _runMs = 800;
                    _failMs = 700;
                    _redPwm = 255;
                    _greenPwm = 255;
                }
                return "ACK LOADLIGHT";
            }

            if (line == "RESETLIGHT")
            {
                if (_state != "IDLE") return "ERR BUSY";
                _lightNvs = null;
                _rgb1 = "0000FF";
                _rgb2 = "0000FF";
                _mode = "SEQ";
                _middle = "RGB";
                _runMs = 800;
                _failMs = 700;
                _redPwm = 255;
                _greenPwm = 255;
                return "ACK RESETLIGHT";
            }

            return "ERR UNKNOWN_COMMAND";
        }
    }

    static bool TryParseColor(string token, out string hex)
    {
        hex = "";
        if (NamedToHex.TryGetValue(token, out var named))
        {
            hex = named;
            return true;
        }
        if (token.Length != 6) return false;
        foreach (var c in token)
        {
            var ok = (c >= '0' && c <= '9') || (c >= 'A' && c <= 'F') || (c >= 'a' && c <= 'f');
            if (!ok) return false;
        }
        hex = token.ToUpperInvariant();
        return true;
    }
}

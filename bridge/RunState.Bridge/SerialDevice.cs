using System.IO.Ports;
using System.Net.Sockets;
using System.Text;

namespace RunState.Bridge;

/// <summary>
/// One device link: COM or tcp://host:port.
/// Open → wait READY → send line → wait ACK (500 ms).
/// If attached and lost, reconnect every 5 s and replay last state.
/// </summary>
public sealed class SerialDevice : IDisposable
{
    readonly BridgeOptions _opt;
    readonly TrafficLog _log;
    readonly object _gate = new();

    SerialPort? _com;
    TcpClient? _tcp;
    Stream? _stream;
    CancellationTokenSource? _loopCts;

    public bool Attached { get; private set; } = true;
    public bool Connected { get; private set; }
    public string? Firmware { get; private set; }
    public string ReplayState { get; set; } = "idle";

    public SerialDevice(BridgeOptions opt, TrafficLog log)
    {
        _opt = opt;
        _log = log;
    }

    public void Start()
    {
        _loopCts = new CancellationTokenSource();
        _ = Task.Run(() => LoopAsync(_loopCts.Token));
    }

    public void Attach()
    {
        lock (_gate) Attached = true;
        try { TryOpen(); }
        catch { /* reconnect loop retries */ }
    }

    public void Release()
    {
        lock (_gate)
        {
            Attached = false;
            CloseUnlocked();
        }
    }

    /// <summary>Drop the current link so the loop reopens with the (possibly new) Port.</summary>
    public void Reconnect()
    {
        lock (_gate)
        {
            Firmware = null;
            CloseUnlocked();
        }
        if (!Attached)
            return;
        try { TryOpen(); }
        catch { /* reconnect loop retries */ }
    }

    /// <returns>false if not connected or ACK missing/timeout</returns>
    public bool TrySend(string command)
    {
        lock (_gate)
        {
            if (!Attached || !Connected || _stream is null)
                return false;

            try
            {
                WriteLineUnlocked(command);
                var line = ReadLineUnlocked(TimeSpan.FromMilliseconds(500));
                if (line is null || !line.StartsWith("ACK", StringComparison.Ordinal))
                {
                    MarkLostUnlocked();
                    return false;
                }
                return true;
            }
            catch
            {
                MarkLostUnlocked();
                return false;
            }
        }
    }

    async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            bool wantOpen;
            lock (_gate)
                wantOpen = Attached && !Connected && !string.IsNullOrWhiteSpace(_opt.Port);

            if (wantOpen)
            {
                try { TryOpen(); }
                catch { /* retry later */ }
            }

            try { await Task.Delay(5000, ct); }
            catch (OperationCanceledException) { break; }
        }
    }

    void TryOpen()
    {
        lock (_gate)
        {
            if (!Attached || Connected)
                return;

            CloseUnlocked();
            OpenStreamUnlocked();

            // Prefer READY (boot). If the ESP already booted, fall back to PING/PONG.
            var banner = ReadUntilReadyUnlocked(TimeSpan.FromSeconds(3));
            if (banner is null)
            {
                WriteLineUnlocked("PING");
                banner = ReadLineUnlocked(TimeSpan.FromMilliseconds(800));
            }
            if (banner is null
                || !(banner.StartsWith("READY", StringComparison.Ordinal)
                     || banner.StartsWith("PONG", StringComparison.Ordinal)))
            {
                CloseUnlocked();
                return;
            }

            Firmware = ParseFirmwareBanner(banner);
            Connected = true;

            // After ESP reset / reconnect, push current state again.
            WriteLineUnlocked(ToSerial(ReplayState));
            var ack = ReadLineUnlocked(TimeSpan.FromMilliseconds(500));
            if (ack is null || !ack.StartsWith("ACK", StringComparison.Ordinal))
                MarkLostUnlocked();
        }
    }

    static string ParseFirmwareBanner(string line)
    {
        if (line.StartsWith("READY ", StringComparison.Ordinal))
            return line["READY ".Length..].Trim();
        if (line.StartsWith("PONG ", StringComparison.Ordinal))
        {
            // PONG RunState/1.0 HW=MVP STATE=IDLE
            var rest = line["PONG ".Length..].Trim();
            var stateAt = rest.IndexOf(" STATE=", StringComparison.Ordinal);
            return stateAt > 0 ? rest[..stateAt].Trim() : rest;
        }
        return line;
    }

    void OpenStreamUnlocked()
    {
        var port = _opt.Port.Trim();
        if (port.StartsWith("tcp://", StringComparison.OrdinalIgnoreCase))
        {
            var uri = new Uri(port);
            _tcp = new TcpClient();
            _tcp.Connect(uri.Host, uri.Port);
            _stream = _tcp.GetStream();
            return;
        }

        _com = new SerialPort(port, _opt.BaudRate)
        {
            NewLine = "\n",
            Encoding = Encoding.ASCII,
            ReadTimeout = 3000,
            WriteTimeout = 1000,
            DtrEnable = false,
            RtsEnable = false,
        };
        _com.Open();
        // Pulse RTS so many ESP32 boards reset and emit READY.
        try
        {
            _com.RtsEnable = true;
            Thread.Sleep(50);
            _com.RtsEnable = false;
            Thread.Sleep(100);
        }
        catch { /* some adapters ignore RTS */ }
        _stream = _com.BaseStream;
    }

    string? ReadUntilReadyUnlocked(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            var line = ReadLineUnlocked(deadline - DateTime.UtcNow);
            if (line is not null && line.StartsWith("READY", StringComparison.Ordinal))
                return line;
        }
        return null;
    }

    void WriteLineUnlocked(string line)
    {
        var bytes = Encoding.ASCII.GetBytes(line + "\n");
        _stream!.Write(bytes, 0, bytes.Length);
        _stream.Flush();
        _log.Write("tx", line);
    }

    string? ReadLineUnlocked(TimeSpan timeout)
    {
        if (_stream is null || timeout <= TimeSpan.Zero)
            return null;

        var buf = new List<byte>();
        var deadline = DateTime.UtcNow + timeout;

        while (DateTime.UtcNow < deadline)
        {
            if (!DataAvailable())
            {
                Thread.Sleep(10);
                continue;
            }

            int b;
            try { b = _stream.ReadByte(); }
            catch { return null; }
            if (b < 0)
                return null;
            if (b == '\r')
                continue;
            if (b == '\n')
            {
                var s = Encoding.ASCII.GetString(buf.ToArray()).Trim();
                buf.Clear();
                if (s.Length == 0 || s.StartsWith('#'))
                    continue; // boot noise / firmware log
                _log.Write("rx", s);
                return s;
            }

            buf.Add((byte)b);
            if (buf.Count > 256)
                buf.Clear();
        }
        return null;
    }

    bool DataAvailable()
    {
        if (_com is not null)
            return _com.BytesToRead > 0;
        if (_tcp is not null)
            return _tcp.Available > 0;
        return false;
    }

    void MarkLostUnlocked()
    {
        Connected = false;
        Firmware = null;
        CloseUnlocked();
    }

    void CloseUnlocked()
    {
        Connected = false;
        try { _stream?.Dispose(); } catch { /* ignore */ }
        try { _com?.Dispose(); } catch { /* ignore */ }
        try { _tcp?.Dispose(); } catch { /* ignore */ }
        _stream = null;
        _com = null;
        _tcp = null;
    }

    public static string ToSerial(string restState) => restState.ToUpperInvariant() switch
    {
        "RUNNING" => "RUNNING",
        "OK" => "OK",
        "FAIL" => "FAIL",
        _ => "IDLE",
    };

    public void Dispose()
    {
        _loopCts?.Cancel();
        _loopCts?.Dispose();
        lock (_gate) CloseUnlocked();
    }
}

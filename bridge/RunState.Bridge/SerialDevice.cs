using System.IO.Ports;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging;

namespace RunState.Bridge;

/// <summary>
/// One device link: COM (discovered or cached), or tcp://host:port.
/// Open → wait READY → replay state. If attached and lost, reconnect
/// (USB PnP wake + 5 s fallback). COM is a temporary cache; PreferredDeviceId is sticky.
/// </summary>
public sealed class SerialDevice : IDisposable
{
    readonly BridgeOptions _opt;
    readonly TrafficLog _log;
    readonly ILogger<SerialDevice>? _logger;
    readonly Action? _persist;
    readonly object _gate = new();
    readonly ManualResetEventSlim _wake = new(false);

    SerialPort? _com;
    TcpClient? _tcp;
    Stream? _stream;
    CancellationTokenSource? _loopCts;
    UsbArrivalWatcher? _usbWatcher;
    bool _loggedWaiting;
    string? _lastFailLog;

    public bool Attached { get; private set; } = true;
    public bool Connected { get; private set; }
    public string? Firmware { get; private set; }
    public string? DeviceId { get; private set; }
    public string ReplayState { get; set; } = "idle";

    public SerialDevice(
        BridgeOptions opt,
        TrafficLog log,
        ILogger<SerialDevice>? logger = null,
        Action? persistSettings = null)
    {
        _opt = opt;
        _log = log;
        _logger = logger;
        _persist = persistSettings;
    }

    public void Start()
    {
        _loopCts = new CancellationTokenSource();
        _usbWatcher = new UsbArrivalWatcher(RequestProbe);
        _usbWatcher.Start();
        _ = Task.Run(() => LoopAsync(_loopCts.Token));
    }

    public void RequestProbe()
    {
        lock (_gate)
        {
            // PnP removal: drop link if our cached COM disappeared.
            if (Connected && IsCom(_opt.Port.Trim()))
            {
                var stillThere = SerialPort.GetPortNames()
                    .Any(p => p.Equals(_opt.Port.Trim(), StringComparison.OrdinalIgnoreCase));
                if (!stillThere)
                    MarkLostUnlocked();
            }
        }

        _wake.Set();
    }

    public void Attach()
    {
        lock (_gate) Attached = true;
        RequestProbe();
        try { TryConnect(); }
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
            DeviceId = null;
            CloseUnlocked();
        }
        if (!Attached)
            return;
        RequestProbe();
        try { TryConnect(); }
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
            _wake.Reset();

            bool wantOpen;
            lock (_gate)
                wantOpen = Attached && !Connected;

            if (wantOpen)
            {
                try { TryConnect(); }
                catch (Exception ex)
                {
                    LogFailOnce($"connect failed: {ex.Message}");
                }
            }

            try
            {
                // USB PnP can wake early; 5 s is the sleep/resume fallback.
                _wake.Wait(5000, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    void TryConnect()
    {
        lock (_gate)
        {
            if (!Attached || Connected)
                return;

            CloseUnlocked();

            var port = _opt.Port.Trim();
            if (IsTcp(port))
            {
                if (TryOpenTargetUnlocked(port, preferId: null, out _))
                    OnConnectedUnlocked();
                return;
            }

            if (IsAuto(port))
            {
                if (TryDiscoverUnlocked())
                    OnConnectedUnlocked();
                else
                    LogWaitingOnce();
                return;
            }

            // Cached COMx: try first, then discover (COM may have changed).
            if (IsCom(port))
            {
                if (TryOpenTargetUnlocked(port, _opt.PreferredDeviceId, out var id)
                    && IdAcceptable(id))
                {
                    OnConnectedUnlocked();
                    return;
                }

                CloseUnlocked();
                if (TryDiscoverUnlocked())
                    OnConnectedUnlocked();
                else
                    LogWaitingOnce();
                return;
            }

            // Unknown Port string — treat as auto.
            if (TryDiscoverUnlocked())
                OnConnectedUnlocked();
            else
                LogWaitingOnce();
        }
    }

    bool TryDiscoverUnlocked()
    {
        LogInfo("Device discovery started");
        var candidates = UsbSerialProbe.ListCandidates();
        var likely = candidates.Where(c => c.LikelyEsp).ToList();
        var order = likely.Count > 0 ? likely : candidates;

        foreach (var c in order)
        {
            if (!Attached)
                return false;

            CloseUnlocked();
            if (!TryHandshakeUnlocked(c.Port, requirePreferred: true, out var id, out var firmware))
                continue;

            LogInfo($"RunState device detected on {c.Port} id={id}");
            Firmware = firmware;
            DeviceId = id;
            Connected = true;
            _opt.Port = c.Port;
            if (string.IsNullOrWhiteSpace(_opt.PreferredDeviceId) && !string.IsNullOrWhiteSpace(id))
                _opt.PreferredDeviceId = id!;

            LogInfo($"Device identity verified id={DeviceId} port={c.Port}");
            _persist?.Invoke();
            return true;
        }

        return false;
    }

    bool IdAcceptable(string? id)
    {
        if (string.IsNullOrWhiteSpace(_opt.PreferredDeviceId))
            return true;
        return string.Equals(id, _opt.PreferredDeviceId, StringComparison.OrdinalIgnoreCase);
    }

    bool TryOpenTargetUnlocked(string port, string? preferId, out string? id)
    {
        var ok = TryHandshakeUnlocked(
            port,
            requirePreferred: !string.IsNullOrWhiteSpace(preferId),
            out id,
            out var firmware);
        if (!ok)
            return false;
        if (!IdAcceptable(id))
        {
            CloseUnlocked();
            return false;
        }

        Firmware = firmware;
        DeviceId = id;
        Connected = true;
        return true;
    }

    bool TryHandshakeUnlocked(
        string port,
        bool requirePreferred,
        out string? id,
        out string? firmware)
    {
        id = null;
        firmware = null;
        try
        {
            OpenStreamUnlocked(port);
            var banner = ReadUntilReadyUnlocked(TimeSpan.FromSeconds(2));
            if (banner is null)
            {
                WriteLineUnlocked("PING");
                banner = ReadLineUnlocked(TimeSpan.FromMilliseconds(800));
            }

            if (banner is null || !DeviceIdentity.IsRunStateBanner(banner))
            {
                CloseUnlocked();
                return false;
            }

            firmware = DeviceIdentity.ParseFirmwareBanner(banner);
            if (!DeviceIdentity.LooksLikeRunState(firmware))
            {
                CloseUnlocked();
                return false;
            }

            id = DeviceIdentity.ParseDeviceId(firmware);
            if (requirePreferred
                && !string.IsNullOrWhiteSpace(_opt.PreferredDeviceId)
                && !string.Equals(id, _opt.PreferredDeviceId, StringComparison.OrdinalIgnoreCase))
            {
                CloseUnlocked();
                return false;
            }

            return true;
        }
        catch
        {
            CloseUnlocked();
            return false;
        }
    }

    void OnConnectedUnlocked()
    {
        _loggedWaiting = false;
        _lastFailLog = null;
        LogInfo($"Serial connection established port={_opt.Port} id={DeviceId}");

        WriteLineUnlocked(ToSerial(ReplayState));
        var ack = ReadLineUnlocked(TimeSpan.FromMilliseconds(500));
        if (ack is null || !ack.StartsWith("ACK", StringComparison.Ordinal))
        {
            LogInfo("Communication timeout after connect (replay ACK)");
            MarkLostUnlocked();
        }
    }

    static bool IsTcp(string port) =>
        port.StartsWith("tcp://", StringComparison.OrdinalIgnoreCase);

    static bool IsAuto(string port) =>
        string.IsNullOrWhiteSpace(port)
        || port.Equals("auto", StringComparison.OrdinalIgnoreCase);

    static bool IsCom(string port) =>
        port.StartsWith("COM", StringComparison.OrdinalIgnoreCase);

    void OpenStreamUnlocked(string port)
    {
        if (IsTcp(port))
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
        if (Connected)
            LogInfo($"Device disconnected port={_opt.Port}");
        Connected = false;
        Firmware = null;
        DeviceId = null;
        CloseUnlocked();
        RequestProbe();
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

    void LogWaitingOnce()
    {
        if (_loggedWaiting)
            return;
        _loggedWaiting = true;
        LogInfo("Waiting for RunState device (no match yet)");
    }

    void LogFailOnce(string message)
    {
        if (_lastFailLog == message)
            return;
        _lastFailLog = message;
        LogInfo(message);
    }

    void LogInfo(string message) =>
        _logger?.LogInformation("{Message}", message);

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
        _usbWatcher?.Dispose();
        _wake.Dispose();
        lock (_gate) CloseUnlocked();
    }
}

using System.IO;
using System.IO.Ports;
using System.Net.Sockets;
using System.Text;

namespace RunState.Desk.Services;

/// <summary>
/// Tiny Desk serial link (COM or tcp://host:port).
/// Open → wait READY → Send(line) → read one reply. Close when done so Bridge can attach.
/// </summary>
public sealed class DeviceSerialClient : IDisposable
{
    SerialPort? _com;
    TcpClient? _tcp;
    Stream? _stream;

    public bool IsOpen => _stream is not null;
    public string? Firmware { get; private set; }
    /// <summary>Full handshake line shown in Desk, always starting with READY when open succeeds.</summary>
    public string? ReadyLine { get; private set; }

    public void Open(string port, int baud = 115200)
    {
        if (IsOpen) throw new InvalidOperationException("Serial is already open — close it first.");

        OpenStream(port.Trim(), baud);

        // Prefer real READY after auto-reset. Retry once, then PING fallback.
        var banner = ReadUntilReady(TimeSpan.FromSeconds(3));
        if (banner is null)
        {
            PulseReset();
            banner = ReadUntilReady(TimeSpan.FromSeconds(3));
        }
        if (banner is null)
        {
            WriteLine("PING");
            banner = ReadLine(TimeSpan.FromMilliseconds(800));
        }
        if (banner is null
            || !(banner.StartsWith("READY", StringComparison.Ordinal)
                 || banner.StartsWith("PONG", StringComparison.Ordinal)))
        {
            Close();
            throw new TimeoutException("No READY/PONG from device (timeout). Check COM, cable, and that Bridge has released the port.");
        }

        Firmware = ParseFirmwareBanner(banner);
        // Desk always shows a clear READY line (real READY, or READY synthesized from PONG).
        ReadyLine = banner.StartsWith("READY", StringComparison.Ordinal)
            ? banner
            : $"READY {Firmware}";
    }

    static string ParseFirmwareBanner(string line)
    {
        if (line.StartsWith("READY ", StringComparison.Ordinal))
            return line["READY ".Length..].Trim();
        if (line.StartsWith("PONG ", StringComparison.Ordinal))
        {
            var rest = line["PONG ".Length..].Trim();
            var stateAt = rest.IndexOf(" STATE=", StringComparison.Ordinal);
            return stateAt > 0 ? rest[..stateAt].Trim() : rest;
        }
        return line;
    }

    public string Send(string line, int timeoutMs = 800)
    {
        if (_stream is null) throw new InvalidOperationException("Serial is not open.");
        WriteLine(line);
        var reply = ReadLine(TimeSpan.FromMilliseconds(timeoutMs));
        if (reply is null) throw new TimeoutException($"No reply to '{line}'.");
        return reply;
    }

    public void Close()
    {
        Firmware = null;
        ReadyLine = null;
        try { _stream?.Dispose(); } catch { /* ignore */ }
        try { _com?.Dispose(); } catch { /* ignore */ }
        try { _tcp?.Dispose(); } catch { /* ignore */ }
        _stream = null;
        _com = null;
        _tcp = null;
    }

    public void Dispose() => Close();

    void OpenStream(string port, int baud)
    {
        if (port.StartsWith("tcp://", StringComparison.OrdinalIgnoreCase))
        {
            var uri = new Uri(port);
            _tcp = new TcpClient();
            _tcp.Connect(uri.Host, uri.Port);
            _stream = _tcp.GetStream();
            return;
        }

        _com = new SerialPort(port, baud)
        {
            NewLine = "\n",
            Encoding = Encoding.ASCII,
            ReadTimeout = 3000,
            WriteTimeout = 1000,
            DtrEnable = false,
            RtsEnable = false,
        };
        _com.Open();
        _stream = _com.BaseStream;
        PulseReset();
    }

    void PulseReset()
    {
        if (_com is null) return;
        try
        {
            // Typical ESP32 USB-UART: DTR/RTS edge resets into boot → firmware sends READY.
            _com.DtrEnable = false;
            _com.RtsEnable = true;
            Thread.Sleep(50);
            _com.RtsEnable = false;
            _com.DtrEnable = true;
            Thread.Sleep(50);
            _com.DtrEnable = false;
            Thread.Sleep(150);
        }
        catch { /* some adapters ignore DTR/RTS */ }
    }

    void WriteLine(string line)
    {
        var bytes = Encoding.ASCII.GetBytes(line + "\n");
        _stream!.Write(bytes, 0, bytes.Length);
        _stream.Flush();
    }

    string? ReadUntilReady(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            var line = ReadLine(deadline - DateTime.UtcNow);
            if (line is not null && line.StartsWith("READY", StringComparison.Ordinal))
                return line;
        }
        return null;
    }

    string? ReadLine(TimeSpan timeout)
    {
        if (_stream is null || timeout <= TimeSpan.Zero) return null;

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
            if (b < 0) return null;
            if (b == '\r') continue;
            if (b == '\n')
            {
                var s = Encoding.ASCII.GetString(buf.ToArray()).Trim();
                buf.Clear();
                if (s.Length == 0 || s.StartsWith('#')) continue;
                return s;
            }

            buf.Add((byte)b);
            if (buf.Count > 256) buf.Clear();
        }
        return null;
    }

    bool DataAvailable()
    {
        if (_com is not null) return _com.BytesToRead > 0;
        if (_tcp is not null) return _tcp.Available > 0;
        return false;
    }
}

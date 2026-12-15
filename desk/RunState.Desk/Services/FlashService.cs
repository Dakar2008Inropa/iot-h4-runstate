using System.Diagnostics;
using System.IO;
using System.Text;

namespace RunState.Desk.Services;

/// <summary>
/// Flash via PlatformIO if available: python -m platformio run -d firmware -t upload --upload-port COMx.
/// Otherwise returns a clear English error (no silent stub success).
/// </summary>
public static class FlashService
{
    public static async Task<object> FlashAsync(string port, string? firmwareDir = null)
    {
        if (string.IsNullOrWhiteSpace(port) || port.StartsWith("tcp://", StringComparison.OrdinalIgnoreCase))
            return Fail("Flash requires a COM port (not tcp/simulator).");

        var dir = firmwareDir ?? FindFirmwareDir();
        if (dir is null)
            return Fail("Firmware folder not found (platformio.ini).");

        if (!HasPlatformIo())
            return Fail("Flash not configured — install PlatformIO (python -m pip install platformio) or esptool.");

        var psi = new ProcessStartInfo
        {
            FileName = "python",
            Arguments = $"-m platformio run -d \"{dir}\" -t upload --upload-port {port}",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        using var p = Process.Start(psi);
        if (p is null) return Fail("Could not start python/platformio.");

        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        p.OutputDataReceived += (_, e) => { if (e.Data is not null) stdout.AppendLine(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data is not null) stderr.AppendLine(e.Data); };
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();

        await p.WaitForExitAsync();

        var log = (stdout.ToString() + stderr).Trim();
        if (p.ExitCode != 0)
            return new { ok = false, error = $"Flash failed (exit {p.ExitCode}).", log };

        return new { ok = true, log };
    }

    static bool HasPlatformIo()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "python",
                Arguments = "-m platformio --version",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var p = Process.Start(psi);
            if (p is null) return false;
            p.WaitForExit(5000);
            return p.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    static string? FindFirmwareDir()
    {
        // bin/.../netX → walk up looking for firmware/platformio.ini
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "firmware");
            if (File.Exists(Path.Combine(candidate, "platformio.ini")))
                return candidate;
            dir = dir.Parent;
        }
        return null;
    }

    static object Fail(string error) => new { ok = false, error };
}

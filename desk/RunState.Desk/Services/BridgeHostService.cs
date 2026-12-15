using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.ServiceProcess;

namespace RunState.Desk.Services;

/// <summary>
/// Start/stop RunState Bridge as a process, or install/remove the Windows service.
/// Service ops need elevation (UAC).
/// </summary>
public static class BridgeHostService
{
    public const string ServiceName = "RunStateBridge";
    public const string DisplayName = "RunState Bridge";

    public static object GetStatus()
    {
        var exe = ResolveExePath();
        var http = ProbeHttp();
        var proc = FindBridgeProcesses().Any();
        var (installed, running) = ReadService();
        // camelCase for WebView JSON (anonymous property names).
        return new
        {
            httpUp = http,
            processRunning = proc,
            serviceInstalled = installed,
            serviceRunning = running,
            exePath = exe,
        };
    }

    public static object Start()
    {
        var (installed, running) = ReadService();
        if (installed)
        {
            if (running) return Ok("Bridge service already running.");
            return RunElevated("net.exe", $"start {ServiceName}", "Started Bridge service (UAC).");
        }

        if (ProbeHttp() || FindBridgeProcesses().Any())
            return Ok("Bridge already running.");

        var exe = ResolveExePath() ?? throw new InvalidOperationException(
            "RunState.Bridge.exe not found. Build Bridge Release x64, or set Bridge:ExePath in appsettings.");

        // UseShellExecute + Hidden: ASP.NET host stays alive without a console.
        // (CreateNoWindow + no redirect often makes the process exit immediately.)
        var psi = new ProcessStartInfo
        {
            FileName = exe,
            WorkingDirectory = Path.GetDirectoryName(exe)!,
            UseShellExecute = true,
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        using var p = Process.Start(psi)
            ?? throw new InvalidOperationException("Could not start Bridge process.");

        for (var i = 0; i < 40; i++)
        {
            if (p.HasExited)
                return new { ok = false, error = $"Bridge exited immediately (code {p.ExitCode})." };
            if (ProbeHttp())
                return Ok($"Started Bridge process:\n{exe}");
            Thread.Sleep(100);
        }

        return new { ok = false, error = $"Bridge started but HTTP :{DeskPorts.ApiPort} did not respond in time." };
    }

    public static object Stop()
    {
        var (installed, running) = ReadService();
        if (installed && running)
            return RunElevated("net.exe", $"stop {ServiceName}", "Stopped Bridge service (UAC).");

        var killed = KillBridgeProcesses();
        if (killed == 0 && !ProbeHttp())
            return Ok("Bridge was not running.");
        return Ok(killed > 0 ? $"Stopped {killed} Bridge process(es)." : "Bridge stopped.");
    }

    /// <summary>
    /// Desk exit: stop a manually started Bridge process.
    /// If the Windows service is installed, leave Bridge alone (service owns lifetime).
    /// </summary>
    public static void StopProcessOnDeskExit()
    {
        try
        {
            if (ReadService().installed) return;
            KillBridgeProcesses();
        }
        catch
        {
            // Best-effort on shutdown — never block Desk exit.
        }
    }

    static int KillBridgeProcesses()
    {
        var killed = 0;
        foreach (var p in FindBridgeProcesses())
        {
            try { p.Kill(entireProcessTree: true); killed++; } catch { /* ignore */ }
        }
        return killed;
    }

    public static object InstallService()
    {
        var exe = ResolveExePath() ?? throw new InvalidOperationException(
            "RunState.Bridge.exe not found — cannot install service.");

        var (installed, running) = ReadService();
        if (installed)
        {
            if (running && ProbeHttp())
                return Ok($"Service '{ServiceName}' is already installed and running.");
            // Installed but stopped — start it (one UAC).
            var startOnly = RunElevated(
                "cmd.exe",
                $"/c net start {ServiceName}",
                $"Started Windows service '{ServiceName}'.");
            if (startOnly is not null && IsFail(startOnly))
                return startOnly;
            return WaitHttpOrOk($"Service '{ServiceName}' started.");
        }

        // Drop process-mode Bridge so the service can bind :5179.
        KillBridgeProcesses();

        // One UAC: create + start. sc needs space after = 
        var createAndStart =
            $"/c sc create {ServiceName} binPath= \"{exe}\" start= auto DisplayName= \"{DisplayName}\" && net start {ServiceName}";
        var created = RunElevated("cmd.exe", createAndStart, $"Installed and started Windows service '{ServiceName}'.");
        if (IsFail(created))
            return created;
        return WaitHttpOrOk($"Installed and started Windows service '{ServiceName}'.");
    }

    public static object UninstallService()
    {
        if (!ReadService().installed)
            return Ok("Service is not installed.");

        // One UAC: stop first (ignore if already stopped), then delete.
        var stopAndDelete =
            $"/c net stop {ServiceName} & sc delete {ServiceName}";
        return RunElevated("cmd.exe", stopAndDelete, $"Stopped and removed Windows service '{ServiceName}'.");
    }

    static bool IsFail(object result)
    {
        try
        {
            var t = result.GetType();
            var ok = t.GetProperty("ok")?.GetValue(result);
            return ok is false;
        }
        catch { return false; }
    }

    static object WaitHttpOrOk(string message)
    {
        for (var i = 0; i < 50; i++)
        {
            if (ProbeHttp())
                return Ok(message);
            Thread.Sleep(100);
        }
        return Ok(message + $" HTTP :{DeskPorts.ApiPort} not up yet — check Services if Bridge stays offline.");
    }

    public static string? ResolveExePath()
    {
        var configured = ReadConfiguredExe();
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
            return Path.GetFullPath(configured);

        var baseDir = AppContext.BaseDirectory;
        var candidates = new[]
        {
            Path.Combine(baseDir, "Bridge", "RunState.Bridge.exe"),
            Path.Combine(baseDir, "RunState.Bridge.exe"),
            Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "bridge", "RunState.Bridge", "bin", "x64", "Release", "net10.0", "RunState.Bridge.exe")),
            Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "bridge", "RunState.Bridge", "bin", "Release", "net10.0", "RunState.Bridge.exe")),
            Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "bridge", "RunState.Bridge", "bin", "x64", "Debug", "net10.0", "RunState.Bridge.exe")),
            Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "bridge", "RunState.Bridge", "bin", "Debug", "net10.0", "RunState.Bridge.exe")),
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    static string? ReadConfiguredExe()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
            if (!File.Exists(path)) return null;
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.TryGetProperty("Bridge", out var b)
                && b.TryGetProperty("ExePath", out var e))
                return e.GetString();
        }
        catch { /* ignore */ }
        return null;
    }

    static bool ProbeHttp()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMilliseconds(600) };
            using var res = http.GetAsync($"{DeskPorts.ApiBaseUrl}/health").GetAwaiter().GetResult();
            return res.IsSuccessStatusCode;
        }
        catch { return false; }
    }

    static (bool installed, bool running) ReadService()
    {
        try
        {
            using var sc = new ServiceController(ServiceName);
            _ = sc.Status; // throws if missing
            return (true, sc.Status is ServiceControllerStatus.Running or ServiceControllerStatus.StartPending);
        }
        catch { return (false, false); }
    }

    static IEnumerable<Process> FindBridgeProcesses()
    {
        foreach (var name in new[] { "RunState.Bridge", "RunState.Bridge.exe" })
        {
            Process[] list;
            try { list = Process.GetProcessesByName(name.Replace(".exe", "")); }
            catch { continue; }
            foreach (var p in list) yield return p;
        }
    }

    static object RunElevated(string fileName, string arguments, string okMessage, bool ignoreFail = false)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        try
        {
            using var p = Process.Start(psi) ?? throw new InvalidOperationException("Could not start elevated process.");
            p.WaitForExit(30000);
            if (!ignoreFail && p.ExitCode != 0)
                return new { ok = false, error = $"{fileName} exited with code {p.ExitCode}." };
            return Ok(okMessage);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return new { ok = false, error = "UAC declined — service changes require administrator." };
        }
    }

    static object Ok(string message) => new { ok = true, message };
}

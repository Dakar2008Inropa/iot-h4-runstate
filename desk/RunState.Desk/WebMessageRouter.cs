using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;
using RunState.Desk.Services;

namespace RunState.Desk;

/// <summary>Turns one message from the page into one Bridge/serial call and returns the reply for the page.</summary>
public class WebMessageRouter : IDisposable
{
    static readonly string[] PinRoles =
    [
        "RED", "GREEN",
        "RGB1_R", "RGB1_G", "RGB1_B",
        "RGB2_R", "RGB2_G", "RGB2_B",
    ];

    readonly BridgeApiClient bridge = new();
    readonly DeviceSerialClient serial = new();

    public async Task<object> Handle(string json)
    {
        var msg = JsonDocument.Parse(json).RootElement;
        var type = msg.GetProperty("type").GetString();
        try
        {
            return type switch
            {
                "health" => new { type, health = await bridge.GetHealth() },
                "status" => await Reply(type, bridge.PostStatus(msg.GetProperty("state").GetString()!)),
                "release" => await Reply(type, bridge.Release()),
                "attach" => await Reply(type, bridge.Attach()),
                "setBridgePort" => await Reply(type, bridge.SetPort(
                    msg.TryGetProperty("port", out var bp) ? bp.GetString() ?? "" : "")),
                "serialOpen" => await SerialOpen(msg),
                "serialClose" => SerialClose(),
                "serialSend" => SerialSend("serialSend", msg.GetProperty("line").GetString()!),
                "getPins" => SerialSend("getPins", "GETPINS"),
                "setPin" => SerialSend("setPin",
                    "SETPIN " + msg.GetProperty("role").GetString() + " " + msg.GetProperty("gpio").GetInt32()),
                "savePins" => SerialSend("savePins", "SAVEPINS"),
                "loadPins" => SerialSend("loadPins", "LOADPINS"),
                "resetPins" => SerialSend("resetPins", "RESETPINS"),
                "exportPins" => ExportPins(),
                "importPins" => ImportPins(),
                "getLight" => SerialSend("getLight", "GETLIGHT"),
                "setLight" => SerialSend("setLight",
                    "SETLIGHT " + msg.GetProperty("slot").GetString() + " " + msg.GetProperty("value").GetString()),
                "saveLight" => SerialSend("saveLight", "SAVELIGHT"),
                "loadLight" => SerialSend("loadLight", "LOADLIGHT"),
                "resetLight" => SerialSend("resetLight", "RESETLIGHT"),
                "testRole" => SerialSend("testRole", "TEST " + msg.GetProperty("role").GetString()!),
                "readLog" => new { type = "readLog", rows = TrafficLogReader.ReadRecent(Limit(msg)) },
                "flash" => await Flash(msg),
                "bridgeHost" => BridgeHost(msg.GetProperty("action").GetString()!),
                "listPorts" => new { type = "listPorts", ports = SerialPortCatalog.List() },
                "deskPorts" => DeskPortsMessage(msg),
                _ => new { type, error = $"Unknown message: {type}" },
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return new { type, error = $"Bridge not responding — is it running on {DeskPorts.ApiBaseUrl}?" };
        }
        catch (Exception ex)
        {
            return new { type, error = ex.Message };
        }
    }

    async Task<object> SerialOpen(JsonElement msg)
    {
        var port = msg.TryGetProperty("port", out var p) ? p.GetString() : null;
        if (string.IsNullOrWhiteSpace(port)) port = "COM3";

        // Desk must not open COM while Bridge still owns it.
        try
        {
            var health = await bridge.GetHealth();
            if (health.TryGetProperty("attached", out var a) && a.GetBoolean())
                return new { type = "serialOpen", error = "Release the port first — Bridge still owns COM." };
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // Bridge offline is fine for Desk-only setup.
        }

        serial.Open(port);
        return new
        {
            type = "serialOpen",
            ok = true,
            port,
            firmware = serial.Firmware,
            ready = serial.ReadyLine,
        };
    }

    object SerialClose()
    {
        serial.Close();
        return new { type = "serialClose", ok = true };
    }

    object DeskPortsMessage(JsonElement msg)
    {
        var action = msg.TryGetProperty("action", out var a) ? a.GetString() : "get";
        if (action == "apply")
        {
            var api = msg.TryGetProperty("apiPort", out var ap) && ap.TryGetInt32(out var apiN)
                ? apiN : DeskPorts.ApiPort;
            var sim = msg.TryGetProperty("simPort", out var sp) && sp.TryGetInt32(out var simN)
                ? simN : DeskPorts.SimPort;

            if (api == sim)
                return new { type = "deskPorts", ok = false, error = "API port and Sim port must be different." };

            DeskPorts.Save(api, sim);
            bridge.SetApiBaseUrl(DeskPorts.ApiBaseUrl);
            try { DeskRuntime.Simulator?.Restart(DeskPorts.SimPort); }
            catch (Exception ex)
            {
                return new
                {
                    type = "deskPorts",
                    ok = false,
                    error = $"Sim port saved but VirtualFirmware failed: {ex.Message}",
                    apiPort = DeskPorts.ApiPort,
                    simPort = DeskPorts.SimPort,
                    apiUrl = DeskPorts.ApiBaseUrl,
                    simUrl = DeskPorts.SimTcpUrl,
                };
            }

            return new
            {
                type = "deskPorts",
                ok = true,
                apiPort = DeskPorts.ApiPort,
                simPort = DeskPorts.SimPort,
                apiUrl = DeskPorts.ApiBaseUrl,
                simUrl = DeskPorts.SimTcpUrl,
                message = "Ports saved. Restart Bridge if the API port changed.",
            };
        }

        return new
        {
            type = "deskPorts",
            apiPort = DeskPorts.ApiPort,
            simPort = DeskPorts.SimPort,
            apiUrl = DeskPorts.ApiBaseUrl,
            simUrl = DeskPorts.SimTcpUrl,
        };
    }

    object SerialSend(string type, string line)
    {
        var reply = serial.Send(line);
        return new { type, line, reply };
    }

    object ExportPins()
    {
        if (!serial.IsOpen)
            return new { type = "exportPins", ok = false, error = "Open serial first." };

        var reply = serial.Send("GETPINS");
        if (!reply.StartsWith("PINS ", StringComparison.Ordinal))
            return new { type = "exportPins", ok = false, error = reply };

        if (!TryParsePinsReply(reply, out var pins))
            return new { type = "exportPins", ok = false, error = "Could not parse GETPINS reply." };

        string? path = null;
        var cancelled = false;
        Application.Current.Dispatcher.Invoke(() =>
        {
            var dlg = new SaveFileDialog
            {
                Title = "Export pin map",
                Filter = "JSON (*.json)|*.json",
                FileName = "runstate-pins.json",
                AddExtension = true,
                DefaultExt = ".json",
            };
            if (dlg.ShowDialog() != true)
            {
                cancelled = true;
                return;
            }
            path = dlg.FileName;
            var doc = new Dictionary<string, object>
            {
                ["version"] = 1,
                ["pins"] = pins,
            };
            File.WriteAllText(path, JsonSerializer.Serialize(doc, new JsonSerializerOptions { WriteIndented = true }));
        });

        if (cancelled) return new { type = "exportPins", cancelled = true };
        return new { type = "exportPins", ok = true, path, summary = $"Saved {path}" };
    }

    object ImportPins()
    {
        if (!serial.IsOpen)
            return new { type = "importPins", ok = false, error = "Open serial first." };

        string? path = null;
        Dictionary<string, int>? pins = null;
        var cancelled = false;
        string? parseError = null;

        Application.Current.Dispatcher.Invoke(() =>
        {
            var dlg = new OpenFileDialog
            {
                Title = "Import pin map",
                Filter = "JSON (*.json)|*.json",
            };
            if (dlg.ShowDialog() != true)
            {
                cancelled = true;
                return;
            }
            path = dlg.FileName;
            try
            {
                pins = ParsePinsFile(File.ReadAllText(path));
            }
            catch (Exception ex)
            {
                parseError = ex.Message;
            }
        });

        if (cancelled) return new { type = "importPins", cancelled = true };
        if (parseError is not null)
            return new { type = "importPins", ok = false, error = parseError };
        if (pins is null || pins.Count == 0)
            return new { type = "importPins", ok = false, error = "JSON has no pin roles." };

        var log = new List<string>();
        foreach (var role in PinRoles)
        {
            if (!pins.TryGetValue(role, out var gpio)) continue;
            var line = $"SETPIN {role} {gpio}";
            var reply = serial.Send(line);
            log.Add($"→ {line}\n← {reply}");
            if (reply.StartsWith("ERR", StringComparison.Ordinal))
                return new { type = "importPins", ok = false, path, summary = string.Join("\n", log) };
        }

        var writeNvs = false;
        Application.Current.Dispatcher.Invoke(() =>
        {
            writeNvs = MessageBox.Show(
                "Pin map loaded into RAM on the device.\n\nWrite it to NVS on the ESP now?",
                "RunState — Save to NVS?",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question) == MessageBoxResult.Yes;
        });

        if (writeNvs)
        {
            var saveReply = serial.Send("SAVEPINS");
            log.Add($"→ SAVEPINS\n← {saveReply}");
            if (saveReply.StartsWith("ERR", StringComparison.Ordinal))
                return new { type = "importPins", ok = false, path, summary = string.Join("\n", log) };
            return new { type = "importPins", ok = true, path, summary = string.Join("\n", log) + "\nNVS: saved" };
        }

        return new { type = "importPins", ok = true, path, summary = string.Join("\n", log) + "\nNVS: skipped (RAM only)" };
    }

    static Dictionary<string, int> ParsePinsFile(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (!root.TryGetProperty("pins", out var pinsEl) || pinsEl.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Expected { \"version\": 1, \"pins\": { \"RED\": 26, … } }");

        var pins = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var role in PinRoles)
        {
            if (!pinsEl.TryGetProperty(role, out var v)) continue;
            if (!v.TryGetInt32(out var gpio) || gpio < 0 || gpio > 39)
                throw new InvalidDataException($"Invalid GPIO for {role}.");
            pins[role] = gpio;
        }
        if (pins.Count == 0)
            throw new InvalidDataException("No known pin roles in JSON.");
        return pins;
    }

    static bool TryParsePinsReply(string reply, out Dictionary<string, int> pins)
    {
        pins = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        // PINS RED=26 GREEN=25 … FROM=NVS
        foreach (var part in reply.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = part.IndexOf('=');
            if (eq <= 0) continue;
            var key = part[..eq];
            var val = part[(eq + 1)..];
            if (key is "FROM" or "PINS") continue;
            if (!int.TryParse(val, out var gpio)) continue;
            pins[key] = gpio;
        }
        return pins.Count > 0;
    }

    async Task<object> Flash(JsonElement msg)
    {
        var port = msg.TryGetProperty("port", out var p) ? p.GetString() : "COM3";
        var result = await FlashService.FlashAsync(port ?? "COM3");
        return new { type = "flash", result };
    }

    object BridgeHost(string action)
    {
        try
        {
            object result = action switch
            {
                "status" => BridgeHostService.GetStatus(),
                "start" => BridgeHostService.Start(),
                "stop" => BridgeHostService.Stop(),
                "install" => BridgeHostService.InstallService(),
                "uninstall" => BridgeHostService.UninstallService(),
                _ => new { ok = false, error = $"Unknown bridgeHost action: {action}" },
            };
            return new { type = "bridgeHost", action, result };
        }
        catch (Exception ex)
        {
            return new { type = "bridgeHost", action, error = ex.Message };
        }
    }

    static int Limit(JsonElement msg) =>
        msg.TryGetProperty("limit", out var n) && n.TryGetInt32(out var v) ? v : 50;

    static async Task<object> Reply(string? type, Task<HttpResponseMessage> call)
    {
        using var res = await call;
        return new { type, code = (int)res.StatusCode, body = await res.Content.ReadAsStringAsync() };
    }

    public void Dispose() => serial.Dispose();
}

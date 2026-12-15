using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RunState.Desk;

/// <summary>Configurable listen ports: Bridge HTTP (API) and VirtualFirmware (Sim).</summary>
internal static class DeskPorts
{
    public const int DefaultApiPort = 5179;
    public const int DefaultSimPort = 5180;

    static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RunState",
        "Desk",
        "ports.json");

    public static int ApiPort { get; private set; } = DefaultApiPort;
    public static int SimPort { get; private set; } = DefaultSimPort;

    public static string ApiBaseUrl => $"http://127.0.0.1:{ApiPort}";
    public static string SimTcpUrl => $"tcp://127.0.0.1:{SimPort}";

    public static void Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return;
            using var doc = JsonDocument.Parse(File.ReadAllText(FilePath));
            if (doc.RootElement.TryGetProperty("apiPort", out var api) && api.TryGetInt32(out var a))
                ApiPort = ClampPort(a, DefaultApiPort);
            if (doc.RootElement.TryGetProperty("simPort", out var sim) && sim.TryGetInt32(out var s))
                SimPort = ClampPort(s, DefaultSimPort);
        }
        catch
        {
            ApiPort = DefaultApiPort;
            SimPort = DefaultSimPort;
        }
    }

    public static void Save(int apiPort, int simPort)
    {
        ApiPort = ClampPort(apiPort, DefaultApiPort);
        SimPort = ClampPort(simPort, DefaultSimPort);
        try
        {
            var dir = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(new
            {
                apiPort = ApiPort,
                simPort = SimPort,
            }, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // Best-effort.
        }

        TryPersistBridgeApiPort(ApiPort);
    }

    static int ClampPort(int port, int fallback) =>
        port is >= 1 and <= 65535 ? port : fallback;

    /// <summary>Keep Bridge appsettings ApiPort in sync so Start/service use the same listen port.</summary>
    static void TryPersistBridgeApiPort(int apiPort)
    {
        try
        {
            var bridgeDir = Path.Combine(AppContext.BaseDirectory, "Bridge");
            var path = Path.Combine(bridgeDir, "appsettings.json");
            if (!File.Exists(path)) return;

            var root = JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? new JsonObject();
            if (root["Bridge"] is not JsonObject bridge)
            {
                bridge = new JsonObject();
                root["Bridge"] = bridge;
            }

            bridge["ApiPort"] = apiPort;
            File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // Bridge folder may be missing until first build copy.
        }
    }
}

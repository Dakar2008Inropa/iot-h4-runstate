using RunState.Bridge;

// RunState Bridge — REST + lock + serial/tcp. No UI.

var builder = WebApplication.CreateBuilder(args);
builder.Host.UseWindowsService(); // console + Windows service

var opt = new BridgeOptions();
builder.Configuration.GetSection("Bridge").Bind(opt);
builder.WebHost.UseUrls($"http://127.0.0.1:{opt.ApiPort}");

var app = builder.Build();

var traffic = new TrafficLog();
var log = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger<SerialDevice>();
var device = new SerialDevice(opt, traffic, log, () => PersistBridgeSettings(opt));
var statusLock = new StatusLock();
var resultHold = new ResultHoldService(statusLock, device, opt.ResultHoldSeconds);
device.ReplayState = statusLock.State;
device.Start();

app.MapGet("/health", () => Results.Json(new
{
    ok = true,
    attached = device.Attached,
    espConnected = device.Connected,
    port = opt.Port,
    deviceId = device.DeviceId ?? opt.PreferredDeviceId,
    preferredDeviceId = opt.PreferredDeviceId,
    firmware = device.Firmware,
    state = statusLock.State,
    owner = statusLock.Owner,
    busy = statusLock.Busy,
    resultHoldSeconds = resultHold.HoldSeconds,
}));

app.MapPost("/status", (StatusBody body) =>
{
    if (body is null
        || string.IsNullOrWhiteSpace(body.source)
        || body.state is not ("idle" or "running" or "ok" or "fail"))
        return Results.BadRequest();

    if (!device.Attached)
        return Results.Json(new { reason = "released" }, statusCode: 503);

    if (!device.Connected)
        return Results.Json(new { reason = "disconnected" }, statusCode: 503);

    if (!statusLock.TryApply(body.source, body.state))
    {
        return Results.Json(new
        {
            busy = true,
            owner = statusLock.Owner,
            state = statusLock.State,
        }, statusCode: 409);
    }

    device.ReplayState = statusLock.State;
    var sent = device.TrySend(SerialDevice.ToSerial(body.state));

    // Arm hold from lock state even if serial briefly fails — otherwise ok/fail
    // can stick forever with no timer (Cancel-without-rearm was the old bug).
    resultHold.OnStateApplied(body.state);
    if (!sent)
        return Results.Json(new { reason = "disconnected" }, statusCode: 503);

    return Results.NoContent();
});

app.MapPost("/device/release", () =>
{
    if (statusLock.Busy)
        return Results.Json(new
        {
            busy = true,
            owner = statusLock.Owner,
            state = statusLock.State,
        }, statusCode: 409);

    device.Release();
    return Results.NoContent();
});

app.MapPost("/device/attach", () =>
{
    device.Attach();
    return Results.NoContent();
});

// Desk UI: change COM / tcp / auto without editing appsettings by hand.
app.MapPost("/device/port", (PortBody body) =>
{
    if (body is null || string.IsNullOrWhiteSpace(body.port))
        return Results.BadRequest();

    if (statusLock.Busy)
        return Results.Json(new
        {
            busy = true,
            owner = statusLock.Owner,
            state = statusLock.State,
        }, statusCode: 409);

    opt.Port = body.port.Trim();
    PersistBridgeSettings(opt);
    device.Reconnect();
    return Results.NoContent();
});

app.Lifetime.ApplicationStopping.Register(() =>
{
    resultHold.Dispose();
    device.Dispose();
    traffic.Dispose();
});

app.Run();

static void PersistBridgeSettings(BridgeOptions opt)
{
    try
    {
        var path = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        if (!File.Exists(path))
            return;

        var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))?.AsObject();
        if (root is null)
            return;

        var bridge = root["Bridge"]?.AsObject() ?? new System.Text.Json.Nodes.JsonObject();
        bridge["Port"] = opt.Port;
        bridge["PreferredDeviceId"] = opt.PreferredDeviceId ?? "";
        root["Bridge"] = bridge;
        File.WriteAllText(path, root.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    }
    catch
    {
        // In-memory settings still apply until process exit.
    }
}

public record StatusBody(string source, string state);
public record PortBody(string port);

public partial class Program;

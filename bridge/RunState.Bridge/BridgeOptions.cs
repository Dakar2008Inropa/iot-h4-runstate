namespace RunState.Bridge;

/// <summary>
/// Host settings. Port is COMx (cache), "auto", or tcp://127.0.0.1:5180.
/// PreferredDeviceId is the permanent board identity (efuse ID=…), never the COM number.
/// </summary>
public class BridgeOptions
{
    /// <summary>COMx, "auto", or tcp://host:port for simulator.</summary>
    public string Port { get; set; } = "";

    /// <summary>Sticky chip ID from READY/PONG. Empty = bind to first verified RunState.</summary>
    public string PreferredDeviceId { get; set; } = "";

    public int BaudRate { get; set; } = 115200;
    public int ApiPort { get; set; } = 5179;

    /// <summary>Seconds OK/Fail stay lit before Bridge returns to Idle (default 2 min).</summary>
    public int ResultHoldSeconds { get; set; } = 120;
}

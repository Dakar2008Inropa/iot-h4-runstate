namespace RunState.Bridge;

/// <summary>Host settings. Port is COMx or tcp://127.0.0.1:5180.</summary>
public class BridgeOptions
{
    public string Port { get; set; } = "";
    public int BaudRate { get; set; } = 115200;
    public int ApiPort { get; set; } = 5179;
    /// <summary>Seconds OK/Fail stay lit before Bridge returns to Idle (default 2 min).</summary>
    public int ResultHoldSeconds { get; set; } = 120;
}

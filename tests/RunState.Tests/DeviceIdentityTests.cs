using RunState.Bridge;

namespace RunState.Tests;

public class DeviceIdentityTests
{
    [Fact]
    public void ParseFirmwareBanner_Ready_IncludesId()
    {
        var fw = DeviceIdentity.ParseFirmwareBanner("READY RunState/1.0 HW=MVP ID=AABBCCDDEEFF");
        Assert.Equal("RunState/1.0 HW=MVP ID=AABBCCDDEEFF", fw);
        Assert.Equal("AABBCCDDEEFF", DeviceIdentity.ParseDeviceId(fw));
    }

    [Fact]
    public void ParseFirmwareBanner_Pong_StripsState()
    {
        var fw = DeviceIdentity.ParseFirmwareBanner(
            "PONG RunState/1.0 HW=MVP ID=AABBCCDDEEFF STATE=IDLE");
        Assert.Equal("RunState/1.0 HW=MVP ID=AABBCCDDEEFF", fw);
        Assert.Equal("AABBCCDDEEFF", DeviceIdentity.ParseDeviceId(fw));
    }

    [Fact]
    public void ParseDeviceId_Missing_ReturnsNull()
    {
        Assert.Null(DeviceIdentity.ParseDeviceId("RunState/1.0 HW=MVP"));
    }

    [Fact]
    public void SelectPort_PrefersStickyId()
    {
        var list = new List<(string Port, string DeviceId)>
        {
            ("COM3", "111111111111"),
            ("COM7", "AABBCCDDEEFF"),
        };
        Assert.Equal("COM7", DeviceIdentity.SelectPort(list, "AABBCCDDEEFF"));
    }

    [Fact]
    public void SelectPort_NoPreferred_TakesFirst()
    {
        var list = new List<(string Port, string DeviceId)>
        {
            ("COM3", "111111111111"),
            ("COM7", "AABBCCDDEEFF"),
        };
        Assert.Equal("COM3", DeviceIdentity.SelectPort(list, ""));
    }

    [Fact]
    public void LooksLikeRunState_RequiresPrefix()
    {
        Assert.True(DeviceIdentity.LooksLikeRunState("RunState/1.0 HW=MVP"));
        Assert.False(DeviceIdentity.LooksLikeRunState("Arduino bootloader"));
    }
}

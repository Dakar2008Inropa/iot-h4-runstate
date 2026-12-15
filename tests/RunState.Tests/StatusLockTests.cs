using RunState.Bridge;

namespace RunState.Tests;

/// <summary>Exclusive lock table: idle/running/ok/fail vs owner and busy.</summary>
public class StatusLockTests
{
    [Fact]
    public void Free_running_takes_lock()
    {
        var l = new StatusLock();
        Assert.True(l.TryApply("devbuildrunner", "running"));
        Assert.Equal("devbuildrunner", l.Owner);
        Assert.Equal("running", l.State);
        Assert.True(l.Busy);
    }

    [Theory]
    [InlineData("ok")]
    [InlineData("fail")]
    [InlineData("idle")]
    public void Free_ok_fail_idle_stays_free(string state)
    {
        var l = new StatusLock();
        Assert.True(l.TryApply("devbuildrunner", state));
        Assert.Null(l.Owner);
        Assert.Equal(state, l.State);
        Assert.False(l.Busy);
    }

    [Fact]
    public void Owner_running_keeps_lock()
    {
        var l = new StatusLock();
        Assert.True(l.TryApply("devbuildrunner", "running"));
        Assert.True(l.TryApply("devbuildrunner", "running"));
        Assert.Equal("devbuildrunner", l.Owner);
        Assert.Equal("running", l.State);
    }

    [Theory]
    [InlineData("ok")]
    [InlineData("fail")]
    [InlineData("idle")]
    public void Owner_ok_fail_idle_releases(string state)
    {
        var l = new StatusLock();
        Assert.True(l.TryApply("devbuildrunner", "running"));
        Assert.True(l.TryApply("devbuildrunner", state));
        Assert.Null(l.Owner);
        Assert.Equal(state, l.State);
        Assert.False(l.Busy);
    }

    [Fact]
    public void Manual_idle_overrides_other_owner()
    {
        var l = new StatusLock();
        Assert.True(l.TryApply("devbuildrunner", "running"));
        Assert.True(l.TryApply("manual", "idle"));
        Assert.Null(l.Owner);
        Assert.Equal("idle", l.State);
        Assert.False(l.Busy);
    }

    [Theory]
    [InlineData("atrunner", "running")]
    [InlineData("atrunner", "ok")]
    [InlineData("atrunner", "fail")]
    [InlineData("atrunner", "idle")]
    [InlineData("manual", "running")]
    [InlineData("manual", "ok")]
    [InlineData("manual", "fail")]
    public void Other_source_while_busy_rejected(string source, string state)
    {
        var l = new StatusLock();
        Assert.True(l.TryApply("devbuildrunner", "running"));

        Assert.False(l.TryApply(source, state));
        Assert.Equal("devbuildrunner", l.Owner);
        Assert.Equal("running", l.State);
        Assert.True(l.Busy);
    }
}

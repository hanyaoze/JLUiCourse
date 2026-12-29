using iCourse.Services;

namespace iCourse.Tests.Services;

public sealed class SessionExpiryGateTests
{
    [Fact]
    public void SingleLoginPageDoesNotWarn()
    {
        var gate = new SessionExpiryGate(requiredHits: 3);

        Assert.False(gate.Observe(true));
        Assert.False(gate.Observe(true));
    }

    [Fact]
    public void ConsecutiveLoginPagesWarnOnce()
    {
        var gate = new SessionExpiryGate(requiredHits: 3);

        Assert.False(gate.Observe(true));
        Assert.False(gate.Observe(true));
        Assert.True(gate.Observe(true));
        Assert.False(gate.Observe(true));
        Assert.False(gate.Observe(true));
    }

    [Fact]
    public void NormalResponseResetsCounterAndAllowsWarnAgain()
    {
        var gate = new SessionExpiryGate(requiredHits: 3);

        Assert.False(gate.Observe(true));
        Assert.False(gate.Observe(true));
        Assert.False(gate.Observe(false));
        Assert.False(gate.Observe(true));
        Assert.False(gate.Observe(true));
        Assert.True(gate.Observe(true));
        Assert.False(gate.Observe(true));
        Assert.False(gate.Observe(false));
        Assert.False(gate.Observe(true));
        Assert.False(gate.Observe(true));
        Assert.True(gate.Observe(true));
    }
}

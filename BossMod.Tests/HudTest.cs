using BossMod.Survival;

namespace BossMod.Tests;

[TestClass]
public sealed class HudTest
{
    [TestMethod]
    public void The_arrow_turns_like_the_radar()
    {
        // facing north: east is on the right, north is up, which is negative on a screen
        var east = SurvivalGuard.OnScreen(new(1, 0), default);
        Assert.AreEqual(1, east.X, 0.001f);
        Assert.AreEqual(-1, SurvivalGuard.OnScreen(new(0, -1), default).Y, 0.001f);
        // facing west: north is on the right
        Assert.AreEqual(1, SurvivalGuard.OnScreen(new(0, -1), 90.Degrees()).X, 0.001f);
        Assert.AreEqual(-1, SurvivalGuard.OnScreen(new(-1, 0), 90.Degrees()).Y, 0.001f);
    }
}

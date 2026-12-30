using BossMod.Autorotation;
using System.Numerics;

namespace BossMod.Tests;

[TestClass]
public sealed class SightFinderTest
{
    // a wall along z = 10, open from x = 5 on
    private static bool Blocks(Vector3 from, Vector3 to)
        => from.Z < 10 != to.Z < 10 && from.X + (to.X - from.X) * ((10 - from.Z) / (to.Z - from.Z)) < 5;

    private readonly SightFinder _finder = new(Blocks);
    private readonly AIHints _hints = new() { PathfindMapBounds = new ArenaBoundsSquare(30), PathfindMapCenter = default };
    private readonly Actor _enemy = World.Boss(0, 20, 1);

    public SightFinderTest()
    {
        var map = new Bitmap(120, 120, new(0xff00ff00), new(0xff0000ff), 2048);
        for (var x = 0; x < 70; ++x)
            map[x, 80] = true;
        _hints.PathfindMapObstacles = new(map, new(0, 0, 120, 120));
        _enemy.Visibility = Visibility.Blocked;
    }

    private static Actor Fighter(Class job)
    {
        var player = World.Player(job, 0, 0);
        player.InCombat = true;
        return player;
    }

    private int Goals(Actor player, float seconds)
    {
        _hints.GoalZones.Clear();
        _finder.AddGoal(_hints, World.In(seconds), player, _enemy);
        return _hints.GoalZones.Count;
    }

    [TestMethod]
    public void Goes_to_the_closest_spot_with_a_view()
    {
        var player = Fighter(Class.BLM);
        Assert.AreEqual(0, Goals(player, 0));
        Assert.AreEqual(1, Goals(player, 1.5f));
        var spot = _finder.Spot!.Value;
        Assert.IsFalse(Blocks(new(spot.X, 2, spot.Z), new(0, 2, 20)));
        Assert.IsTrue((spot - player.Position).Length() < 20);

        _enemy.Visibility = Visibility.Visible;
        Assert.AreEqual(0, Goals(player, 1.6f));
        Assert.IsNull(_finder.Spot);
    }

    [TestMethod]
    public void Those_who_fight_close_by_get_there_anyway()
    {
        var player = Fighter(Class.DRG);
        Goals(player, 0);
        Assert.AreEqual(0, Goals(player, 5));
    }

    [TestMethod]
    public void Stays_when_nothing_is_better()
    {
        for (var x = 0; x < 120; ++x)
            _hints.PathfindMapObstacles.Bitmap[x, 80] = _hints.PathfindMapObstacles.Bitmap[x, 60 + 12] = true;
        var closed = new SightFinder((_, _) => true);
        var player = Fighter(Class.WHM);
        closed.AddGoal(_hints, World.In(0), player, _enemy);
        closed.AddGoal(_hints, World.In(2), player, _enemy);
        Assert.IsNull(closed.Spot);
        Assert.AreEqual(0, _hints.GoalZones.Count);
    }
}

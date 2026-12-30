using BossMod.Survival;
using System.Diagnostics;

namespace BossMod.Tests;

[TestClass]
public sealed class DangerScannerTest
{
    private const float Speed = 6;
    private readonly DangerScanner _scanner = new();

    private DangerReport Scan(AIHints hints, float x, float z, Actor? target = null, float range = 0, float margin = 0.3f)
        => _scanner.Scan(hints, new(new(x, z), Speed, World.Now, 0.05f, margin, target, range));

    [TestMethod]
    public void Outside_of_everything_is_safe()
    {
        var hints = World.Hints();
        hints.AddForbiddenZone(ShapeDistance.Circle(default, 8), World.In(5));
        Assert.AreEqual(DangerLevel.Safe, Scan(hints, 9, 0).Level);
        Assert.AreEqual(DangerLevel.Safe, Scan(World.Hints(), 0, 0).Level);
    }

    [TestMethod]
    public void The_way_out_of_a_circle_ends_just_outside_of_it()
    {
        var hints = World.Hints();
        hints.AddForbiddenZone(ShapeDistance.Circle(default, 8), World.In(5), 77);
        var danger = Scan(hints, 6, 0);
        Assert.AreEqual(DangerLevel.Watch, danger.Level);
        Assert.AreEqual(77ul, danger.Source);
        Assert.IsNotNull(danger.Exit);
        var distance = (danger.Exit.Value - default(WPos)).Length();
        Assert.IsTrue(distance is > 8.2f and < 8.6f, $"{distance}");
        Assert.IsTrue(danger.ExitDistance < 2.7f, $"{danger.ExitDistance}");
    }

    [TestMethod]
    public void It_does_not_dodge_into_the_next_mechanic()
    {
        // the close way out is on the right, but everything on that side goes off right afterwards
        var hints = World.Hints(25);
        hints.AddForbiddenZone(ShapeDistance.Circle(default, 6), World.In(2.5f));
        Assert.IsTrue(Scan(hints, 1, 0).Exit!.Value.X > 0);
        _scanner.Scan(World.Hints(), new(default, Speed, World.In(-10), 0.05f, 0.3f));
        hints.AddForbiddenZone(ShapeDistance.Rect(default(WPos), new WDir(1, 0), 40, 0, 40), World.In(6.2f));
        hints.Normalize();
        for (var i = 0; i < 5; ++i)
            new DangerScanner().Scan(hints, new(new(1, 0), Speed, World.Now, 0.05f, 0.3f)); // the first calls are slow, and there is a time limit
        var exit = Scan(hints, 1, 0).Exit!.Value;
        Assert.IsTrue(exit.X < 0, $"{exit}");
        Assert.IsTrue((exit - default(WPos)).Length() > 6, $"{exit}");
    }

    [TestMethod]
    public void Time_to_spare_shrinks_until_it_is_time_to_go()
    {
        DangerLevel level(float hitIn)
        {
            var hints = World.Hints();
            hints.AddForbiddenZone(ShapeDistance.Circle(default, 8), World.In(hitIn));
            return Scan(hints, 2, 0).Level;
        }
        // six yalms take a second, ping and server delay another 0.85
        Assert.AreEqual(DangerLevel.Watch, level(4));
        Assert.AreEqual(DangerLevel.Leave, level(2.1f));
        Assert.AreEqual(DangerLevel.Leave, level(1.3f));
        Assert.AreEqual(DangerLevel.TooLate, level(0.8f));
    }

    [TestMethod]
    public void The_earliest_hit_counts()
    {
        var hints = World.Hints();
        hints.AddForbiddenZone(ShapeDistance.Circle(default, 5), World.In(9), 1);
        hints.AddForbiddenZone(ShapeDistance.Circle(new(1, 0), 5), World.In(4), 2);
        Assert.AreEqual(2ul, Scan(hints, 0, 0).Source);
    }

    [TestMethod]
    public void The_way_out_avoids_the_next_attack_too()
    {
        // the short way out of the small circle leads into a big one that hits at the same time
        var hints = World.Hints();
        hints.AddForbiddenZone(ShapeDistance.Circle(default, 5), World.In(5));
        hints.AddForbiddenZone(ShapeDistance.Rect(new WPos(3, 0), 90.Degrees(), 20, 0, 20), World.In(5));
        var danger = Scan(hints, 2.5f, 0);
        Assert.IsNotNull(danger.Exit);
        Assert.IsTrue(DangerScanner.IsSpotSafe(hints, danger.Exit.Value, World.In(30)));
        Assert.IsTrue(danger.Exit.Value.X < 3);
    }

    [TestMethod]
    public void With_time_to_spare_the_spot_in_reach_of_the_boss_wins()
    {
        // standing in the middle of a long line: both sides are equally far, only one is next to the boss
        var hints = World.Hints(30);
        hints.AddForbiddenZone(ShapeDistance.Rect(new WPos(0, 0), 0.Degrees(), 30, 30, 4), World.In(6));
        var boss = World.Boss(10, 0, 3);
        var danger = Scan(hints, -0.5f, 0, boss, 6.5f);
        Assert.IsNotNull(danger.Exit);
        Assert.IsTrue(danger.Exit.Value.X > 4, $"{danger.Exit}");
        // no time for that: take the closer one
        hints.ForbiddenZones.Clear();
        hints.AddForbiddenZone(ShapeDistance.Rect(new WPos(0, 0), 0.Degrees(), 30, 30, 4), World.In(1.45f));
        danger = Scan(hints, -0.5f, 0, boss, 6.5f);
        Assert.IsTrue(danger.Exit!.Value.X < -4, $"{danger.Exit}");
    }

    [TestMethod]
    public void The_way_out_stays_in_the_arena()
    {
        var hints = World.Hints(10);
        hints.AddForbiddenZone(ShapeDistance.Circle(new(6, 0), 6), World.In(5));
        var danger = Scan(hints, 9.5f, 0);
        Assert.IsNotNull(danger.Exit);
        Assert.IsTrue((danger.Exit.Value - default(WPos)).Length() <= 10.01f);
        Assert.IsTrue(DangerScanner.IsSpotSafe(hints, danger.Exit.Value, World.In(30)));
    }

    [TestMethod]
    public void A_far_small_safe_spot_is_found()
    {
        // everything except a tower of two yalms on the other side
        var hints = World.Hints();
        hints.AddForbiddenZone(ShapeDistance.InvertedCircle(new(-14, 5), 2), World.In(8));
        var danger = Scan(hints, 12, -4);
        Assert.IsNotNull(danger.Exit);
        Assert.IsTrue((danger.Exit.Value - new WPos(-14, 5)).Length() < 2);
    }

    [TestMethod]
    public void A_hit_on_the_whole_arena_is_unavoidable_and_holds_nothing_back()
    {
        var hints = World.Hints();
        hints.AddForbiddenZone(ShapeDistance.Circle(default, 60), World.In(3));
        var danger = Scan(hints, 0, 0);
        Assert.AreEqual(DangerLevel.Unavoidable, danger.Level);
        Assert.IsFalse(danger.InDanger);
    }

    [TestMethod]
    public void An_area_that_hurts_all_the_time_is_left_at_once_but_never_too_late()
    {
        var hints = World.Hints();
        hints.AddForbiddenZone(ShapeDistance.Circle(default, 8));
        var danger = Scan(hints, 0, 0);
        Assert.AreEqual(DangerLevel.Leave, danger.Level);
        Assert.IsTrue(danger.Lingering);
    }

    [TestMethod]
    public void A_scan_is_quick()
    {
        var hints = World.Hints(30);
        for (var i = 0; i < 12; ++i)
            hints.AddForbiddenZone(ShapeDistance.Circle(new(i - 6, i % 3), 10), World.In(5 + i * 0.1f));
        Scan(hints, 0, 0);
        var timer = Stopwatch.StartNew();
        for (var i = 0; i < 200; ++i)
            Scan(hints, 0, 0);
        var each = timer.Elapsed.TotalMilliseconds / 200;
        Console.WriteLine($"{each:f3} ms per scan");
        Assert.IsTrue(each < 3, $"{each} ms");
    }
}

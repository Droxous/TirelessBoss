using BossMod.Survival;

namespace BossMod.Tests;

[TestClass]
public sealed class StepOutPlannerTest
{
    private const float Speed = 6;
    private const float Frame = 0.02f;

    // plays a fight frame by frame: a melee job stands at the boss, a circle around the boss goes off
    private static (WPos End, bool Hit, float Attacking, float Furthest) Play(float castTime, float radius, float duration, Func<float, bool>? playerMoves = null, bool stepBackIn = true, Positional side = Positional.Any)
    {
        var boss = World.Boss(0, 0, 3);
        var player = World.Player(Class.DRG, 5, 0);
        var range = SurvivalGuard.AttackRange(player, boss);
        var scanner = new DangerScanner();
        var planner = new StepOutPlanner();
        var position = player.Position;
        var hit = false;
        float attacking = 0, furthest = 0;
        for (var t = 0f; t < duration; t += Frame)
        {
            var hints = World.Hints();
            var now = World.In(t);
            if (t < castTime)
                hints.AddForbiddenZone(ShapeDistance.Circle(default, radius), World.In(castTime));
            else if (t - Frame < castTime)
                hit = position.InCircle(default, radius);
            var danger = scanner.Scan(hints, new(position, Speed, now, 0.05f, 0.3f, boss, range));
            var walkTo = planner.Update(new(now, position, Speed, 0.05f, danger, playerMoves?.Invoke(t) ?? false, true, boss, range, stepBackIn, side), hints);
            if (walkTo is { } destination && (destination - position).Length() is > 0.05f and var left)
                position += Math.Min(Speed * Frame, left) * (destination - position).Normalized();
            var distance = (position - boss.Position).Length();
            if (distance <= range)
                attacking += Frame;
            furthest = Math.Max(furthest, distance);
        }
        return (position, hit, attacking, furthest);
    }

    [TestMethod]
    public void Leaves_late_stands_just_outside_and_comes_back()
    {
        var (end, hit, attacking, furthest) = Play(5, 10, 10);
        Assert.IsFalse(hit);
        Assert.IsTrue(furthest is > 10 and < 11, $"went out to {furthest}");
        Assert.IsTrue((end - default(WPos)).Length() <= 6.5f, $"ended at {end}");
        Assert.IsTrue(attacking > 7, $"in reach for {attacking} of 10 seconds");
    }

    [TestMethod]
    public void Comes_back_to_the_side_the_next_attack_needs()
    {
        // the boss looks along Z and the player stands on its flank
        var (flank, _, _, _) = Play(5, 10, 10, side: Positional.Flank);
        Assert.IsTrue(StepOutPlanner.IsAt(World.Boss(), flank, Positional.Flank) && MathF.Abs(flank.Z) < 3, $"already right, but went to {flank}");
        var (rear, hit, attacking, _) = Play(5, 10, 10, side: Positional.Rear);
        Assert.IsFalse(hit);
        Assert.IsTrue(rear.Z < -MathF.Abs(rear.X), $"ended at {rear}");
        Assert.IsTrue((rear - default(WPos)).Length() <= 6.5f, $"ended at {rear}");
        Assert.IsTrue(attacking > 7, $"in reach for {attacking} of 10 seconds");
    }

    [TestMethod]
    public void Stays_out_if_coming_back_is_switched_off()
    {
        var (end, hit, _, _) = Play(5, 10, 10, stepBackIn: false);
        Assert.IsFalse(hit);
        Assert.IsTrue((end - default(WPos)).Length() > 10);
    }

    [TestMethod]
    public void Never_fights_over_the_controls()
    {
        var (end, _, _, _) = Play(5, 10, 10, _ => true);
        Assert.AreEqual(new WPos(5, 0), end);
    }

    [TestMethod]
    public void Does_not_drag_somebody_back_who_moved_on()
    {
        // the player touches the keys right after the hit
        var (end, hit, _, _) = Play(5, 10, 10, t => t is > 4.95f and < 5.1f);
        Assert.IsFalse(hit);
        Assert.IsTrue((end - default(WPos)).Length() > 10);
    }

    [TestMethod]
    public void Waits_outside_while_the_next_attack_is_coming()
    {
        var hints = World.Hints();
        hints.AddForbiddenZone(ShapeDistance.Circle(default, 10), World.In(1));
        var boss = World.Boss(0, 0, 3);
        var planner = new StepOutPlanner();
        var danger = new DangerReport(DangerLevel.Leave) { Exit = new WPos(10.3f, 0) };
        var input = new StepOutPlanner.Input(World.Now, new(9, 0), Speed, 0.05f, danger, false, true, boss, 6.5f, true);
        Assert.IsNotNull(planner.Update(input, hints));
        Assert.IsNull(planner.Update(input with { Position = new(10.3f, 0), Danger = default }, hints));
        Assert.AreEqual(StepOutPlanner.Phase.Waiting, planner.Current);
        hints.ForbiddenZones.Clear();
        Assert.IsNotNull(planner.Update(input with { Position = new(10.3f, 0), Danger = default }, hints));
        Assert.AreEqual(StepOutPlanner.Phase.Returning, planner.Current);
    }
}

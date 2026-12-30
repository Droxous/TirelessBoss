using BossMod.Survival;

namespace BossMod.Tests;

[TestClass]
public sealed class LethalTest
{
    private const uint Rock = 0x1234;

    private static DangerReport Scan(AIHints hints, WPos position, float margin = 0.3f)
    {
        hints.Normalize();
        return new DangerScanner().Scan(hints, new(position, 6, World.Now, 0.05f, margin));
    }

    [TestMethod]
    public void If_no_spot_is_safe_the_deadly_attack_is_the_one_to_avoid()
    {
        var hints = World.Hints();
        hints.AddForbiddenZone(ShapeDistance.Circle(default, 40), World.In(3), 5); // everywhere
        hints.AddForbiddenZone(ShapeDistance.Circle(default, 8), World.In(3.2f), 6);
        Assert.AreEqual(DangerLevel.Unavoidable, Scan(hints, new(5, 0)).Level);

        hints.LethalHits.Add(new(6, default, World.In(3)));
        var danger = Scan(hints, new(5, 0));
        Assert.IsTrue(danger is { InDanger: true, Deadly: true, Source: 6 }, $"{danger}");
        Assert.IsTrue(danger.Exit!.Value.ToWDir().Length() > 8);
    }

    [TestMethod]
    public void Areas_of_modules_are_recognised_by_their_time()
    {
        var hints = World.Hints();
        hints.LethalHits.Add(new(6, default, World.In(3)));
        Assert.IsTrue(DangerScanner.IsDeadly(hints, World.In(3.3f), 0));
        Assert.IsFalse(DangerScanner.IsDeadly(hints, World.In(5), 0));
        Assert.IsFalse(DangerScanner.IsDeadly(hints, World.In(3), 7));
    }

    [TestMethod]
    public void A_deadly_area_is_left_earlier()
    {
        // walking out takes half a second, the usual time to spare is 0.3 seconds, and about one second is left
        var hints = World.Hints();
        hints.AddForbiddenZone(ShapeDistance.Circle(default, 8), World.In(1.9f), 6);
        var usual = Scan(hints, new(5.3f, 0));
        hints.LethalHits.Add(new(6, default, World.In(1.9f)));
        var deadly = Scan(hints, new(5.3f, 0));
        Assert.AreEqual(usual.Slack, deadly.Slack, 0.01f);
        Assert.IsTrue(usual.Slack is > 0.3f and < 0.6f, $"{usual}");
        Assert.AreEqual(DangerLevel.Watch, usual.Level);
        Assert.AreEqual(DangerLevel.Leave, deadly.Level);
    }

    [TestMethod]
    public void An_attack_goes_before_a_debuff_that_only_hurts()
    {
        // the cure is in the middle of an attack that takes the whole time
        var hints = World.Hints();
        hints.Affliction = new(1, "Curse", new(AfflictionKind.RunsOut, Cure.Touch)) { EndsAt = World.In(4) };
        hints.AddForbiddenZone(ShapeDistance.InvertedCircle(default, 1), World.Now, DebuffWatch.CureZone);
        hints.AddForbiddenZone(ShapeDistance.Circle(default, 8), World.Now, 6);
        var danger = Scan(hints, new(7, 0));
        Assert.IsTrue(danger is { InDanger: true, IsCure: false }, $"{danger}");
        Assert.IsTrue(danger.Exit!.Value.ToWDir().Length() > 8);
    }

    [TestMethod]
    public void Whoever_hid_shows_what_to_hide_behind()
    {
        RaidwideStudy.Obstacle[] rocks = [new(Rock, new(10, 0), 2), new(Rock, new(0, 10), 2), new(9, new(-10, 0), 2)];
        RaidwideStudy.Witness[] witnesses = [new(new(14, 0), false, 0), new(new(0.5f, 13), false, 0), new(new(-14, 0), true, 1), new(new(5, 5), true, 1)];
        Assert.AreEqual(Rock, RaidwideStudy.FindCover(default, witnesses, rocks));
        // one of them got away without hiding, so it was something else
        Assert.IsNull(RaidwideStudy.FindCover(default, [.. witnesses, new(new(7, 7), false, 0)], rocks));
        Assert.IsNull(RaidwideStudy.FindCover(default, [new(new(14, 0), true, 1), new(new(3, 3), true, 1)], rocks));
    }

    [TestMethod]
    public void The_way_out_of_an_attack_from_the_middle_leads_behind_the_rock()
    {
        var hints = World.Hints();
        hints.AddForbiddenZone(RaidwideStudy.Exposed(default, [new(Rock, new(10, 0), 2)]), World.In(5), 6);
        var danger = Scan(hints, new(8, 6));
        var spot = danger.Exit!.Value;
        Assert.IsTrue(spot.X > 11 && RaidwideStudy.Covers(new(Rock, new(10, 0), 2), default, spot), $"{spot}");
    }

    [TestMethod]
    public void Damage_that_gets_less_with_distance_tells_how_far_to_go()
    {
        RaidwideStudy.Witness[] witnesses = [new(new(3, 0), true, 0.9f), new(new(8, 0), true, 0.6f), new(new(15, 0), true, 0.22f), new(new(0, 19), true, 0.2f)];
        Assert.AreEqual(15f, RaidwideStudy.FindFalloff(default, witnesses)!.Value, 0.01f);
        Assert.IsNull(RaidwideStudy.FindFalloff(default, witnesses.Select(w => w with { Share = 0.3f })));
    }

    [TestMethod]
    public void The_lists_of_supported_fights_are_there()
    {
        Assert.AreEqual(9f, Knowledge.Puddle(0x1E858E));
        Assert.IsNull(Knowledge.Puddle(1));
        Assert.IsTrue(Knowledge.IsEnrage(1474));
        Assert.IsFalse(Knowledge.IsEnrage(1357), "that one is only strong if nobody did the mechanic");
    }

    [TestMethod]
    public void Warnings_say_what_to_do_about_a_debuff()
    {
        var doom = new AfflictionReport(1, "Doom", new(AfflictionKind.RunsOut, Cure.Unknown, true)) { EndsAt = World.In(5), Spot = new(-10, 0) };
        string? text(AfflictionReport d) => Warning.For(d, default, default, World.Now)?.Text;
        StringAssert.StartsWith(text(doom), "Doom: move ");
        Assert.AreEqual("Doom: get healed to full", text(doom with { Spot = null, What = new(AfflictionKind.RunsOut, Cure.Healed, true) }));
        Assert.IsNull(text(doom with { EndsAt = World.In(30) }));
        Assert.IsNull(text(doom with { ComingOff = true }));
        Assert.AreEqual("Stand still", text(doom with { What = new(AfflictionKind.StandStillAtEnd), EndsAt = World.In(2) }));
        Assert.AreEqual("Kill it", Warning.For([new(6, default, World.In(8)) { Enrage = true }], World.Now)?.Text);
        Assert.IsNull(Warning.For([new(6, default, World.In(8))], World.Now), "that one can be walked out of");
    }
}

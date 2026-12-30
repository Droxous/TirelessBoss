using BossMod.Survival;

namespace BossMod.Tests;

[TestClass]
public sealed class ActionGuardTest
{
    private static readonly ActionID Any = new(ActionType.Spell, 90);
    private readonly SurvivalConfig _config = new();
    private readonly Actor _boss = World.Boss();

    public static IEnumerable<object[]> Jobs => Enum.GetValues<Class>().Where(c => c.GetRole() is Role.Tank or Role.Healer or Role.Melee or Role.Ranged).Select(c => new object[] { c });

    private static ActionDefinition Attack(float range, float positionLock = 0) => new(Any) { AllowedTargets = ActionTargets.Hostile, Range = range, PositionLock = positionLock };

    // running straight away from the boss, out of its circle
    private static DangerReport Fleeing(float slack, bool turningChangesCourse = false) => new(slack <= 0.3f ? DangerLevel.Leave : DangerLevel.Watch)
    {
        Slack = slack,
        TimeToHit = slack + 0.5f,
        Exit = new WPos(12, 0),
        ExitDistance = 3,
        Fleeing = true,
        TurningChangesCourse = turningChangesCourse,
    };

    private HoldReason Check(Class job, ActionDefinition def, DangerReport danger, Actor? target = null, float facing = 90, float castTime = 0, float priority = 4000, bool manual = false)
    {
        var hints = World.Hints();
        hints.Danger = danger;
        var entry = new ActionQueue.Entry(Any, target ?? _boss, priority, 0, 0, castTime, 0, default, null, manual, false);
        return ActionGuard.Check(entry, def, World.Player(job, 9, 0, facing), hints, _config);
    }

    [TestMethod]
    [DynamicData(nameof(Jobs))]
    public void No_job_turns_back_to_the_boss_when_time_is_short(Class job)
    {
        foreach (var range in new[] { 3f, 15f, 20f, 25f })
            Assert.AreEqual(HoldReason.TurnsYouBack, Check(job, Attack(range), Fleeing(0.2f)));
    }

    [TestMethod]
    [DynamicData(nameof(Jobs))]
    public void No_job_turns_back_if_that_changes_where_it_runs(Class job)
        => Assert.AreEqual(HoldReason.TurnsYouBack, Check(job, Attack(25), Fleeing(3, true)));

    [TestMethod]
    [DynamicData(nameof(Jobs))]
    public void No_job_uses_an_attack_that_roots_it_while_running(Class job)
        => Assert.AreEqual(HoldReason.RootsYou, Check(job, Attack(20, 0.33f), Fleeing(3)));

    [TestMethod]
    [DataRow(Class.DRG, 0.8f, HoldReason.BackSoon)]
    [DataRow(Class.DRG, 3f, HoldReason.None)]
    [DataRow(Class.PLD, 0.8f, HoldReason.BackSoon)]
    [DataRow(Class.BLM, 0.8f, HoldReason.None)] // that is its real attack
    public void A_weak_ranged_attack_is_only_worth_it_if_the_way_back_takes_a_while(Class job, float backIn, HoldReason expected)
    {
        var hints = World.Hints();
        hints.BackInReachIn = backIn;
        var entry = new ActionQueue.Entry(Any, _boss, 4000, 0, 0, 0, 0, default, null, false, false);
        Assert.AreEqual(expected, ActionGuard.Check(entry, Attack(job == Class.BLM ? 25 : 20), World.Player(job, 14, 0), hints, _config));
    }

    [TestMethod]
    public void A_weak_ranged_attack_goes_off_once_outside_if_turning_costs_nothing()
    {
        var out_ = Fleeing(0) with { JustOut = true };
        Assert.AreEqual(HoldReason.None, Check(Class.DRG, Attack(20), out_));
        Assert.AreEqual(HoldReason.TurnsYouBack, Check(Class.DRG, Attack(20), out_ with { TurningChangesCourse = true }));
    }

    [TestMethod]
    [DynamicData(nameof(Jobs))]
    public void Every_job_attacks_normally_when_it_is_safe(Class job)
    {
        Assert.AreEqual(HoldReason.None, Check(job, Attack(20, 0.33f), default));
        Assert.AreEqual(HoldReason.None, Check(job, Attack(25), default, castTime: 2.5f));
    }

    [TestMethod]
    [DynamicData(nameof(Jobs))]
    public void Every_job_may_use_buffs_and_defensive_skills_while_running(Class job)
        => Assert.AreEqual(HoldReason.None, Check(job, new(Any) { AllowedTargets = ActionTargets.Self }, Fleeing(0.1f), World.Player(job, 9, 0)));

    [TestMethod]
    public void Weak_ranged_attacks_of_melee_jobs_are_never_worth_turning_around_for()
    {
        // eleven yalms from a boss of five, with plenty of time: Piercing Talon and the like still wait
        var hints = World.Hints();
        hints.Danger = Fleeing(4) with { Exit = new WPos(15, 0) };
        var entry = new ActionQueue.Entry(Any, _boss, 4000, 0, 0, 0, 0, default, null, false, false);
        Assert.AreEqual(HoldReason.TurnsYouBack, ActionGuard.Check(entry, Attack(20), World.Player(Class.DRG, 11, 0, 90), hints, _config));
        Assert.AreEqual(HoldReason.TurnsYouBack, ActionGuard.Check(entry, Attack(20), World.Player(Class.WAR, 11, 0, 90), hints, _config));
        // a bard loses nothing by shooting over the shoulder
        Assert.AreEqual(HoldReason.None, ActionGuard.Check(entry, Attack(25), World.Player(Class.BRD, 11, 0, 90), hints, _config));
    }

    [TestMethod]
    public void Attacks_that_need_no_turn_are_allowed_while_running()
    {
        Assert.AreEqual(HoldReason.None, Check(Class.DRG, Attack(3), Fleeing(0.2f), facing: -90)); // walking backwards
        Assert.AreEqual(HoldReason.None, Check(Class.DRG, Attack(20), Fleeing(0.2f), World.Boss(16, 0, 1))); // that enemy is on the way out
    }

    [TestMethod]
    public void Casts_and_jumps_must_fit_into_the_time_that_is_left()
    {
        var standing = Fleeing(2) with { Fleeing = false };
        Assert.AreEqual(HoldReason.CastTooLong, Check(Class.BLM, Attack(25), standing, castTime: 2.5f));
        Assert.AreEqual(HoldReason.None, Check(Class.BLM, Attack(25), standing, castTime: 1.5f));
        Assert.AreEqual(HoldReason.None, Check(Class.DRG, Attack(20, 0.33f), standing));
        Assert.AreEqual(HoldReason.RootsYou, Check(Class.DRG, Attack(20, 0.33f), standing with { Slack = 0.2f }));
    }

    [TestMethod]
    public void Own_button_presses_go_through_unless_asked_otherwise()
    {
        Assert.AreEqual(HoldReason.None, Check(Class.DRG, Attack(20), Fleeing(0.1f), manual: true));
        _config.GuardManual = true;
        Assert.AreEqual(HoldReason.TurnsYouBack, Check(Class.DRG, Attack(20), Fleeing(0.1f), manual: true));
        Assert.AreEqual(HoldReason.None, Check(Class.DRG, Attack(20), Fleeing(0.1f), manual: true, priority: ActionQueue.Priority.ManualEmergency));
    }

    [TestMethod]
    public void The_mode_decides_how_careful_it_is()
    {
        _config.Mode = SurvivalConfig.GuardMode.Relaxed;
        Assert.AreEqual(HoldReason.None, Check(Class.DRG, Attack(20), Fleeing(0.8f)));
        Assert.AreEqual(HoldReason.TurnsYouBack, Check(Class.DRG, Attack(20), Fleeing(0.1f)));
        _config.Mode = SurvivalConfig.GuardMode.Strict;
        Assert.AreEqual(HoldReason.TurnsYouBack, Check(Class.BRD, Attack(25), Fleeing(4)));
        _config.GuardActions = false;
        Assert.AreEqual(HoldReason.None, Check(Class.BRD, Attack(25), Fleeing(0)));
    }
}

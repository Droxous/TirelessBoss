using BossMod.Services;
using BossMod.Survival;
using System.Numerics;
using System.Reflection;

namespace BossMod.Tests;

// whole frames: the world, the guard and the choice of the next action work together like in the game
[TestClass]
[DoNotParallelize]
public sealed class SurvivalGuardTest : IDisposable
{
    private const float FrameTime = 0.02f;
    private static readonly ActionID Talon = ActionID.MakeSpell(DRG.AID.PiercingTalon);
    private static readonly ActionID Thrust = ActionID.MakeSpell(DRG.AID.TrueThrust);
    private static readonly ActionID Litany = ActionID.MakeSpell(DRG.AID.BattleLitany);
    private static readonly ActionID ElusiveJump = ActionID.MakeSpell(DRG.AID.ElusiveJump);

    private sealed class Movement : IMovementOverride
    {
        public bool Requested;
        public bool Relative;
        public bool Led;
        public bool IsMoving() => Requested;
        public bool IsMoveRequested() => Requested;
        public bool IsForceUnblocked() => false;
        public bool FollowPathActive() => Led;
        public WDir UserMove => default;
        public bool TurningChangesCourse => Relative && Requested;
    }

    private sealed class Actions : IAmex
    {
        public ActionTweaksConfig Config { get; } = new();
        public float EffectiveAnimationLock => 0;
        public float AnimationLockDelayEstimate => 0;
        public float ComboTimeLeft => 0;
        public bool MacroCapture { get; set; }
        public void QueueManualActions() { }
        public void FinishActionGather() { }
        public ActionID AdjustAction(ActionID action) => action;
    }

    private readonly WorldState _ws = new(10000000, "test");
    private readonly AIHints _hints = World.Hints();
    private readonly Movement _movement = new();
    private static readonly ActionID ArmsLength = ActionID.MakeSpell(ClassShared.AID.ArmsLength);
    private static readonly ActionID Feint = ActionID.MakeSpell(ClassShared.AID.Feint);
    private readonly AttackMemory _memory = new();
    private readonly BossMod.Autorotation.FightControl _control = new();
    private readonly SurvivalGuard _guard;
    private readonly Actor _player;
    private readonly Actor _boss;
    private float _time;

    [ClassInitialize]
    public static void Initialize(TestContext _)
    {
        var everyone = new BitMask(ulong.MaxValue);
        void define(ActionDefinition def)
        {
            if (ActionDefinitions.Instance[def.ID] == null)
                typeof(ActionDefinitions).GetMethod("Register", BindingFlags.NonPublic | BindingFlags.Instance, [typeof(ActionID), typeof(ActionDefinition)])!.Invoke(ActionDefinitions.Instance, [def.ID, def]);
        }
        define(new(Talon) { AllowedClasses = everyone, AllowedTargets = ActionTargets.Hostile, Range = 20 });
        define(new(Thrust) { AllowedClasses = everyone, AllowedTargets = ActionTargets.Hostile, Range = 3 });
        define(new(Litany) { AllowedClasses = everyone, AllowedTargets = ActionTargets.Self });
        define(new(ArmsLength) { AllowedClasses = everyone, AllowedTargets = ActionTargets.Self });
        define(new(Feint) { AllowedClasses = everyone, AllowedTargets = ActionTargets.Hostile, Range = 10 });
        define(new(ElusiveJump) { AllowedClasses = everyone, AllowedTargets = ActionTargets.Self });
        define(new(ActionDefinitions.IDSprint) { AllowedClasses = everyone, AllowedTargets = ActionTargets.Self });
    }

    public SurvivalGuardTest()
    {
        _guard = new(_ws, _hints, _movement, new Actions(), new ConfigRoot(new FileInfo("no-such-file")).Loaded(), _memory, _control);
        _ws.Execute(new ActorState.OpCreate(1, 0, 0, 0, "Player", 0, ActorType.Player, Class.DRG, 100, new(5, 0, 0, -MathF.PI / 2), 0.5f, new(100000, 100000, 0, 10000, 10000), true, true, 0, 0));
        _ws.Execute(new ActorState.OpCreate(2, 0, 2, 0, "Boss", 0, ActorType.Enemy, Class.None, 100, default, 3, new(1000000, 1000000, 0, 0, 0), true, false, 0, 0));
        _ws.Execute(new PartyState.OpModify(0, new PartyState.Member(1, 1, false, AllianceLetter.None)));
        _ws.Execute(new ActorState.OpCombat(1, true));
        _ws.Execute(new ActorState.OpTarget(1, 2));
        _player = _ws.Actors.Find(1)!;
        _boss = _ws.Actors.Find(2)!;
    }

    public void Dispose() => _guard.Dispose();

    // runs one frame the way the plugin does and returns what would be used
    private ActionID Frame(float zoneRadius, float hitAt, Vector2 move, params ActionID[] queue) => Frame(zoneRadius, hitAt, move, null, queue);

    private ActionID Frame(float zoneRadius, float hitAt, Vector2 move, Action<AIHints>? setup, params ActionID[] queue)
    {
        _time += FrameTime;
        _ws.Execute(new WorldState.OpFrameStart(new(World.In(_time), 0, 0, FrameTime, FrameTime, 1), default, default, default));
        var position = _player.PosRot + new Vector4(move.X, 0, move.Y, 0) * 6 * FrameTime;
        if (move != default)
            position.W = MathF.Atan2(move.X, move.Y);
        _ws.Execute(new ActorState.OpMove(1, position));

        _hints.Clear();
        _hints.PathfindMapBounds = new ArenaBoundsCircle(25);
        _hints.PathfindMapCenter = default;
        var enemy = new AIHints.Enemy(_boss, 0, false, "");
        _hints.PotentialTargets.Add(enemy);
        _hints.Enemies[_boss.CharacterSpawnIndex] = enemy;
        if (_time < hitAt)
            _hints.AddForbiddenZone(ShapeDistance.Circle(default, zoneRadius), World.In(hitAt), 2);
        setup?.Invoke(_hints);
        _hints.Normalize();
        var priority = 4000f;
        foreach (var action in queue)
            _hints.ActionsToExecute.Push(action, action == Litany ? _player : _boss, priority--);
        _guard.Update();
        return _hints.ActionsToExecute.FindBest(_ws, _player, _ws.Client.Cooldowns, 0, _hints, 0, false).Action;
    }

    [TestMethod]
    public void A_dragoon_running_out_never_throws_the_talon_until_it_is_out()
    {
        _movement.Requested = _movement.Relative = true;
        var used = new List<(float Distance, ActionID Action)>();
        for (var i = 0; i < 150; ++i)
            used.Add(((_player.Position - _boss.Position).Length(), Frame(10, 3, new(1, 0), Talon, Litany)));

        Assert.IsFalse(used.Any(u => u.Distance < 10 && u.Action == Talon), "used Piercing Talon inside of the circle");
        Assert.IsTrue(used.Any(u => u.Distance < 10 && u.Action == Litany), "buffs have to go on");
        Assert.IsTrue(used.Any(u => u.Distance > 11 && u.Action == Talon), "attacks have to go on outside");
    }

    [TestMethod]
    public void It_does_not_claim_to_move_while_another_plugin_walks()
    {
        Frame(10, 3, default);
        Assert.IsTrue(_guard.WillMove);
        _movement.Led = true;
        for (var i = 0; i < 60; ++i)
            Frame(10, 3, default);
        Assert.IsFalse(_guard.WillMove || _guard.MovesPlayer);
    }

    [TestMethod]
    public void Arms_length_goes_off_right_before_a_push_into_danger()
    {
        Assert.AreEqual(Thrust, Frame(0.1f, 0, default, h => h.Knockbacks.Add((World.In(3), true)), Thrust));
        Assert.AreEqual(Thrust, Frame(0.1f, 0, default, h => h.Knockbacks.Add((World.In(1), false)), Thrust));
        Assert.AreEqual(ArmsLength, Frame(0.1f, 0, default, h => h.Knockbacks.Add((World.In(1), true)), Thrust));
    }

    [TestMethod]
    public void A_hit_without_a_way_out_is_softened()
    {
        // the whole arena goes off
        Assert.AreEqual(Thrust, Frame(100, 4, default, Thrust));
        _time = 3;
        Assert.AreEqual(Feint, Frame(100, 4, default, Thrust));
    }

    [TestMethod]
    public void Whoever_fights_also_uses_the_defensive_skills()
    {
        _control.TakeOver("Tireless Combat");
        _time = 3;
        Assert.AreEqual(Thrust, Frame(100, 4, default, Thrust));
        // getting out of danger stays here
        Assert.AreEqual(ArmsLength, Frame(0.1f, 0, default, h => h.Knockbacks.Add((World.In(_time + 1), true)), Thrust));
        _control.GiveBack("Tireless Combat");
        Assert.AreEqual(Feint, Frame(100, 4, default, Thrust));
    }

    [TestMethod]
    public void A_scratch_is_not_worth_a_cooldown()
    {
        var attack = new ActionID(ActionType.Spell, 12345);
        _memory.ObserveDamage(12345, false, 4000, 100000);
        _ws.Execute(new ActorState.OpCastInfo(2, new() { Action = attack, TotalTime = 5 }));
        _time = 3;
        Assert.AreEqual(Thrust, Frame(100, 4, default, Thrust));
    }

    [TestMethod]
    public void The_reason_is_reported()
    {
        _movement.Requested = _movement.Relative = true;
        for (var i = 0; i < 5; ++i)
            Frame(10, 3, new(1, 0), Talon);
        Assert.AreEqual((Talon, HoldReason.TurnsYouBack), _hints.HeldAction);
    }

    [TestMethod]
    public void Standing_at_the_boss_it_attacks_on_until_it_has_to_go()
    {
        var steppedOutAt = 0f;
        for (var i = 0; i < 250 && steppedOutAt == 0; ++i)
        {
            var action = Frame(10, 5, default, Thrust);
            if (_guard.MovesPlayer)
                steppedOutAt = _time;
            else
                Assert.AreEqual(Thrust, action, $"at {_time}");
        }
        // a second to walk five yalms, and the time for ping, server and margin
        Assert.IsTrue(steppedOutAt is > 2.5f and < 3.5f, $"{steppedOutAt}");
        Assert.IsNotNull(_hints.ForcedMovement);
        Assert.IsTrue(_hints.ForcedMovement.Value.X > 0);
    }

    [TestMethod]
    public void It_does_not_move_a_player_who_steers()
    {
        _movement.Requested = true;
        for (var i = 0; i < 200; ++i)
        {
            Frame(10, 4.5f, default, Thrust);
            Assert.IsNull(_hints.ForcedMovement);
        }
    }

    [TestMethod]
    public void It_does_not_move_anybody_outside_of_combat()
    {
        _ws.Execute(new ActorState.OpCombat(1, false));
        for (var i = 0; i < 200; ++i)
        {
            Frame(10, 4.5f, default);
            Assert.IsNull(_hints.ForcedMovement);
        }
    }

    [TestMethod]
    public void It_leaves_movement_to_others_who_want_it()
    {
        _hints.ForcedMovement = null;
        for (var i = 0; i < 200; ++i)
            Frame(10, 4.5f, default);
        Assert.IsTrue(_guard.MovesPlayer);
        _hints.ForcedMovement = new(0, 0, 1);
        _guard.Update();
        Assert.IsFalse(_guard.MovesPlayer);
        Assert.AreEqual(new Vector3(0, 0, 1), _hints.ForcedMovement);
    }

    [TestMethod]
    public void When_it_is_too_late_to_walk_it_jumps_to_safety()
    {
        // five yalms to go and half a second left
        var action = Frame(10, FrameTime + 0.5f, default, Thrust);
        Assert.IsTrue(action == ActionDefinitions.IDSprint || action == ElusiveJump, $"{action}");
        var jump = _hints.ActionsToExecute.Entries.Single(e => e.Action == ElusiveJump);
        // the jump goes backwards, so it has to face the boss
        var landing = _player.Position - 15 * jump.FacingAngle!.Value.ToDirection();
        Assert.IsTrue(DangerScanner.IsSpotSafe(_hints, landing, World.In(10)), $"{landing}");
    }

    [TestMethod]
    public void It_keeps_moving_near_the_same_spot_when_standing_still_would_freeze()
    {
        var start = _player.Position;
        for (var i = 0; i < 200; ++i)
        {
            Frame(0.1f, 0, _hints.ForcedMovement is { } way ? new(way.X, way.Z) : default, h => h.AddSpecialMode(AIHints.SpecialMode.MustMove, World.In(0)));
            Assert.IsTrue(_hints.ForcedMovement is { } now && now != default, $"stood still in frame {i}");
            Assert.IsTrue((_player.Position - start).Length() < 3, "ran away");
        }
        Frame(0.1f, 0, default);
        Assert.IsNull(_hints.ForcedMovement);
    }

    [TestMethod]
    public void It_rather_freezes_than_walks_into_something()
    {
        Frame(0.1f, 0, default, h =>
        {
            h.AddSpecialMode(AIHints.SpecialMode.MustMove, World.In(0));
            h.AddForbiddenZone(ShapeDistance.Donut(_player.Position, 0.5f, 60), World.In(0.5f), 2);
        });
        Assert.IsNull(_hints.ForcedMovement);
    }

    [TestMethod]
    public void It_does_not_walk_out_of_an_area_that_kills_whoever_leaves()
    {
        Frame(10, 0.5f, default, h => h.Affliction = new(1, "Hellish Earth", new(AfflictionKind.Confined, Deadly: true)));
        Assert.IsNull(_hints.ForcedMovement);
        Frame(10, 0.5f, default);
        Assert.IsNotNull(_hints.ForcedMovement);
    }

    [TestMethod]
    public void A_deadly_attack_at_the_player_gets_a_defensive_skill()
    {
        _memory.ObserveKill(77, false);
        var lethal = new LethalHit(2, ActionID.MakeSpell((DRG.AID)77), World.In(1)) { AtPlayer = true };
        Assert.AreEqual(Thrust, Frame(0.1f, 0, default, h => h.LethalHits.Add(lethal with { At = World.In(4) }), Thrust));
        Assert.AreEqual(Thrust, Frame(0.1f, 0, default, h => h.LethalHits.Add(lethal with { Enrage = true }), Thrust));
        Assert.AreEqual(Feint, Frame(0.1f, 0, default, h => h.LethalHits.Add(lethal), Thrust));
    }

    [TestMethod]
    public void Rotations_do_not_change_the_target_while_leaving()
    {
        _movement.Requested = true;
        Frame(10, 3, new(1, 0));
        _hints.ForcedTarget = _boss;
        _guard.Update();
        Assert.IsNull(_hints.ForcedTarget);
    }
}

internal static class ConfigRootExtensions
{
    public static ConfigRoot Loaded(this ConfigRoot root)
    {
        root.Reload([], [typeof(Service).Assembly]);
        return root;
    }
}

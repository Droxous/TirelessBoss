using BossMod.Autorotation;
using BossMod.Services;
using BossMod.Survival;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace BossMod.Tests;

// another plugin presses the buttons, this one only moves the character
[TestClass]
[DoNotParallelize]
public sealed class FightControlTest : IDisposable
{
    private const string Combat = "Tireless Combat";
    private static readonly ActionID Thrust = ActionID.MakeSpell(DRG.AID.VorpalThrust);
    private static readonly ActionID Sentinel = ActionID.MakeSpell(PLD.AID.Sentinel);
    private static readonly ActionID ArmsLength = ActionID.MakeSpell(ClassShared.AID.ArmsLength);
    private static readonly ActionID Duty = new(ActionType.Spell, 999001);

    private static readonly List<string> _ran = [];

    private abstract class Recorder(RotationModuleManager manager, Actor player) : RotationModule(manager, player)
    {
        public override void Execute(StrategyValues strategy, ref Actor? primaryTarget, float estimatedAnimLockDelay, bool isMoving) => _ran.Add($"{GetType().Name}:{Hints.GoalZones.Count}");
    }

    private sealed class Rotation(RotationModuleManager manager, Actor player) : Recorder(manager, player);
    private sealed class Encounter(RotationModuleManager manager, Actor player) : Recorder(manager, player);

    private readonly WorldState _ws = new(10000000, "test");
    private readonly AIHints _hints = World.Hints();
    private readonly FightControl _control = new();
    private readonly RotationModuleManager _manager;
    private readonly DirectoryInfo _plans = Directory.CreateTempSubdirectory("tireless-boss-");
    private readonly Actor _player;
    private readonly Actor _boss;

    [ClassInitialize]
    public static void Initialize(TestContext _)
    {
        static void define(ActionDefinition def)
        {
            if (ActionDefinitions.Instance[def.ID] == null)
                typeof(ActionDefinitions).GetMethod("Register", BindingFlags.NonPublic | BindingFlags.Instance, [typeof(ActionID), typeof(ActionDefinition)])!.Invoke(ActionDefinitions.Instance, [def.ID, def]);
        }
        static BitMask classes(params Class[] all)
        {
            var res = new BitMask();
            foreach (var c in all)
                res.Set((int)c);
            return res;
        }
        define(new(Thrust) { AllowedClasses = classes(Class.LNC, Class.DRG), AllowedTargets = ActionTargets.Hostile, Range = 3 });
        define(new(Sentinel) { AllowedClasses = classes(Class.GLA, Class.PLD), AllowedTargets = ActionTargets.Self });
        define(new(ArmsLength) { AllowedClasses = classes(Class.PLD, Class.DRG, Class.BRD), AllowedTargets = ActionTargets.Self });
        define(new(Duty) { AllowedClasses = new(~0ul), AllowedTargets = ActionTargets.Hostile, Range = 25 });
        define(new(ActionDefinitions.IDSprint) { AllowedClasses = new(~0ul), AllowedTargets = ActionTargets.Self });
    }

    public FightControlTest()
    {
        _ran.Clear();
        _ws.Execute(new WorldState.OpFrameStart(new(World.Now, 0, 0, 0.02f, 0.02f, 1), default, default, default));
        _ws.Execute(new ActorState.OpCreate(1, 0, 0, 0, "Player", 0, ActorType.Player, Class.DRG, 53, new(15, 0, 0, -MathF.PI / 2), 0.5f, new(5000, 10000, 0, 10000, 10000), true, true, 0, 0));
        _ws.Execute(new ActorState.OpCreate(2, 0, 2, 0, "Boss", 0, ActorType.Enemy, Class.None, 53, default, 3, new(1000000, 1000000, 0, 0, 0), true, false, 0, 0));
        _ws.Execute(new PartyState.OpModify(0, new PartyState.Member(1, 1, false, AllianceLetter.None)));
        _ws.Execute(new ActorState.OpCombat(1, true));
        _ws.Execute(new ActorState.OpTarget(1, 2));
        _player = _ws.Actors.Find(1)!;
        _boss = _ws.Actors.Find(2)!;

        var options = Serialization.BuildSerializationOptions();
        // nothing is loaded from disk, only the event is needed
        var loader = (ModulePackService)RuntimeHelpers.GetUninitializedObject(typeof(ModulePackService));
        typeof(ModulePackService).GetField(nameof(ModulePackService.Modified))!.SetValue(loader, new Event());
        var nothing = new FileInfo(Path.Join(_plans.FullName, "nothing.json"));
        var database = new RotationDatabase((PresetDatabase)typeof(PresetDatabase).GetConstructors().Single().Invoke([nothing, nothing, options, null]), new PlanDatabase(nothing, _plans, options), loader);
        _manager = new(database, new BossModuleManager(_ws), _hints) { Control = _control };
    }

    public void Dispose()
    {
        _manager.Dispose();
        _plans.Delete(true);
    }

    private static Preset.ModuleSettings Module<T>(RotationModuleOrder order, Func<RotationModuleManager, Actor, RotationModule> build, Type? boss = null) where T : RotationModule
        => new(typeof(T), new(typeof(T).Name, "", "", "", RotationModuleQuality.Good, new(~0ul), 100, Order: order, RelatedBossModule: boss), build);

    private List<string> RunPreset()
    {
        var preset = new Preset("test");
        preset.Modules.Add(Module<Autorotation.MiscAI.Walker>(RotationModuleOrder.Movement, (m, a) => new Autorotation.MiscAI.Walker(m, a, _ran)));
        preset.Modules.Add(Module<Autorotation.MiscAI.AutoTarget>(RotationModuleOrder.HighLevel, (m, a) => new Autorotation.MiscAI.AutoTarget(m, a, _ran)));
        preset.Modules.Add(Module<Rotation>(RotationModuleOrder.Actions, (m, a) => new Rotation(m, a)));
        preset.Modules.Add(Module<Encounter>(RotationModuleOrder.Actions, (m, a) => new Encounter(m, a), typeof(FightControlTest)));
        _manager.Activate(preset, true);
        _ran.Clear();
        _hints.GoalZones.Clear();
        _manager.Update(0, false, false);
        return _ran;
    }

    [TestMethod]
    public void Only_one_plugin_can_have_the_fight()
    {
        Assert.IsFalse(_control.TakeOver(""));
        Assert.IsTrue(_control.TakeOver(Combat));
        Assert.IsTrue(_control.TakeOver(Combat));
        Assert.IsFalse(_control.TakeOver("Another"));
        Assert.IsFalse(_control.GiveBack("Another"));
        Assert.AreEqual(Combat, _control.Owner);
        Assert.IsTrue(_control.GiveBack(Combat));
        Assert.IsNull(_control.Owner);
        Assert.IsFalse(_control.GiveBack(Combat));
        Assert.IsTrue(_control.TakeOver("Another"));
    }

    [TestMethod]
    public void A_plugin_that_crashed_loses_the_fight()
    {
        _control.TakeOver(Combat);
        for (var i = 0; i < 500; ++i)
        {
            _control.Update(0.02f);
            _control.TakeOver(Combat);
        }
        Assert.AreEqual(Combat, _control.Owner);

        for (var i = 0; i < 145; ++i)
            _control.Update(0.02f);
        Assert.AreEqual(Combat, _control.Owner);
        for (var i = 0; i < 10; ++i)
            _control.Update(0.02f);
        Assert.IsNull(_control.Owner);
    }

    [TestMethod]
    public void A_loading_screen_is_no_crash()
    {
        _control.TakeOver(Combat);
        _control.Update(30);
        Assert.AreEqual(Combat, _control.Owner);
    }

    [TestMethod]
    public void Rotations_and_targeting_pause_while_movement_goes_on()
    {
        CollectionAssert.AreEqual(new[] { "AutoTarget:0", "Rotation:0", "Encounter:0", "Walker:0" }, RunPreset());

        _control.TakeOver(Combat);
        // and the character still gets a reason to walk up to the boss
        CollectionAssert.AreEqual(new[] { "Encounter:0", "Walker:1" }, RunPreset());

        _control.GiveBack(Combat);
        CollectionAssert.AreEqual(new[] { "AutoTarget:0", "Rotation:0", "Encounter:0", "Walker:0" }, RunPreset());
    }

    [TestMethod]
    public void Leaving_combat_does_not_bring_the_rotations_back()
    {
        _control.TakeOver(Combat);
        _ws.Execute(new ActorState.OpCombat(1, false));
        Assert.AreEqual(Combat, _control.Owner);
        CollectionAssert.AreEqual(new[] { "Encounter:0", "Walker:1" }, RunPreset());
    }

    [TestMethod]
    public void Somebody_else_in_a_story_fight_is_played_by_the_scripts()
    {
        _control.TakeOver(Combat);
        _ws.Execute(new ActorState.OpStatus(1, 0, new((uint)Roleplay.SID.RolePlaying, 0, DateTime.MaxValue, 0)));
        Assert.IsFalse(_control.Applies(_player));
        _hints.ActionsToExecute.Push(Thrust, _boss, ActionQueue.Priority.Medium);
        _control.RemoveJobSkills(_hints, _player);
        Assert.AreEqual(1, _hints.ActionsToExecute.Entries.Count);
    }

    [TestMethod]
    public void The_wanted_side_is_passed_on()
    {
        Assert.IsFalse(_control.SetPositional(Combat, (int)Positional.Rear, true));
        _control.TakeOver(Combat);
        Assert.IsFalse(_control.SetPositional("Another", (int)Positional.Rear, true));
        Assert.IsFalse(_control.SetPositional(Combat, 42, true));
        Assert.IsTrue(_control.SetPositional(Combat, (int)Positional.Rear, true));
        RunPreset();
        Assert.AreEqual((_boss, Positional.Rear, true, false), _hints.RecommendedPositional);

        // a boss that looks at the player can't be flanked
        _hints.RecommendedPositional = default;
        _ws.Execute(new ActorState.OpTarget(2, 1));
        RunPreset();
        Assert.AreEqual(Positional.Any, _hints.RecommendedPositional.Pos);

        _control.GiveBack(Combat);
        Assert.AreEqual(Positional.Any, _control.WantedPositional);
    }

    [TestMethod]
    public void Scripts_may_only_use_what_does_not_belong_to_the_job()
    {
        void push()
        {
            _hints.ActionsToExecute.Clear();
            _hints.ActionsToExecute.Push(Thrust, _boss, ActionQueue.Priority.High);
            _hints.ActionsToExecute.Push(Sentinel, _player, ActionQueue.Priority.VeryHigh);
            _hints.ActionsToExecute.Push(Duty, _boss, ActionQueue.Priority.High);
            _hints.ActionsToExecute.Push(ActionDefinitions.IDSprint, _player, ActionQueue.Priority.High);
            _hints.ActionsToExecute.Push(ArmsLength, _player, ActionQueue.Priority.High);
            _hints.ActionsToExecute.Push(ActionDefinitions.IDPotionPilgrim, _player, ActionQueue.Priority.High);
            _hints.ActionsToExecute.Push(Thrust, _boss, ActionQueue.Priority.ManualGCD, manual: true);
            _control.RemoveJobSkills(_hints, _player);
        }

        push();
        Assert.AreEqual(7, _hints.ActionsToExecute.Entries.Count);
        _control.TakeOver(Combat);
        push();
        CollectionAssert.AreEquivalent(new[] { Duty, ActionDefinitions.IDSprint, ArmsLength, ActionDefinitions.IDPotionPilgrim, Thrust }, _hints.ActionsToExecute.Entries.Select(e => e.Action).ToArray());
        Assert.IsTrue(_hints.ActionsToExecute.Entries.Single(e => e.Action == Thrust).Manual);
    }
}

// what other plugins get to know
[TestClass]
[DoNotParallelize]
public sealed class FightInfoTest : IDisposable
{
    private const uint Spell = 999100;

    private readonly WorldState _ws = new(10000000, "test");
    private readonly AIHints _hints = World.Hints();
    private readonly SurvivalConfig _config = new();
    private readonly SurvivalGuard _guard;
    private readonly FightInfo _info;
    private readonly AIHints.Enemy _enemy;

    public FightInfoTest()
    {
        _ws.Execute(new WorldState.OpFrameStart(new(World.Now, 0, 0, 0.02f, 0.02f, 1), default, default, default));
        _ws.Execute(new ActorState.OpCreate(1, 0, 0, 0, "Player", 0, ActorType.Player, Class.DRG, 53, new(5, 0, 0, MathF.PI / 2), 0.5f, new(5000, 10000, 0, 10000, 10000), true, true, 0, 0));
        _ws.Execute(new ActorState.OpCreate(2, 0, 2, 0, "Boss", 0, ActorType.Enemy, Class.None, 53, default, 3, new(1000000, 1000000, 0, 0, 0), true, false, 0, 0));
        _ws.Execute(new ActorState.OpCreate(3, 0, 1, 0, "Healer", 0, ActorType.Player, Class.WHM, 53, new(10, 0, 0, 0), 0.5f, new(5000, 10000, 0, 10000, 10000), true, true, 0, 0));
        _ws.Execute(new PartyState.OpModify(0, new PartyState.Member(1, 1, false, AllianceLetter.None)));
        _ws.Execute(new PartyState.OpModify(1, new PartyState.Member(3, 3, false, AllianceLetter.None)));
        _enemy = new(_ws.Actors.Find(2)!, 0, false, "");
        _hints.PotentialTargets.Add(_enemy);
        _hints.Enemies[_enemy.Actor.CharacterSpawnIndex] = _enemy;
        var root = new ConfigRoot(new FileInfo("no-such-file")).Loaded();
        _guard = new(_ws, _hints, new StandingStill(), new IdleActions(), root);
        _info = new(_ws, _hints, _guard, new ActionTweaksConfig(), _config, Serialization.BuildSerializationOptions());
    }

    public void Dispose() => _guard.Dispose();

    [TestMethod]
    public void Nothing_known_means_nothing_to_worry_about()
    {
        _guard.Update();
        Assert.AreEqual((0, float.MaxValue, 0f, false, false, -1f), _info.Danger);
        Assert.AreEqual(float.MaxValue, _info.NextDamageIn());
        Assert.AreEqual(0, _info.NextDamageType);
        Assert.AreEqual("[]", _info.PredictedDamage);
        Assert.AreEqual("[]", _info.Debuffs);
        Assert.AreEqual(0, _info.CleanseTargets.Count);
        Assert.AreEqual(float.MaxValue, _info.SpecialModeIn);
        Assert.AreEqual(HoldAnswer.Go, _info.ShouldHold(Spell, 2, 2.5f));
    }

    [TestMethod]
    public void Coming_hits_are_reported_by_kind()
    {
        _hints.AddPredictedDamage(new BitMask(0b11), World.In(8));
        _hints.AddPredictedDamage(new BitMask(0b01), World.In(3), AIHints.PredictedDamageType.Tankbuster);
        _hints.Normalize();
        Assert.AreEqual(3, _info.NextDamageIn(), 0.01f);
        Assert.AreEqual((int)AIHints.PredictedDamageType.Tankbuster, _info.NextDamageType);
        Assert.AreEqual(8, _info.NextDamageIn(AIHints.PredictedDamageType.Raidwide), 0.01f);
        Assert.AreEqual(float.MaxValue, _info.NextDamageIn(AIHints.PredictedDamageType.Shared));

        using var json = JsonDocument.Parse(_info.PredictedDamage);
        Assert.AreEqual(2, json.RootElement.GetArrayLength());
        Assert.AreEqual("Tankbuster", json.RootElement[0].GetProperty("Type").GetString());
        CollectionAssert.AreEqual(new ulong[] { 1, 3 }, json.RootElement[1].GetProperty("Players").EnumerateArray().Select(e => e.GetUInt64()).ToArray());
    }

    [TestMethod]
    public void Danger_and_the_reason_to_wait_are_reported()
    {
        _hints.AddForbiddenZone(ShapeDistance.Circle(default, 10), World.In(2), 2);
        _hints.Normalize();
        _guard.Update();
        Assert.IsTrue(_info.Danger.Level >= (int)DangerLevel.Watch);
        Assert.IsTrue(_info.Danger.TimeToHit is > 1 and <= 2, $"{_info.Danger.TimeToHit}");
        Assert.AreEqual(HoldAnswer.CastTooLong, _info.ShouldHold(Spell, 2, 5));
        Assert.AreEqual(2, _info.PositionSafeFor(new(1, 0, 1)), 0.01f);
        Assert.AreEqual(float.MaxValue, _info.PositionSafeFor(new(15, 0, 0)));
        Assert.AreEqual(0, _info.PositionSafeFor(new(100, 0, 0)));

        _hints.Danger = _hints.Danger with { Fleeing = true, Slack = 0.1f, Exit = new WPos(12, 0) };
        Assert.AreEqual(HoldAnswer.TurnsYouBack, _info.ShouldHold(Spell, 2, 0));
        Assert.AreEqual(HoldAnswer.Go, _info.ShouldHold(Spell, 1, 0)); // a buff
    }

    [TestMethod]
    public void Actions_that_would_hurt_are_refused()
    {
        _enemy.Priority = AIHints.Enemy.PriorityForbidden;
        Assert.AreEqual(HoldAnswer.ForbiddenTarget, _info.ShouldHold(Spell, 2, 0));
        Assert.AreEqual(AIHints.Enemy.PriorityForbidden, _info.TargetPriority(2));
        Assert.IsNull(_info.TargetPriority(77));

        _hints.AddSpecialMode(AIHints.SpecialMode.Pyretic, World.In(5));
        Assert.AreEqual(HoldAnswer.Go, _info.ShouldHold(Spell, 1, 0));
        Assert.AreEqual(5, _info.SpecialModeIn, 0.01f);
        _hints.ImminentSpecialMode = (AIHints.SpecialMode.Pyretic, World.In(0.5f));
        Assert.AreEqual(HoldAnswer.NoActionsAllowed, _info.ShouldHold(Spell, 1, 0));

        _hints.ImminentSpecialMode = default;
        _hints.MaxCastTime = 1;
        Assert.AreEqual(HoldAnswer.CastTooLong, _info.ShouldHold(Spell, 1, 1.5f));
    }

    [TestMethod]
    public void Debuffs_that_matter_for_healers_are_reported()
    {
        _hints.SetCleanseDeadline(1, World.In(6));
        _hints.SetDoomDeadline(0, World.In(10));
        CollectionAssert.AreEqual(new List<ulong> { 3 }, _info.CleanseTargets);
        using var json = JsonDocument.Parse(_info.Debuffs);
        Assert.AreEqual(2, json.RootElement.GetArrayLength());
        Assert.AreEqual(10, json.RootElement[0].GetProperty("DoomIn").GetSingle(), 0.01f);
        Assert.AreEqual(6, json.RootElement[1].GetProperty("CleanseIn").GetSingle(), 0.01f);
        Assert.AreEqual(0, json.RootElement[1].GetProperty("NoHealingFor").GetSingle());
    }

    [TestMethod]
    public void Looking_the_wrong_way_is_reported()
    {
        _hints.ForbiddenDirections.Add((0.Degrees(), 45.Degrees(), World.In(2)));
        Assert.IsFalse(_info.IsRotationSafe(0, 3));
        Assert.IsTrue(_info.IsRotationSafe(0, 1));
        Assert.IsTrue(_info.IsRotationSafe(MathF.PI, 3));
    }
}

internal sealed class StandingStill : IMovementOverride
{
    public bool IsMoving() => false;
    public bool IsMoveRequested() => false;
    public bool IsForceUnblocked() => false;
    public bool FollowPathActive() => false;
    public WDir UserMove => default;
    public bool TurningChangesCourse => false;
}

internal sealed class IdleActions : IAmex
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

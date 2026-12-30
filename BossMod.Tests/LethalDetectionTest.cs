using BossMod.Survival;

namespace BossMod.Tests;

// the whole way from what happens in the world to what the player should do about it
[TestClass]
[DoNotParallelize]
public sealed class LethalDetectionTest : IDisposable
{
    private const uint Beam = 60001;
    private const uint Enrage = 1474; // from the list of supported fights
    private const uint Doom = 210;

    private readonly WorldState _ws = new(10000000, "test");
    private readonly AttackMemory _memory = new();
    private readonly AIHints _hints = new();
    private readonly BossModuleManager _bmm;
    private readonly ZoneModuleManager _zmm;
    private readonly Pathfinding.ObstacleMapManager _obstacles;
    private readonly AIHintsBuilder _builder;
    private float _time;

    public LethalDetectionTest()
    {
        Service.BitmapDirectory ??= Directory.CreateTempSubdirectory("tireless-boss-tests");
        (_bmm, _zmm, _obstacles) = (new(_ws), new(_ws), new(_ws));
        _builder = new(_ws, _bmm, _zmm, _obstacles, null, _memory, id => id == Doom ? new(AfflictionKind.RunsOut, Cure.Unknown, true) : null);
        for (ulong id = 1; id <= 3; ++id)
        {
            _ws.Execute(new ActorState.OpCreate(id, 0, (int)id, 0, "", 0, ActorType.Player, id == 3 ? Class.WAR : Class.DRG, 100, new(id, 0, 0, 0), 0.5f, new(100000, 100000, 0, 10000, 10000), true, true, 0, 0));
            _ws.Execute(new PartyState.OpModify((int)id - 1, new PartyState.Member(id, id, false, AllianceLetter.None)));
            _ws.Execute(new ActorState.OpCombat(id, true));
        }
        _ws.Execute(new ActorState.OpCreate(9, 0x4000, 10, 0, "Boss", 0, ActorType.Enemy, Class.None, 100, default, 3, new(1000000, 1000000, 0, 0, 0), true, false, 0, 0));
        _ws.Execute(new ActorState.OpCombat(9, true));
        _ws.Execute(new ActorState.OpAggroPlayer(9, true));
    }

    public void Dispose()
    {
        _builder.Dispose();
        _obstacles.Dispose();
        _zmm.Dispose();
        _bmm.Dispose();
    }

    private void Pass(float seconds)
    {
        for (var left = seconds; left > 0.001f; left -= 0.1f)
        {
            _time += 0.1f;
            _ws.Execute(new WorldState.OpFrameStart(new(World.In(_time), 0, 0, 0.1f, 0.1f, 1), default, default, default));
            _builder.Update(_hints, PartyState.PlayerSlot, false);
        }
    }

    private void Cast(uint action, ulong target, float time, bool interruptible = false)
        => _ws.Execute(new ActorState.OpCastInfo(9, new() { Action = new(ActionType.Spell, action), TargetID = target, TotalTime = time, Interruptible = interruptible }));

    private void Hit(uint action, ulong target, int damage)
    {
        _ws.Execute(new ActorState.OpCastInfo(9, null));
        var ev = new ActorCastEvent(new(ActionType.Spell, action), target, 0, 1, default, 1, 0, default);
        var effects = new ActionEffects();
        if (damage > 0)
            effects[0] = (ulong)ActionEffectType.Damage | (ulong)damage << 48;
        ev.Targets.Add(new(target, effects));
        _ws.Execute(new ActorState.OpCastEvent(9, ev));
    }

    [TestMethod]
    public void An_attack_that_killed_somebody_without_damage_is_deadly_the_next_time()
    {
        Pass(1);
        Cast(Beam, 2, 3);
        Pass(1);
        Assert.AreEqual(0, _hints.LethalHits.Count, "nobody knows it yet");
        Hit(Beam, 2, 0);
        Pass(0.5f);
        _ws.Execute(new ActorState.OpDead(2, true));
        Pass(3);

        Cast(Beam, 1, 3, true);
        Pass(1);
        var hit = _hints.LethalHits.Single();
        Assert.IsTrue(hit is { Source: 9, Interruptible: true, Enrage: false }, $"{hit}");
        Assert.IsTrue(_hints.PotentialTargets.Single().ShouldBeInterrupted);
        Assert.IsNull(_memory.ExpectedShare(Beam, true), "tanks may survive it");

        // it was something else after all
        Hit(Beam, 1, 0);
        Pass(3);
        Hit(Beam, 3, 0);
        Assert.IsFalse(_memory.IsKiller(Beam));
    }

    [TestMethod]
    public void A_death_with_two_possible_reasons_or_a_debuff_teaches_nothing()
    {
        Pass(1);
        Hit(Beam, 2, 0);
        Hit(Beam + 1, 2, 0);
        _ws.Execute(new ActorState.OpDead(2, true));
        Pass(3);
        _ws.Execute(new ActorState.OpStatus(1, 0, new(Doom, 0, World.In(_time), 9)));
        Hit(Beam + 2, 1, 0);
        _ws.Execute(new ActorState.OpDead(1, true));
        Pass(3);
        Assert.AreEqual(0, _memory.Count);
    }

    [TestMethod]
    public void The_same_attack_is_deadly_or_not_depending_on_the_health()
    {
        Pass(1);
        Hit(Beam, 2, 40000);
        Pass(2);
        Cast(Beam, 1, 3);
        Pass(0.5f);
        Assert.AreEqual(0, _hints.LethalHits.Count);
        _ws.Execute(new ActorState.OpHPMP(1, new(30000, 100000, 0, 10000, 10000)));
        Pass(0.1f);
        Assert.AreEqual(1, _hints.LethalHits.Count);
        _ws.Execute(new ActorState.OpHPMP(1, new(30000, 100000, 20000, 10000, 10000)));
        Pass(0.1f);
        Assert.AreEqual(0, _hints.LethalHits.Count, "the shield is enough");
    }

    [TestMethod]
    public void Enrages_are_known_from_supported_fights()
    {
        Pass(1);
        Cast(Enrage, 9, 10);
        Pass(1);
        Assert.IsTrue(_hints.LethalHits.Single() is { Enrage: true, Everybody: true });
    }

    [TestMethod]
    public void Known_puddles_are_avoided_until_they_go_out()
    {
        _ws.Execute(new ActorState.OpCreate(20, 0x1E858E, 20, 0, "", 0, ActorType.EventObj, Class.None, 1, new(5, 0, 0, 0), 0.5f, default, false, false, 0, 0));
        Pass(0.2f);
        Assert.IsTrue(_hints.ForbiddenZones.Any(z => z.shape.Check(new(6, 0)) && !z.shape.Check(new(20, 0))));
        _ws.Execute(new ActorState.OpEventState(20, 7));
        Pass(0.2f);
        Assert.IsFalse(_hints.ForbiddenZones.Any(z => z.shape.Check(new(6, 0))));
    }
}

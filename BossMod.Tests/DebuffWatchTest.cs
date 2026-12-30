using BossMod.Survival;

namespace BossMod.Tests;

[TestClass]
public sealed class DebuffWatchTest : IDisposable
{
    private const uint Doom = 210;
    private const uint Curse = 211; // the text says that there is something to touch
    private const uint Freezing = 212;
    private const uint Bomb = 213;
    private const uint FullHeal = 214;
    private const uint Shriek = 215;
    private const uint Platform = 0x1E9000;

    private readonly WorldState _ws = new(10000000, "test");
    private readonly AIHints _hints = World.Hints();
    private readonly AttackMemory _memory = new();
    private readonly SurvivalConfig _config = new();
    private readonly DebuffWatch _watch;
    private readonly Actor _player;
    private float _time;

    public DebuffWatchTest()
    {
        _watch = new(_ws, _memory, _config, id => id switch
        {
            Doom => new(AfflictionKind.RunsOut, Cure.Unknown, true),
            Curse => new(AfflictionKind.RunsOut, Cure.Touch, true),
            FullHeal => new(AfflictionKind.RunsOut, Cure.Healed, true),
            Freezing => new(AfflictionKind.KeepMoving),
            Bomb => new(AfflictionKind.StandStillAtEnd),
            Shriek => new(AfflictionKind.Gaze),
            _ => null
        });
        Pass(0.1f);
        Create(1, 0, ActorType.Player, Class.DRG, 0, 0);
        Create(3, 0, ActorType.Player, Class.WHM, 5, 5);
        _ws.Execute(new PartyState.OpModify(0, new PartyState.Member(1, 1, false, AllianceLetter.None)));
        _ws.Execute(new PartyState.OpModify(1, new PartyState.Member(3, 3, false, AllianceLetter.None)));
        _player = _ws.Actors.Find(1)!;
    }

    public void Dispose() => _watch.Dispose();

    private void Create(ulong id, uint oid, ActorType type, Class job, float x, float z)
    {
        _ws.Execute(new ActorState.OpCreate(id, oid, (int)id, 0, "", 0, type, job, 100, new(x, 0, z, 0), 0.5f, new(100000, 100000, 0, 10000, 10000), type == ActorType.Player, type == ActorType.Player, 0, 0));
        if (type == ActorType.Player)
            _ws.Execute(new ActorState.OpCombat(id, true));
    }

    private void Give(ulong id, uint status, float lasts, ulong source = 2) => _ws.Execute(new ActorState.OpStatus(id, 0, new(status, 0, World.In(_time + lasts), source)));
    private void Take(ulong id) => _ws.Execute(new ActorState.OpStatus(id, 0, default));
    private void Move(ulong id, float x, float z) => _ws.Execute(new ActorState.OpMove(id, new(x, 0, z, 0)));

    private AIHints Pass(float seconds, bool hasModule = false, bool known = false)
    {
        for (var left = seconds; left > 0.001f; left -= 0.1f)
        {
            _time += 0.1f;
            _ws.Execute(new WorldState.OpFrameStart(new(World.In(_time), 0, 0, 0.1f, 0.1f, 1), default, default, default));
            _hints.Clear();
            _hints.PathfindMapBounds = new ArenaBoundsCircle(20);
            _hints.PathfindMapCenter = default;
            if (_player != null)
                _watch.Update(_hints, _player, hasModule, _ => known);
            _hints.Normalize();
        }
        return _hints;
    }

    // the healer steps on the platform and gets rid of it
    private void Teach(uint status, float dwell)
    {
        Give(3, status, 20);
        Pass(3);
        Move(3, 10, 0);
        Pass(dwell);
        Take(3);
        Pass(1);
    }

    private DangerReport Danger() => new DangerScanner().Scan(_hints, new(_player.Position, 6, _ws.CurrentTime, 0.05f, 0.3f));

    [TestMethod]
    public void Somebody_else_shows_where_it_comes_off_and_the_player_goes_there_in_time()
    {
        Create(10, Platform, ActorType.EventObj, Class.None, 10, 0);
        Teach(Doom, 2);
        Assert.AreEqual(Platform, _memory.CuresOf(Doom).Single().Object);
        Assert.AreEqual(2, _memory.CuresOf(Doom).Single().Dwell, 0.2f);

        Give(1, Doom, 15);
        Pass(1);
        Assert.AreEqual(new WPos(10, 0), _hints.Affliction.Spot);
        Assert.IsFalse(_hints.Affliction.Guess);
        Assert.AreEqual(DangerLevel.Watch, Danger().Level, "there is time to go on attacking");
        var danger = Danger();
        // 15 seconds, minus two to stand there, four to be sure and more than one to walk
        Assert.IsTrue(danger is { IsCure: true, Deadly: true, Slack: > 5 and < 8 }, $"{danger}");
        Assert.IsTrue((danger.Exit!.Value - new WPos(10, 0)).Length() < 1);

        Pass(8);
        Assert.AreEqual(DangerLevel.Leave, Danger().Level);
        Move(1, 10, 0);
        Pass(1);
        Assert.AreEqual(DangerLevel.Safe, Danger().Level, "stay on the platform");
        Take(1);
        Pass(0.1f);
        Assert.IsFalse(_hints.Affliction.IsSet);
        Assert.AreEqual(0, _hints.ForbiddenZones.Count);
    }

    [TestMethod]
    public void Of_several_platforms_it_takes_the_one_that_looks_right()
    {
        Create(10, Platform, ActorType.EventObj, Class.None, 10, 0);
        _ws.Execute(new ActorState.OpEventState(10, 0));
        Teach(Doom, 1);
        Create(11, Platform, ActorType.EventObj, Class.None, 2, 0);
        _ws.Execute(new ActorState.OpEventState(11, 7)); // gone out
        Give(1, Doom, 15);
        Pass(1);
        Assert.AreEqual(new WPos(10, 0), _hints.Affliction.Spot);
    }

    [TestMethod]
    public void A_debuff_that_was_healed_dispelled_or_ran_out_teaches_nothing()
    {
        Create(10, Platform, ActorType.EventObj, Class.None, 10, 0);
        Teach(FullHeal, 2);
        Give(3, Doom, 3);
        Pass(2.8f);
        Take(3);
        Pass(1);
        Give(3, Doom, 20);
        Pass(3);
        var esuna = new ActorCastEvent(ActionID.MakeSpell(ClassShared.AID.Esuna), 3, 0, 1, default, 1, 0, default);
        var effects = new ActionEffects();
        effects[0] = (uint)ActionEffectType.RecoveredFromStatusEffect | (ulong)Doom << 48;
        esuna.Targets.Add(new(3, effects));
        _ws.Execute(new ActorState.OpCastEvent(3, esuna));
        Take(3);
        Pass(1);
        Assert.AreEqual(0, _memory.CureCount);
    }

    [TestMethod]
    public void A_debuff_that_everybody_loses_at_once_teaches_nothing()
    {
        Create(10, Platform, ActorType.EventObj, Class.None, 10, 0);
        Move(3, 10, 0);
        Give(1, Doom, 20);
        Give(3, Doom, 20);
        Pass(3);
        Take(1);
        Take(3);
        Pass(1);
        Assert.AreEqual(0, _memory.CureCount);
    }

    [TestMethod]
    public void A_spot_without_anything_on_it_needs_to_be_seen_twice()
    {
        Teach(Curse, 2);
        Give(1, Curse, 6);
        Pass(1);
        Assert.IsNull(_hints.Affliction.Spot);
        Take(1);
        Pass(1);
        Move(3, 5, 5);
        _ws.Execute(new WorldState.OpZoneChange(100, 0));
        Teach(Curse, 2);
        Move(3, 5, 5);
        Teach(Curse, 2);
        Give(1, Curse, 6);
        Pass(1);
        Assert.AreEqual(new WPos(10, 0), _hints.Affliction.Spot);
    }

    [TestMethod]
    public void Without_experience_it_tries_what_lit_up_and_moves_on_if_that_does_nothing()
    {
        Create(10, Platform, ActorType.EventObj, Class.None, 8, 0);
        Create(11, Platform + 1, ActorType.EventObj, Class.None, -12, 0);
        Create(12, Platform + 2, ActorType.EventObj, Class.None, 1, 0); // always looked like that
        Pass(5);
        _ws.Execute(new ActorState.OpEventState(10, 1));
        _ws.Execute(new ActorState.OpEventState(11, 1));
        Give(1, Doom, 25);
        Pass(1);
        Assert.IsTrue(_hints.Affliction is { Guess: true, Spot: { } spot } && spot == new WPos(8, 0), $"{_hints.Affliction}");
        Move(1, 8, 0);
        Pass(4);
        Assert.AreEqual(new WPos(-12, 0), _hints.Affliction.Spot);

        _config.GuessCure = false;
        Take(1);
        Pass(0.1f);
        Give(1, Doom, 25);
        Pass(1);
        Assert.IsNull(_hints.Affliction.Spot);
    }

    [TestMethod]
    public void Debuffs_of_the_players_own_skills_are_no_reason_to_run()
    {
        Give(1, Doom, 10, 1);
        Pass(1);
        Assert.IsFalse(_hints.Affliction.IsSet);
    }

    [TestMethod]
    public void Standing_still_and_moving_become_orders()
    {
        Give(1, Freezing, 5);
        Pass(0.1f);
        Assert.AreEqual(AIHints.SpecialMode.MustMove, _hints.ImminentSpecialMode.mode);
        Give(1, Bomb, 5);
        Pass(0.1f);
        Assert.AreEqual(AIHints.SpecialMode.Pyretic, _hints.ImminentSpecialMode.mode);
        Assert.IsTrue(_hints.ImminentSpecialMode.activation > _ws.FutureTime(4));
    }

    [TestMethod]
    public void Nobody_looks_at_a_friend_who_petrifies()
    {
        Give(3, Shriek, 8);
        Pass(1);
        Assert.AreEqual(0, _hints.ForbiddenDirections.Count);
        Pass(4);
        Assert.AreEqual(45.Degrees().Rad, _hints.ForbiddenDirections.Single().center.Rad, 0.01f);
        Pass(0.1f, hasModule: true);
        Assert.AreEqual(0, _hints.ForbiddenDirections.Count, "the module takes care of it");
    }

    [TestMethod]
    public void Places_survive_saving_sharing_and_nonsense()
    {
        _memory.ObserveCure(Doom, new(Platform, 4, 100, 1.5f, -2, 1));
        _memory.ObserveCure(Doom, new(Platform, 4, 100, 9, 9, 3)); // the same kind of object
        _memory.ObserveCure(Curse, new(0, 0, 0, 0, 0, 0)); // nowhere
        _memory.ObserveCover(7, 0x1234);
        _memory.ObserveFalloff(8, 15.04f);
        var text = SharedKnowledge.Export(new(), _memory);
        var other = new AttackMemory();
        SharedKnowledge.Import(text, new(), other);
        var place = other.CuresOf(Doom).Single();
        Assert.IsTrue(place is { Object: Platform, State: 4, Zone: 100, Dwell: 1 }, $"{place}");
        Assert.AreEqual(0x1234u, other.CoverFrom(7));
        Assert.AreEqual(15f, other.FalloffOf(8));
        Assert.AreEqual(1, other.CureCount);
        other.Forget();
        Assert.AreEqual(0, other.Count);
    }
}

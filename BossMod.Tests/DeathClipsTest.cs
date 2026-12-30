using BossMod.Survival;
using System.Numerics;

namespace BossMod.Tests;

[TestClass]
public sealed class DeathClipsTest : IDisposable
{
    private readonly WorldState _ws = new(10000000, "test");
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("tireless-boss-");
    private readonly ConfigRoot _config = new ConfigRoot(new FileInfo("no-such-file")).Loaded();
    private readonly DeathClips _clips;
    private float _time;

    public DeathClipsTest()
    {
        _ws.Execute(new WorldState.OpZoneChange(1, 2));
        _clips = new(_ws, _config, _directory);
        Frame(0);
        _ws.Execute(new ActorState.OpCreate(1, 0, 0, 0, "Some Player", 0, ActorType.Player, Class.DRG, 100, new(5, 0, 0, 0), 0.5f, new(100000, 100000, 0, 10000, 10000), true, true, 0, 0));
        _ws.Execute(new PartyState.OpModify(0, new PartyState.Member(1, 1, false, AllianceLetter.None)));
    }

    public void Dispose()
    {
        _clips.Dispose();
        _directory.Delete(true);
    }

    private void Frame(float x)
    {
        _time += 0.05f;
        _ws.Execute(new WorldState.OpFrameStart(new(World.In(_time), (ulong)(_time * 10000000), 0, 0.05f, 0.05f, 1), default, default, default));
        if (_ws.Actors.Find(1) != null)
            _ws.Execute(new ActorState.OpMove(1, new Vector4(x, 0, 0, 0)));
        _clips.Update();
    }

    private static Replay Read(string path)
    {
        var progress = 0f;
        return ReplayParserLog.Parse(path, ref progress, default);
    }

    [TestMethod]
    public void Two_deaths_in_one_fight_can_both_be_watched()
    {
        Frame(0);
        Assert.IsFalse(_clips.IsRunning);
        _ws.Execute(new ActorState.OpCombat(1, true));
        List<string> paths = [];
        for (var death = 1; death <= 2; ++death)
        {
            for (var i = 0; i < 200; ++i)
                Frame(i * 0.1f);
            Assert.IsTrue(_clips.IsRunning);
            _ws.Execute(new ActorState.OpDead(1, true));
            _clips.Keep(path => { lock (paths) paths.Add(path); });
            for (var i = 0; i < 70; ++i)
                Frame(42);
            _ws.Execute(new ActorState.OpDead(1, false));
        }
        _clips.Dispose(); // waits for the files

        Assert.AreEqual(2, paths.Count);
        paths.Sort(StringComparer.Ordinal);
        var (first, second) = (Read(paths[0]), Read(paths[1]));
        Assert.AreEqual(1, first.Ops.OfType<ActorState.OpDead>().Count(d => d.Value));
        Assert.AreEqual(2, second.Ops.OfType<ActorState.OpDead>().Count(d => d.Value));
        Assert.AreEqual(1, second.Ops.OfType<ActorState.OpCreate>().Count());
        Assert.AreEqual(13, (first.Ops[^1].Timestamp - first.Ops[0].Timestamp).TotalSeconds, 0.3);
        Assert.AreEqual(42, second.Ops.OfType<ActorState.OpMove>().Last().PosRot.X, 0.01f);
        Assert.AreNotEqual("Some Player", first.Ops.OfType<ActorState.OpCreate>().Single().Name);
    }

    [TestMethod]
    public void In_the_open_world_only_fights_against_something_big_are_kept()
    {
        _ws.Execute(new WorldState.OpZoneChange(1, 0));
        _ws.Execute(new ActorState.OpCreate(2, 0, 2, 0, "Marmot", 0, ActorType.Enemy, Class.None, 100, default, 1, new(100000, 100000, 0, 0, 0), true, false, 0, 0));
        _ws.Execute(new ActorState.OpCombat(1, true));
        _ws.Execute(new ActorState.OpCombat(2, true));
        Frame(0);
        Assert.IsFalse(_clips.IsRunning);
        _ws.Execute(new ActorState.OpCreate(3, 0, 3, 0, "Hunt", 0, ActorType.Enemy, Class.None, 100, default, 3, new(5000000, 5000000, 0, 0, 0), true, false, 0, 0));
        _ws.Execute(new ActorState.OpCombat(3, true));
        Frame(0);
        Assert.IsTrue(_clips.IsRunning);
    }

    [TestMethod]
    public void Nothing_is_kept_outside_of_a_fight_or_if_it_is_switched_off()
    {
        _config.Get<SurvivalConfig>().RecordDeaths = false;
        _ws.Execute(new ActorState.OpCombat(1, true));
        Frame(0);
        Assert.IsFalse(_clips.IsRunning);
        _config.Get<SurvivalConfig>().RecordDeaths = true;
        Frame(0);
        Assert.IsTrue(_clips.IsRunning);
        _ws.Execute(new ActorState.OpCombat(1, false));
        Frame(0);
        Assert.IsFalse(_clips.IsRunning);
        _clips.Dispose();
        Assert.AreEqual(0, _directory.GetFiles().Length);
    }
}

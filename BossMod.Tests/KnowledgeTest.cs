using BossMod.Survival;

namespace BossMod.Tests;

[TestClass]
public sealed class KnowledgeTest
{
    private static ShapeLearner Learned(uint action = 1)
    {
        var learner = new ShapeLearner();
        learner.Observe(action, ShapeLearner.Kind.Donut, default, default, 20, [(new(0, 7.5f), false), (new(0, 6), false), (new(0, 9), true), (new(12, 0), true)]);
        return learner;
    }

    [TestMethod]
    public void An_attack_that_became_harmless_is_forgotten_as_deadly()
    {
        var memory = new AttackMemory();
        memory.ObserveDamage(1, false, 90, 100);
        for (var i = 0; i < 11; ++i)
            memory.ObserveDamage(1, false, 5 + i, 100); // could be a shield
        Assert.AreEqual(0.9f, memory.ExpectedShare(1, false));
        memory.ObserveDamage(1, false, 10, 100);
        Assert.AreEqual(0.15f, memory.ExpectedShare(1, false)!.Value, 0.001f);

        memory.ObserveDamage(1, false, 90, 100);
        for (var i = 0; i < 20; ++i)
            memory.ObserveDamage(1, false, i % 4 == 3 ? 89 : 10, 100); // some of them are as hard as ever
        Assert.IsTrue(memory.ExpectedShare(1, false) > 0.8f);
    }

    [TestMethod]
    public void Distance_that_makes_no_difference_is_forgotten()
    {
        Assert.IsTrue(RaidwideStudy.Disproves(20, default, [new(new(0, 5), true, 0.2f), new(new(0, 25), true, 0.18f)]));
        Assert.IsFalse(RaidwideStudy.Disproves(20, default, [new(new(0, 5), true, 0.9f), new(new(0, 25), true, 0.18f)]));
        Assert.IsFalse(RaidwideStudy.Disproves(20, default, [new(new(0, 5), true, 0.2f), new(new(0, 18), true, 0.18f)])); // nobody was far away
    }

    [TestMethod]
    public void The_end_of_a_way_counts_once()
    {
        List<System.Numerics.Vector3> way(params float[] at) => [.. at.Select(x => new System.Numerics.Vector3(x, 0, 0))];
        CollectionAssert.AreEqual(way(0, 5, 9), QuestBattle.QuestBattle.WithoutRepeatedEnd(way(0, 5, 9, 9)));
        CollectionAssert.AreEqual(way(0, 9), QuestBattle.QuestBattle.WithoutRepeatedEnd(way(0, 9)));
        CollectionAssert.AreEqual(way(3), QuestBattle.QuestBattle.WithoutRepeatedEnd(way(3)));
    }

    private static AttackMemory Remembered()
    {
        var memory = new AttackMemory();
        memory.ObserveDamage(5, false, 60000, 100000);
        memory.ObservePush(6, new(AttackMemory.PushKind.Away, 15));
        return memory;
    }

    [TestMethod]
    public void What_was_learned_can_be_given_to_a_friend()
    {
        var code = SharedKnowledge.Export(Learned(), Remembered());
        var (shapes, attacks) = (new ShapeLearner(), new AttackMemory());
        StringAssert.Contains(SharedKnowledge.Import($"  {code}\n", shapes, attacks), "Added 3");
        Assert.AreEqual(6f, shapes.InnerRadius(1)!.Value, 0.1f);
        Assert.AreEqual(0.6f, attacks.ExpectedShare(5, false)!.Value, 0.01f);
        Assert.IsNull(attacks.ExpectedShare(5, true)); // says nothing about tanks
        Assert.AreEqual(15f, attacks.PushOf(6)!.Value.Distance);
        StringAssert.Contains(SharedKnowledge.Import(code, shapes, attacks), "already");
    }

    [TestMethod]
    public void The_same_code_twice_does_not_make_a_second_witness()
    {
        var once = new ShapeLearner();
        once.Observe(1, ShapeLearner.Kind.Donut, default, default, 20, [(new(0, 6), false)]);
        var code = SharedKnowledge.Export(once, new());
        var shapes = new ShapeLearner();
        SharedKnowledge.Import(code, shapes, new());
        SharedKnowledge.Import(code, shapes, new());
        SharedKnowledge.Import(code, once, new());
        Assert.IsNull(shapes.InnerRadius(1));
        Assert.IsNull(once.InnerRadius(1));
    }

    [TestMethod]
    public void Nonsense_from_the_clipboard_changes_nothing()
    {
        var code = SharedKnowledge.Export(Learned(), Remembered());
        var (shapes, attacks) = (new ShapeLearner(), new AttackMemory());
        foreach (var text in new[] { null, "", "hello", "TirelessBoss1:", "TirelessBoss1:%%%", "TirelessBoss1:AAAA", code[..^20], code[..30] })
            Assert.IsFalse(SharedKnowledge.Import(text, shapes, attacks).StartsWith("Added", StringComparison.Ordinal), text);
        Assert.AreEqual(0, shapes.Count + attacks.Count);
    }

    [TestMethod]
    public void Impossible_numbers_from_others_are_left_out()
    {
        var (shapes, attacks) = (new ShapeLearner(), new AttackMemory());
        attacks.Merge(new() { Damage = new() { [1] = -1, [2] = 5000, [3] = float.NaN, [4] = 0.5f }, Pushes = new() { [1] = new(AttackMemory.PushKind.Away, 5000), [2] = new((AttackMemory.PushKind)99, 5) } });
        Assert.AreEqual(1, attacks.Count);
        attacks.Merge(new() { Damage = null!, TankDamage = null!, Pushes = null! });
        var bad = new ShapeLearner.Record { Kind = ShapeLearner.Kind.Cone };
        bad.Hit.AddRange([float.NaN, -5, 400]);
        shapes.Merge(new Dictionary<uint, ShapeLearner.Record> { [1] = bad, [2] = null!, [3] = new() { Kind = (ShapeLearner.Kind)9 } });
        Assert.AreEqual(0, shapes.Records.Values.Sum(r => r.Hit.Count + r.Missed.Count));
    }

    [TestMethod]
    public void The_hardest_hit_counts_and_is_kept()
    {
        var file = new FileInfo(Path.Combine(Path.GetTempPath(), $"tireless-boss-{Guid.NewGuid():N}.json"));
        try
        {
            var memory = new AttackMemory(file);
            memory.ObserveDamage(1, false, 30000, 100000);
            memory.ObserveDamage(1, false, 50000, 100000);
            memory.ObserveDamage(1, false, 10000, 100000); // with a shield
            memory.ObservePush(2, new(AttackMemory.PushKind.Towards, 20, 3));
            memory.Save();
            file.Refresh();
            var again = new AttackMemory(file);
            Assert.AreEqual(0.5f, again.ExpectedShare(1, false)!.Value, 0.01f);
            Assert.AreEqual(new AttackMemory.Push(AttackMemory.PushKind.Towards, 20, 3), again.PushOf(2));
        }
        finally
        {
            file.Delete();
        }
    }

    [TestMethod]
    public void An_attack_that_hits_less_hard_for_a_long_time_counts_less()
    {
        var memory = new AttackMemory();
        memory.ObserveDamage(1, false, 80000, 100000);
        for (var i = 0; i < 100; ++i)
            memory.ObserveDamage(1, false, 45000, 100000);
        Assert.AreEqual(0.45f, memory.ExpectedShare(1, false)!.Value, 0.02f);
        for (var i = 0; i < 10; ++i)
            memory.ObserveDamage(1, false, 5000, 100000); // with a shield
        Assert.AreEqual(0.45f, memory.ExpectedShare(1, false)!.Value, 0.02f);
    }

    [TestMethod]
    public void A_hit_on_somebody_with_a_debuff_only_counts_if_nothing_else_is_known()
    {
        var memory = new AttackMemory();
        memory.ObserveWeakened(1, false, 60000, 100000);
        Assert.AreEqual(0.6f, memory.ExpectedShare(1, false)!.Value, 0.01f);
        memory.ObserveWeakened(1, false, 90000, 100000);
        Assert.AreEqual(0.6f, memory.ExpectedShare(1, false)!.Value, 0.01f);
    }

    [TestMethod]
    public void A_push_ends_where_the_game_would_put_us()
    {
        static WPos land(AttackMemory.Push push, WPos from)
        {
            var to = AttackMemory.Landing(push, new(from), default, 90.Degrees());
            return new(to.X[0], to.Z[0]);
        }
        void check(WPos expected, WPos actual) => Assert.IsTrue(WPos.AlmostEqual(expected, actual, 0.01f), $"{expected} {actual}");
        check(new(0, 15), land(new(AttackMemory.PushKind.Away, 10), new(0, 5)));
        check(new(10, 5), land(new(AttackMemory.PushKind.Forward, 10), new(0, 5)));
        check(new(0, 3), land(new(AttackMemory.PushKind.Towards, 50, 3), new(0, 20)));
        check(new(0, 2), land(new(AttackMemory.PushKind.Towards, 50, 3), new(0, 2))); // close enough already
    }

    [TestMethod]
    public void Where_a_push_ends_badly_is_no_place_to_stand()
    {
        // pushed ten yalms away from the middle, and it burns twelve yalms to the east
        var bad = AttackMemory.BadStarts(new(AttackMemory.PushKind.Away, 10), new AOEShapeCircle(8), default, default, [Sdf.Continuous(ShapeDistance.Circle(new(12, 0), 3))]);
        Assert.IsTrue(bad.Check(new(2, 0)));
        Assert.IsFalse(bad.Check(new(-2, 0)));
        Assert.IsFalse(bad.Check(new(12, 0)), "too far away to be pushed");
        // so the way out leads to the other side of the enemy
        var hints = World.Hints();
        hints.AddForbiddenZone(bad, World.In(4));
        var danger = new DangerScanner().Scan(hints, new(new(2, 0), 6, World.Now, 0.05f, 0.3f));
        Assert.AreEqual(DangerLevel.Watch, danger.Level);
        Assert.IsFalse(bad.Check(danger.Exit!.Value));
    }

    [TestMethod]
    [DataRow(0.5f, false, 1.25f)]
    [DataRow(0.1f, true, 1.1f)]
    public void The_timing_is_measured_in_a_running_fight(float landsLate, bool hits, float early)
    {
        var ws = new WorldState(10000000, "test");
        var hints = World.Hints();
        using var tuning = new Tuning(ws, hints, new ConfigRoot(new FileInfo("no-such-file")).Loaded());
        var attack = new ActionID(ActionType.Spell, 5);
        ws.Execute(new WorldState.OpFrameStart(new(World.Now, 0, 0, 0.05f, 0.05f, 1), default, default, default));
        ws.Execute(new ActorState.OpCreate(1, 0, 0, 0, "Player", 0, ActorType.Player, Class.DRG, 100, default, 0.5f, new(100000, 100000, 0, 10000, 10000), true, true, 0, 0));
        ws.Execute(new ActorState.OpCreate(2, 0, 2, 0, "Boss", 0, ActorType.Enemy, Class.None, 100, default, 3, new(1000000, 1000000, 0, 0, 0), true, false, 0, 0));
        ws.Execute(new PartyState.OpModify(0, new PartyState.Member(1, 1, false, AllianceLetter.None)));
        ws.Execute(new ActorState.OpCastInfo(2, new() { Action = attack, TotalTime = 3 }));
        for (var t = 0.05f; t <= 3 + landsLate; t += 0.05f)
        {
            ws.Execute(new WorldState.OpFrameStart(new(World.In(t), 0, 0, 0.05f, 0.05f, 1), default, default, default));
            ws.Execute(new ActorState.OpMove(1, new(t > 3 - early ? 10 : 0, 0, 0, 0)));
            hints.Clear();
            hints.AddForbiddenZone(ShapeDistance.Circle(default, 8), World.In(3), 2);
            tuning.Update();
        }
        var ev = new ActorCastEvent(attack, 0, 0, 0, default, 0, 1, default);
        if (hits)
            ev.Targets.Add(new(1, default));
        ws.Execute(new ActorState.OpCastEvent(2, ev));

        var outcome = tuning.Outcomes.Single();
        Assert.AreEqual(hits, outcome.Hit);
        Assert.AreEqual(early, outcome.Early, 0.06f);
        Assert.IsTrue(outcome.Cushion > 0.5f);
    }

    [TestMethod]
    public void The_margin_is_suggested_from_real_hits()
    {
        static Tuning.Outcome escaped(float early) => new(early, 0.85f, false);
        static Tuning.Outcome hit(float early) => new(early, 0.85f, true);
        var escapes = Enumerable.Repeat(escaped(1.6f), 9).ToList();
        Assert.IsNull(Tuning.Suggest([], 0.3f));
        Assert.IsNull(Tuning.Suggest([hit(1.25f), hit(1.3f)], 0.3f)); // too few
        Assert.IsNull(Tuning.Suggest([.. escapes, hit(1.3f)], 0.3f)); // once can be bad luck
        Assert.AreEqual(0.55f, Tuning.Suggest([.. escapes, hit(1.25f), hit(1.3f)], 0.3f)!.Value, 0.01f);
        Assert.IsNull(Tuning.Suggest([.. escapes, hit(2), hit(2)], 0.3f)); // the area is larger than we think, waiting less doesn't help
        // always got away although it was close
        Assert.AreEqual(0.2f, Tuning.Suggest([.. Enumerable.Repeat(escaped(1.1f), 12)], 0.3f)!.Value, 0.01f);
        Assert.IsNull(Tuning.Suggest([.. Enumerable.Repeat(escaped(1.1f), 12), hit(1.05f)], 0.3f)); // not into what has hit before
        Assert.IsNull(Tuning.Suggest([.. Enumerable.Repeat(escaped(1.9f), 30)], 0.3f)); // never close, so nobody knows
        Assert.IsNull(Tuning.Suggest([.. Enumerable.Repeat(escaped(0.8f), 30)], 0));
    }
}

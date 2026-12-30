using BossMod.Survival;

namespace BossMod.Tests;

[TestClass]
public sealed class DetectionTest
{
    private static WPos At(float degrees, float distance) => default(WPos) + distance * degrees.Degrees().ToDirection();

    [TestMethod]
    public void Known_shapes_and_markers_are_there()
    {
        Assert.AreEqual(120, Knowledge.ConeAngle(40563)!.Value.Deg, 0.01f);
        Assert.AreEqual(8f, Knowledge.DonutInner(33057));
        Assert.IsNull(Knowledge.ConeAngle(1));
        Assert.AreEqual(Knowledge.MarkerKind.Stack, Knowledge.HeadMarker(62)!.Value.Kind);
        Assert.AreEqual(Knowledge.MarkerKind.Spread, Knowledge.HeadMarker(139)!.Value.Kind);
        Assert.AreEqual(Knowledge.MarkerKind.Tankbuster, Knowledge.HeadMarker(218)!.Value.Kind);
        Assert.IsNull(Knowledge.HeadMarker(999999));
    }

    [TestMethod]
    public void The_width_of_a_cone_is_learned_from_hits_and_misses()
    {
        var learner = new ShapeLearner();
        void observe(float degrees, bool hit) => learner.Observe(1, ShapeLearner.Kind.Cone, default, default, 20, [(At(degrees, 10), hit)]);
        Assert.IsNull(learner.HalfAngle(1, 90.Degrees()));
        observe(40, true);
        observe(-35, true);
        Assert.IsNull(learner.HalfAngle(1, 90.Degrees())); // could still be anything
        observe(70, false);
        Assert.IsNull(learner.HalfAngle(1, 90.Degrees())); // once is no proof
        observe(-65, false);
        Assert.AreEqual(60, learner.HalfAngle(1, 90.Degrees())!.Value.Deg, 0.1f); // the widest usual cone that fits
        observe(50, false);
        observe(52, false);
        Assert.AreEqual(45, learner.HalfAngle(1, 90.Degrees())!.Value.Deg, 0.1f);
    }

    [TestMethod]
    public void A_cone_can_turn_out_wider_than_assumed()
    {
        var learner = new ShapeLearner();
        learner.Observe(1, ShapeLearner.Kind.Cone, default, default, 20, [(At(130, 10), true), (At(-125, 10), true)]);
        Assert.IsTrue(learner.HalfAngle(1, 90.Degrees())!.Value.Deg >= 125);
    }

    [TestMethod]
    public void The_middle_of_a_ring_is_learned_and_kept()
    {
        var file = new FileInfo(Path.Combine(Path.GetTempPath(), $"tireless-boss-{Guid.NewGuid():N}.json"));
        try
        {
            var learner = new ShapeLearner(file);
            learner.Observe(2, ShapeLearner.Kind.Donut, default, default, 20, [(At(0, 7.5f), false), (At(0, 6), false), (At(0, 9), true), (At(90, 12), true)]);
            Assert.AreEqual(6f, learner.InnerRadius(2)!.Value, 0.1f);
            learner.Save();
            file.Refresh();
            Assert.AreEqual(6f, new ShapeLearner(file).InnerRadius(2)!.Value, 0.1f);
        }
        finally
        {
            file.Delete();
        }
    }

    [TestMethod]
    public void A_broken_file_is_no_problem()
    {
        var file = new FileInfo(Path.Combine(Path.GetTempPath(), $"tireless-boss-{Guid.NewGuid():N}.json"));
        try
        {
            File.WriteAllText(file.FullName, "{ not json");
            Assert.AreEqual(0, new ShapeLearner(file).Count);
        }
        finally
        {
            file.Delete();
        }
    }

    [TestMethod]
    public void Advancing_circles_are_predicted()
    {
        var predictor = new StepPredictor();
        var shape = new AOEShapeCircle(6);
        predictor.Observe(1, 10, shape, new(0, 0), 90.Degrees(), World.Now);
        Assert.IsFalse(predictor.Predict(World.Now).Any());
        // the direction was announced, one step is enough
        predictor.Observe(1, 11, new AOEShapeCircle(6), new(5, 0), 90.Degrees(), World.In(1.5f));
        var next = predictor.Predict(World.In(1.6f)).ToList();
        Assert.AreEqual(3, next.Count);
        Assert.AreEqual(new WPos(10, 0), next[0].Origin);
        Assert.AreEqual(World.In(3), next[0].Activation);
        // and it stops when no more come
        Assert.IsFalse(predictor.Predict(World.In(5)).Any());
    }

    [TestMethod]
    public void Attacks_all_over_the_place_are_not_predicted()
    {
        var predictor = new StepPredictor();
        var shape = new AOEShapeCircle(6);
        WPos[] spots = [new(0, 0), new(7, 3), new(-5, 2), new(1, -9), new(8, 8)];
        for (var i = 0; i < spots.Length; ++i)
        {
            predictor.Observe(1, 10, shape, spots[i], default, World.In(i));
            Assert.IsFalse(predictor.Predict(World.In(i)).Any());
        }
        // the same steps without an announced direction need to be seen twice
        predictor.Clear();
        predictor.Observe(1, 10, shape, new(0, 0), default, World.In(0));
        predictor.Observe(1, 10, shape, new(5, 0), default, World.In(1));
        Assert.IsFalse(predictor.Predict(World.In(1)).Any());
        predictor.Observe(1, 10, shape, new(10, 0), default, World.In(2));
        Assert.IsTrue(predictor.Predict(World.In(2)).Any());
    }
}

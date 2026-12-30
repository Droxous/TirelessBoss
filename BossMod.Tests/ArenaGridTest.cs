using BossMod.Survival;

namespace BossMod.Tests;

[TestClass]
public sealed class ArenaGridTest
{
    // a ring with a gap in the west, next to a separate triangle
    private static RelSimplifiedComplexPolygon Outline()
    {
        var clipper = new PolygonClipper();
        var ring = clipper.Difference(new(CurveApprox.Donut(7, 20, 0.02f)), new(CurveApprox.Rect(new WDir(-13.1f, 0.3f), new WDir(0, 1), 10, 2.2f)));
        return clipper.Union(new(ring), new([new(24.2f, -5), new(33.3f, 0.1f), new(25.7f, 8.4f)]));
    }

    [TestMethod]
    public void The_grid_agrees_with_the_outline()
    {
        var outline = Outline();
        var grid = new ArenaGrid(outline);
        var inside = 0;
        for (var iz = -90; iz <= 90; ++iz)
        {
            for (var ix = -90; ix <= 90; ++ix)
            {
                var p = new WDir(ix * DangerScanner.Step, iz * DangerScanner.Step);
                // right on the edge either answer is fine
                var expected = outline.Contains(p);
                if (outline.Contains(p + new WDir(0.01f, 0.01f)) != expected || outline.Contains(p - new WDir(0.01f, 0.01f)) != expected || outline.Contains(p + new WDir(0.01f, -0.01f)) != expected || outline.Contains(p - new WDir(0.01f, -0.01f)) != expected)
                    continue;
                Assert.AreEqual(expected, grid.Contains(ix, iz), $"{p}");
                Assert.AreEqual(expected, grid.Contains(p), $"{p}");
                var row = grid.Inside(ix, iz);
                for (var i = 0; i < System.Numerics.Vector<int>.Count; ++i)
                    Assert.AreEqual(grid.Contains(ix + i, iz), row[i] != 0, $"{p} {i}");
                inside += expected ? 1 : 0;
            }
        }
        Assert.IsTrue(inside > 3000, $"{inside}");
    }

    [TestMethod]
    public void The_way_out_goes_around_a_hole_in_the_floor()
    {
        var hints = World.Hints();
        hints.PathfindMapBounds = new ArenaBoundsCustom(34, Outline());
        hints.AddForbiddenZone(ShapeDistance.Circle(new(-7.5f, -7.5f), 8), World.In(4));
        var danger = new DangerScanner().Scan(hints, new(new(-7, -6), 6, World.Now, 0.05f, 0.3f));
        Assert.IsNotNull(danger.Exit);
        Assert.IsTrue(DangerScanner.IsSpotSafe(hints, danger.Exit.Value, World.In(30)));
        Assert.IsTrue(DangerScanner.IsWalkSafe(hints, new(-7, -6), danger.Exit.Value, 6, World.Now, 0.05f));
    }
}

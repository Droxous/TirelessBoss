using BossMod.Pathfinding;
using System.IO;
using System.Numerics;

namespace BossMod.Tests;

[TestClass]
public sealed class WalkableMapTest
{
    private const int Size = 200;

    private readonly float[] heights = new float[Size * Size];

    public WalkableMapTest() => Array.Fill(heights, float.NaN);

    // from and to in cells, both included
    private void Floor(int left, int top, int right, int bottom, float height)
    {
        for (var z = top; z <= bottom; ++z)
            for (var x = left; x <= right; ++x)
                heights[z * Size + x] = height;
    }

    private (ObstacleMapDatabase.Entry Entry, Bitmap Data)? Build(Vector3 from, float margin = 0) => WalkableMap.Build(new(100, 200), Size, heights, from, margin, "test");

    private static bool IsBlocked((ObstacleMapDatabase.Entry Entry, Bitmap Data) map, float x, float z)
    {
        // the same way in which the maps are read in a fight
        var cell = ((new WPos(x, z) - map.Entry.Origin) / map.Data.PixelSize).Floor();
        return map.Data[(int)cell.X, (int)cell.Z];
    }

    [TestMethod]
    public void Only_ground_that_can_be_walked_to_is_free()
    {
        Floor(20, 20, 99, 99, 5);
        Floor(50, 20, 51, 89, float.NaN); // a wall with a way around it
        Floor(120, 20, 140, 99, 5); // another platform
        var map = Build(new(115, 5.5f, 215))!.Value;

        Assert.IsFalse(IsBlocked(map, 115, 215));
        Assert.IsTrue(IsBlocked(map, 125.5f, 215));
        Assert.IsFalse(IsBlocked(map, 130, 215));
        Assert.AreEqual(80, map.Data.Width);
        Assert.AreEqual(80, map.Data.Height);
        Assert.AreEqual(new WPos(110, 210), map.Entry.Origin);
        Assert.IsFalse(map.Entry.Contains(new(165, 5, 215)));
        Assert.IsTrue(map.Entry.Contains(new(149, 5, 249)));
    }

    [TestMethod]
    public void Whoever_stands_deep_in_a_wall_needs_another_map()
    {
        Floor(20, 20, 99, 99, 5);
        Floor(50, 20, 70, 89, float.NaN);
        var (entry, data) = Build(new(115, 5.5f, 215))!.Value;

        Assert.IsFalse(ObstacleMapManager.IsDeepInWall(entry, data, new(115, 5, 215)));
        Assert.IsTrue(ObstacleMapManager.IsDeepInWall(entry, data, new(130, 5, 215)));
        Assert.IsFalse(ObstacleMapManager.IsDeepInWall(entry, data, new(125.2f, 5, 215))); // at the edge that is only inaccurate
        Assert.IsFalse(ObstacleMapManager.IsDeepInWall(entry, data, new(500, 5, 215)));
    }

    [TestMethod]
    public void Beyond_the_map_is_a_wall_unless_it_was_cut_off()
    {
        Floor(0, 20, 99, 99, 5);
        var (entry, data) = Build(new(115, 5, 215), 30)!.Value;
        var edges = WalkableMap.EdgesOf(entry, data);

        Assert.AreEqual(new AIHints.Edges(false, true, true, true), edges);
        Assert.IsFalse(edges.IsBeyond(-1, 10, data));
        Assert.IsTrue(edges.IsBeyond(100, 10, data));
        Assert.IsTrue(edges.IsBeyond(10, -1, data));
        Assert.IsFalse(edges.IsBeyond(10, 10, data));
        Assert.IsFalse(default(AIHints.Edges).IsBeyond(-1, -1, data));
    }

    [TestMethod]
    public void A_ledge_is_an_obstacle_and_a_slope_is_not()
    {
        for (var x = 20; x < 60; ++x)
            Floor(x, 20, x, 60, (x - 20) * 0.5f);
        Floor(60, 20, 80, 60, 25);
        var map = Build(new(110.2f, 0, 215))!.Value;

        Assert.IsFalse(IsBlocked(map, 129.7f, 215));
        Assert.AreEqual(40, map.Data.Width);
        Assert.AreEqual(19.5f + 6, map.Entry.MaxBounds.Y);
    }

    [TestMethod]
    public void Without_ground_at_the_start_there_is_no_map()
    {
        Floor(20, 20, 99, 99, 5);
        Assert.IsNull(Build(new(105, 5, 205)));
        Assert.IsNull(Build(new(115, 9, 215)));
        Assert.IsNull(Build(new(0, 5, 0)));
    }

    [TestMethod]
    public void Ground_that_goes_on_behind_the_grid_needs_another_map_in_time()
    {
        Floor(0, 20, 150, 150, 0);
        var map = Build(new(140, 0, 230), 30)!.Value;

        Assert.IsFalse(map.Entry.Contains(new(125, 0, 230)));
        Assert.IsTrue(map.Entry.Contains(new(131, 0, 230)));
        Assert.IsTrue(map.Entry.Contains(new(175, 0, 230)));
        // the map itself still shows what is there
        Assert.IsFalse(IsBlocked(map, 125, 230));
    }

    [TestMethod]
    public void A_saved_map_is_the_same_when_it_is_read()
    {
        Floor(20, 20, 99, 99, 5);
        Floor(50, 20, 51, 89, float.NaN);
        var map = Build(new(115, 5, 215))!.Value;
        var path = Path.GetTempFileName();
        try
        {
            map.Data.Save(path);
            using var stream = File.OpenRead(path);
            var read = new Bitmap(stream);
            Assert.AreEqual(map.Data.Width, read.Width);
            Assert.AreEqual(map.Data.PixelSize, read.PixelSize);
            CollectionAssert.AreEqual(map.Data.Pixels, read.Pixels);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

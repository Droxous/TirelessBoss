namespace BossMod.Pathfinding;

/// <summary>Makes an obstacle map out of the grid of floor heights that Tireless Navigation knows.</summary>
public static class WalkableMap
{
    /// <summary>The grid may be 1024 cells across.</summary>
    public const float MaxRadius = 256;
    public const float CellSize = 0.5f;

    /// <summary>What lies behind the edge of the grid isn't known, so another map is made before the character gets there.</summary>
    public const float Margin = 30;

    /// <summary>The most that the ground rises or falls from one cell to the next. Anything steeper is a ledge.</summary>
    private const float MaxStep = 1;

    /// <summary>How far the character's own height may be from that of the ground.</summary>
    private const float MaxOffset = 2;

    /// <summary>On which sides the map ends because the ground does. Where it was cut off, its bounds end earlier.</summary>
    public static AIHints.Edges EdgesOf(ObstacleMapDatabase.Entry entry, Bitmap data)
    {
        const float same = CellSize / 2;
        var (width, height) = (data.Width * data.PixelSize, data.Height * data.PixelSize);
        return new(entry.MinBounds.X < entry.Origin.X + same, entry.MaxBounds.X > entry.Origin.X + width - same, entry.MinBounds.Z < entry.Origin.Z + same, entry.MaxBounds.Z > entry.Origin.Z + height - same);
    }

    /// <summary>Everything counts as an obstacle that can't be walked to from the given place. Null when there is no ground at it.</summary>
    /// <param name="heights">Row by row, NaN where nobody can stand.</param>
    /// <param name="margin">Taken off on each side where the ground goes on behind the grid.</param>
    public static (ObstacleMapDatabase.Entry Entry, Bitmap Data)? Build(Vector2 origin, int size, float[] heights, Vector3 from, float margin, string filename)
    {
        var startX = (int)MathF.Floor((from.X - origin.X) / CellSize);
        var startZ = (int)MathF.Floor((from.Z - origin.Y) / CellSize);
        if (startX < 0 || startZ < 0 || startX >= size || startZ >= size || !(MathF.Abs(heights[startZ * size + startX] - from.Y) <= MaxOffset))
            return null;

        var reached = new bool[heights.Length];
        var open = new Stack<int>();
        var (left, right, top, bottom) = (startX, startX, startZ, startZ);
        var (lowest, highest) = (float.MaxValue, float.MinValue);
        reached[startZ * size + startX] = true;
        open.Push(startZ * size + startX);
        while (open.TryPop(out var cell))
        {
            var (x, z, height) = (cell % size, cell / size, heights[cell]);
            (left, right, top, bottom) = (Math.Min(left, x), Math.Max(right, x), Math.Min(top, z), Math.Max(bottom, z));
            (lowest, highest) = (Math.Min(lowest, height), Math.Max(highest, height));
            if (x > 0)
                Visit(cell - 1, height);
            if (x < size - 1)
                Visit(cell + 1, height);
            if (z > 0)
                Visit(cell - size, height);
            if (z < size - 1)
                Visit(cell + size, height);
        }

        var data = new Bitmap(right - left + 1, bottom - top + 1, new(0xff00ff00), new(0xff0000ff), (int)(1024 / CellSize));
        for (var z = 0; z < data.Height; ++z)
            for (var x = 0; x < data.Width; ++x)
                data[x, z] = !reached[(z + top) * size + x + left];

        var corner = origin + CellSize * new Vector2(left, top);
        // room for jumps, and for ground that is a bit lower than the navigation has it
        var min = new Vector3(corner.X + (left == 0 ? margin : 0), lowest - 4, corner.Y + (top == 0 ? margin : 0));
        var max = new Vector3(
            corner.X + data.Width * CellSize - (right == size - 1 ? margin : 0), highest + 6,
            corner.Y + data.Height * CellSize - (bottom == size - 1 ? margin : 0));
        return (new(min, max, new(corner), Math.Min(60, data.Width / 2), Math.Min(60, data.Height / 2), filename), data);

        void Visit(int cell, float height)
        {
            // no height is within reach of NaN
            if (reached[cell] || !(MathF.Abs(heights[cell] - height) <= MaxStep))
                return;
            reached[cell] = true;
            open.Push(cell);
        }
    }
}

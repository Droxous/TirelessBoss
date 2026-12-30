using System.Runtime.CompilerServices;

namespace BossMod.Survival;

// which spots are inside of an arena whose outline is a polygon
// such an outline can have a thousand edges, and going through all of them for every spot that is tried would freeze the game for a moment
public sealed class ArenaGrid
{
    private static readonly ConditionalWeakTable<ArenaBoundsCustom, ArenaGrid> _known = [];

    private readonly int _half; // spots from the centre to the border
    private readonly int _stride;
    private readonly int[] _inside; // all bits set if inside; the rows are longer than needed, so that a whole vector can always be read

    public static ArenaGrid Of(ArenaBoundsCustom bounds) => _known.GetValue(bounds, b => new(b.Poly));

    public ArenaGrid(RelSimplifiedComplexPolygon outline)
    {
        var extent = 0f;
        foreach (var part in outline.Parts)
            foreach (var v in part.Vertices)
                extent = Math.Max(extent, Math.Max(Math.Abs(v.X), Math.Abs(v.Z)));
        _half = (int)MathF.Ceiling(extent / DangerScanner.Step) + 1;
        _stride = 2 * _half + 1 + VFloat.Count;
        _inside = new int[(2 * _half + 1) * _stride];

        // every row crosses the outline an even number of times, and is inside after every odd one; the parts don't overlap, so they can be done together
        List<float> crossings = [];
        for (var iz = -_half; iz <= _half; ++iz)
        {
            var z = iz * DangerScanner.Step;
            crossings.Clear();
            foreach (var part in outline.Parts)
            {
                AddCrossings(crossings, part.Exterior, z);
                foreach (var hole in part.Holes)
                    AddCrossings(crossings, part.Interior(hole), z);
            }
            crossings.Sort();

            var row = _inside.AsSpan((iz + _half) * _stride, 2 * _half + 1);
            for (var i = 0; i + 1 < crossings.Count; i += 2)
            {
                var from = (int)MathF.Ceiling(crossings[i] / DangerScanner.Step) + _half;
                var to = (int)MathF.Floor(crossings[i + 1] / DangerScanner.Step) + _half;
                if (to >= from)
                    row[from..(to + 1)].Fill(-1);
            }
        }
    }

    // spots are counted from the centre of the arena
    public VBool Inside(int ix, int iz)
    {
        if (iz < -_half || iz > _half || ix <= -_half - VFloat.Count || ix > _half)
            return VBool.Zero;
        if (ix >= -_half)
            return new(_inside, (iz + _half) * _stride + ix + _half);

        Span<int> some = stackalloc int[VFloat.Count];
        for (var i = 0; i < some.Length; ++i)
            some[i] = Contains(ix + i, iz) ? -1 : 0;
        return new(some);
    }

    public bool Contains(int ix, int iz) => ix >= -_half && ix <= _half && iz >= -_half && iz <= _half && _inside[(iz + _half) * _stride + ix + _half] != 0;

    // good enough for the way, but not for the spot to stand on: the answer is that of the closest spot of the grid
    public bool Contains(WDir offset) => Contains((int)MathF.Round(offset.X / DangerScanner.Step), (int)MathF.Round(offset.Z / DangerScanner.Step));

    private static void AddCrossings(List<float> crossings, ReadOnlySpan<WDir> points, float z)
    {
        if (points.Length == 0)
            return;
        var a = points[^1];
        foreach (var b in points)
        {
            if (a.Z <= z != b.Z <= z)
                crossings.Add(a.X + (z - a.Z) / (b.Z - a.Z) * (b.X - a.X));
            a = b;
        }
    }
}

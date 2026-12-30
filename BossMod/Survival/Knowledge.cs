using System.Globalization;

namespace BossMod.Survival;

// what the boss modules of all supported fights say about shapes, markers, puddles and enrages; see tools/collect-knowledge.py
public static class Knowledge
{
    public enum MarkerKind { Spread, Stack, Tankbuster }

    public readonly record struct Marker(MarkerKind Kind, float Radius, float Delay);

    private static readonly Dictionary<uint, float> _cones = [];
    private static readonly Dictionary<uint, float> _donuts = [];
    private static readonly Dictionary<uint, Marker> _markers = [];
    private static readonly Dictionary<uint, float> _puddles = [];
    private static readonly HashSet<uint> _enrages = [];

    static Knowledge()
    {
        foreach (var fields in Read("BossMod.Data.AttackShapes.tsv"))
            (fields[1] == "cone" ? _cones : _donuts)[uint.Parse(fields[0], CultureInfo.InvariantCulture)] = Number(fields[2]);
        foreach (var fields in Read("BossMod.Data.HeadMarkers.tsv"))
            _markers[uint.Parse(fields[0], CultureInfo.InvariantCulture)] = new(Enum.Parse<MarkerKind>(fields[1], true), Number(fields[2]), Number(fields[3]));
        foreach (var fields in Read("BossMod.Data.Puddles.tsv"))
            _puddles[uint.Parse(fields[0].AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture)] = Number(fields[1]);
        foreach (var fields in Read("BossMod.Data.Enrages.tsv"))
            _enrages.Add(uint.Parse(fields[0], CultureInfo.InvariantCulture));
    }

    public static Angle? ConeAngle(uint action) => _cones.TryGetValue(action, out var angle) ? angle.Degrees() : null;
    public static float? DonutInner(uint action) => _donuts.TryGetValue(action, out var radius) ? radius : null;
    public static Marker? HeadMarker(uint icon) => _markers.TryGetValue(icon, out var marker) ? marker : null;

    public static float? Puddle(uint oid) => _puddles.TryGetValue(oid, out var radius) ? radius : null; // things on the ground that hurt whoever stands in them
    public static bool IsEnrage(uint action) => _enrages.Contains(action);

    private static float Number(string text) => float.Parse(text, CultureInfo.InvariantCulture);

    private static IEnumerable<string[]> Read(string resource)
    {
        using var s = Utils.LoadResource(resource);
        while (s.ReadLine() is { } line)
            if (line.Length > 0 && line[0] != '#')
                yield return line.Split('\t');
    }
}

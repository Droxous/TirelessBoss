using System.Globalization;

namespace BossMod.Survival;

// what the boss modules of all supported fights say about shapes and markers; see tools/collect-knowledge.py
public static class Knowledge
{
    public enum MarkerKind { Spread, Stack, Tankbuster }

    public readonly record struct Marker(MarkerKind Kind, float Radius, float Delay);

    private static readonly Dictionary<uint, float> _cones = [];
    private static readonly Dictionary<uint, float> _donuts = [];
    private static readonly Dictionary<uint, Marker> _markers = [];

    static Knowledge()
    {
        foreach (var fields in Read("BossMod.Data.AttackShapes.tsv"))
            (fields[1] == "cone" ? _cones : _donuts)[uint.Parse(fields[0], CultureInfo.InvariantCulture)] = Number(fields[2]);
        foreach (var fields in Read("BossMod.Data.HeadMarkers.tsv"))
            _markers[uint.Parse(fields[0], CultureInfo.InvariantCulture)] = new(Enum.Parse<MarkerKind>(fields[1], true), Number(fields[2]), Number(fields[3]));
    }

    public static Angle? ConeAngle(uint action) => _cones.TryGetValue(action, out var angle) ? angle.Degrees() : null;
    public static float? DonutInner(uint action) => _donuts.TryGetValue(action, out var radius) ? radius : null;
    public static Marker? HeadMarker(uint icon) => _markers.TryGetValue(icon, out var marker) ? marker : null;

    private static float Number(string text) => float.Parse(text, CultureInfo.InvariantCulture);

    private static IEnumerable<string[]> Read(string resource)
    {
        using var s = Utils.LoadResource(resource);
        while (s.ReadLine() is { } line)
            if (line.Length > 0 && line[0] != '#')
                yield return line.Split('\t');
    }
}

using System.IO;
using System.Text.Json.Serialization;

namespace BossMod.Survival;

// some shapes can't be read from the game data: how wide a cone is, or how large the safe middle of a ring is
// this remembers who was hit and who wasn't, and narrows it down from there
public sealed class ShapeLearner(FileInfo? store = null)
{
    public enum Kind { Cone, Donut }

    // half angles in degrees for cones, distances for donuts; sorted, only the ones closest to the edge
    [JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
    public sealed class Record
    {
        public Kind Kind { get; set; }
        public List<float> Hit { get; } = [];
        public List<float> Missed { get; } = [];
    }

    private const int Kept = 6;
    private const float Reliable = 1.5f; // right at the caster or the outer edge, positions are too rough to tell anything
    private static readonly float[] _usualHalfAngles = [10, 15, 22.5f, 30, 45, 60, 75, 90, 105, 120, 135, 150, 165];

    private bool _modified;

    public int Count => Records.Count;
    public Dictionary<uint, Record> Records { get; } = Store.Load<Dictionary<uint, Record>>(store);

    // cone: half angle in radians; donut: radius of the safe middle. Null as long as too little is known
    public Angle? HalfAngle(uint action, Angle fallback)
    {
        if (!Records.TryGetValue(action, out var r) || r.Kind != Kind.Cone)
            return null;
        // one odd observation, for example somebody who was dragged along by lag, must not decide anything; hence the second one
        var atLeast = r.Hit.Count > 1 ? r.Hit[1] : 0;
        var lessThan = r.Missed.Count > 1 ? r.Missed[1] : 180;
        if (lessThan <= atLeast)
            return null; // contradiction
        if (r.Missed.Count > 1)
        {
            var widest = _usualHalfAngles.LastOrDefault(a => a >= atLeast && a <= lessThan);
            return (widest > 0 ? widest : lessThan).Degrees();
        }
        // nobody was ever next to it and not hit; it may still turn out to be wider than assumed
        return atLeast > fallback.Deg ? _usualHalfAngles.FirstOrDefault(a => a >= atLeast, 180).Degrees() : null;
    }

    public float? InnerRadius(uint action)
    {
        if (!Records.TryGetValue(action, out var r) || r.Kind != Kind.Donut || r.Missed.Count < 2)
            return null;
        var safe = r.Missed[1];
        return r.Hit.Count > 1 && r.Hit[1] <= safe ? null : safe;
    }

    public void Observe(uint action, Kind kind, WPos origin, Angle rotation, float range, IEnumerable<(WPos Position, bool Hit)> players)
    {
        foreach (var (position, hit) in players)
        {
            var offset = position - origin;
            var distance = offset.Length();
            if (distance > range - Reliable || kind == Kind.Cone && distance < Reliable)
                continue; // says nothing about the angle or the middle

            if (!Records.TryGetValue(action, out var r) || r.Kind != kind)
                Records[action] = r = new() { Kind = kind };

            // the widest hit and the narrowest miss tell where the edge of a cone is; for the middle of a ring it is the other way around
            var value = kind == Kind.Cone ? Math.Abs((Angle.FromDirection(offset) - rotation).Normalized().Deg) : distance;
            Insert(hit ? r.Hit : r.Missed, value, largestFirst: hit == (kind == Kind.Cone));
        }
    }

    private void Insert(List<float> list, float value, bool largestFirst)
    {
        var at = list.FindIndex(v => largestFirst ? value > v : value < v);
        if (at < 0)
            at = list.Count;
        if (at >= Kept)
            return;
        list.Insert(at, MathF.Round(value, 1));
        if (list.Count > Kept)
            list.RemoveAt(Kept);
        _modified = true;
    }

    // what others have seen counts like our own, but the same observation only once: nobody becomes a second witness by sending the code again
    public void Merge(IReadOnlyDictionary<uint, Record>? others)
    {
        foreach (var (action, other) in others ?? new Dictionary<uint, Record>())
        {
            if (other == null || !Enum.IsDefined(other.Kind) || Records.Count >= AttackMemory.MaxEntries)
                continue;
            if (!Records.TryGetValue(action, out var r))
                Records[action] = r = new() { Kind = other.Kind };
            if (r.Kind != other.Kind)
                continue;
            var limit = r.Kind == Kind.Cone ? 180 : 100;
            merge(r.Hit, other.Hit, limit, r.Kind == Kind.Cone);
            merge(r.Missed, other.Missed, limit, r.Kind != Kind.Cone);
        }

        void merge(List<float> ours, List<float> theirs, float limit, bool largestFirst)
        {
            foreach (var values in theirs.Where(v => v >= 0 && v <= limit).Take(Kept).GroupBy(v => MathF.Round(v, 1)).ToList())
                for (var i = ours.Count(v => Math.Abs(v - values.Key) < 0.05f); i < values.Count(); ++i)
                    Insert(ours, values.Key, largestFirst);
        }
    }

    public ShapeLearner Copy()
    {
        var copy = new ShapeLearner();
        copy.Merge(Records);
        return copy;
    }

    public void Save()
    {
        if (!_modified)
            return;
        _modified = false;
        Store.Save(store, Records);
    }

    public void Forget()
    {
        Records.Clear();
        _modified = true;
        Save();
    }
}

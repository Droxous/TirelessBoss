namespace BossMod.Survival;

// recognises attacks that advance by the same distance again and again, and tells where they will go next
public sealed class StepPredictor
{
    public readonly record struct Prediction(AOEShape Shape, WPos Origin, Angle Rotation, DateTime Activation);

    private const int Ahead = 3;
    private const float SamePlace = 0.7f;
    private const float SameRhythm = 0.35f;
    private const float Patience = 0.7f; // the next one may be this late before the row counts as finished

    private sealed class Row
    {
        public uint Action;
        public AOEShape Shape = null!;
        public WPos Last;
        public WDir Step;
        public Angle Rotation;
        public DateTime LastAt;
        public float Interval;
        public int Repeats; // how often the step was the same
    }

    private readonly Dictionary<ulong, Row> _rows = [];

    public void Clear() => _rows.Clear();

    public void Observe(ulong caster, uint action, AOEShape shape, WPos origin, Angle rotation, DateTime now)
    {
        if (!_rows.TryGetValue(caster, out var row))
        {
            _rows[caster] = new() { Action = action, Shape = shape, Last = origin, Rotation = rotation, LastAt = now };
            return;
        }

        var step = origin - row.Last;
        var interval = (float)(now - row.LastAt).TotalSeconds;
        if (interval < 0.1f)
            return; // several hits of the same attack

        // the first one of a row often has its own action, so only the shape has to stay the same
        var plausible = shape == row.Shape && interval < 4 && step.Length() is > 1 and < 16;
        var same = plausible && (step - row.Step).Length() < SamePlace && Math.Abs(interval - row.Interval) < SameRhythm;
        // many rows show their direction from the start; then one step is enough
        var announced = plausible && row.Step == default && rotation.AlmostEqual(Angle.FromDirection(step), 0.09f) && rotation.AlmostEqual(row.Rotation, 0.09f);

        row.Repeats = same ? row.Repeats + 1 : announced ? 1 : 0;
        (row.Action, row.Shape, row.Last, row.Rotation, row.LastAt) = (action, shape, origin, rotation, now);
        (row.Step, row.Interval) = plausible ? (step, interval) : (default, 0);
    }

    public IEnumerable<Prediction> Predict(DateTime now)
    {
        foreach (var row in _rows.Values)
        {
            if (row.Repeats == 0 || row.LastAt.AddSeconds(row.Interval + Patience) < now)
                continue;
            for (var i = 1; i <= Ahead; ++i)
                yield return new(row.Shape, row.Last + i * row.Step, row.Rotation, row.LastAt.AddSeconds(i * row.Interval));
        }
    }
}

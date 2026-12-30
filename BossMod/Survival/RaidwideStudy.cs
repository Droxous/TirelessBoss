namespace BossMod.Survival;

// attacks that reach the whole arena still leave a way out more often than it looks: behind an obstacle, or far away from the centre
// who got hit and how hard tells which one it is
public static class RaidwideStudy
{
    public readonly record struct Witness(WPos Position, bool Hit, float Share); // Share: how much of the full health it took
    public readonly record struct Obstacle(uint OID, WPos Position, float Radius);

    private const float MuchHarder = 3; // that many times the damage close by means that the distance matters
    private const float AlmostTheSame = 1.5f;
    private const float FarEnoughApart = 8;

    // true if the obstacle is between the origin of the attack and the spot
    public static bool Covers(in Obstacle obstacle, WPos origin, WPos spot)
    {
        var way = spot - origin;
        var length = way.Length();
        if (length < 0.1f)
            return false;
        way /= length;
        var toObstacle = obstacle.Position - origin;
        var along = toObstacle.Dot(way);
        return along > 0 && along < length && Math.Abs(toObstacle.Dot(way.OrthoL())) < obstacle.Radius;
    }

    // the kind of object that everybody who got away was hiding behind, and nobody who was hit
    public static uint? FindCover(WPos origin, IReadOnlyCollection<Witness> witnesses, IReadOnlyCollection<Obstacle> obstacles)
    {
        if (!witnesses.Any(w => w.Hit) || witnesses.All(w => w.Hit))
            return null;
        foreach (var kind in obstacles.GroupBy(o => o.OID))
            if (witnesses.All(w => w.Hit != kind.Any(o => Covers(o, origin, w.Position))))
                return kind.Key;
        return null;
    }

    // the distance from which on it only hurts as much as it does far away
    public static float? FindFalloff(WPos origin, IEnumerable<Witness> witnesses)
    {
        var sorted = witnesses.Where(w => w.Hit && w.Share > 0).Select(w => (Distance: (w.Position - origin).Length(), w.Share)).OrderBy(w => w.Distance).ToList();
        if (sorted.Count < 3 || sorted[^1].Distance - sorted[0].Distance < FarEnoughApart || sorted[0].Share < MuchHarder * sorted[^1].Share)
            return null;
        var far = sorted[^1].Share;
        var safe = sorted[^1].Distance;
        for (var i = sorted.Count - 1; i >= 0 && sorted[i].Share <= AlmostTheSame * far; --i)
            safe = sorted[i].Distance;
        return safe;
    }

    // it hurts just as much close by, so the distance doesn't matter after all
    public static bool Disproves(float falloff, WPos origin, IReadOnlyCollection<Witness> witnesses)
    {
        var hurt = witnesses.Where(w => w.Hit && w.Share > 0).Select(w => (Distance: (w.Position - origin).Length(), w.Share)).ToList();
        var inside = hurt.Where(w => w.Distance < falloff * 0.7f).ToList();
        var outside = hurt.Where(w => w.Distance >= falloff).ToList();
        return inside.Count > 0 && outside.Count > 0 && inside.All(w => w.Share <= AlmostTheSame * outside.Max(o => o.Share));
    }

    // everywhere the attack reaches: the arena without the shadows of the obstacles
    public static DistFn Exposed(WPos origin, IReadOnlyCollection<Obstacle> obstacles)
    {
        const float far = 100;
        return ShapeDistance.Union([.. obstacles.Where(o => (o.Position - origin).Length() > 0.5f).Select(o =>
        {
            var way = o.Position - origin;
            var distance = way.Length();
            // a bit less than the real shadow, because the edge is where people die
            var half = o.Radius * 0.8f < distance ? Angle.Asin(o.Radius * 0.8f / distance) : 90.Degrees();
            return ShapeDistance.DonutSector(origin, distance + o.Radius * 0.5f, far, Angle.FromDirection(way), half);
        })]).Inverted();
    }
}

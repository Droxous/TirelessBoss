using BossMod.Pathfinding;
using System.Diagnostics;

namespace BossMod.Survival;

public enum DangerLevel
{
    Safe, // nothing will hit this spot
    Unavoidable, // it will hit, but there is nowhere to go
    Watch, // it will hit, there is still time to spare
    Leave, // time to spare is used up, go now
    TooLate, // walking will not make it
}

// what threatens the player right now; the default value means no danger
public readonly record struct DangerReport(DangerLevel Level)
{
    public DateTime HitAt { get; init; } // when the attack lands; in the past for areas that hurt all the time
    public float TimeToHit { get; init; } // seconds left to be out, with ping and server delay already taken off
    public float Slack { get; init; } // how long the player can afford to stand still
    public WPos? Exit { get; init; } // closest spot that is safe
    public float ExitDistance { get; init; }
    public ulong Source { get; init; } // what the zone belongs to, usually the caster
    public bool Lingering { get; init; } // the area hurts all the time rather than once
    public bool Deadly { get; init; } // standing there means death
    public bool IsCure => Source == DebuffWatch.CureZone; // nothing hits here, but a debuff has to come off somewhere else

    public bool Fleeing { get; init; } // the player is on the way out
    public bool JustOut { get; init; } // past the edge, but only by a moment
    public bool TurningChangesCourse { get; init; } // the character runs where it faces, so facing the enemy means running back

    public bool InDanger => Level >= DangerLevel.Watch;
}

// finds out if and when a spot will be hit, and where to go instead
// the pathfinder answers the same question for automatic movement, but it only runs when that is on; this is a lot cheaper and always runs
public sealed class DangerScanner
{
    public const float Step = 0.5f; // distance between two spots that are tried
    public const float Padding = 0.3f; // go this much further than the very edge
    private const float DeadlyMargin = 0.3f; // leave this much earlier if staying means death
    private const float NearReach = 8;
    private const float MiddleReach = 16;
    private const float FarReach = 40;
    private const float SlowInterval = 0.1f;
    private const float SlowMilliseconds = 1;
    private const float LookAhead = 10; // mechanics further away than this don't matter for where to go now
    private const float SameWave = 0.75f; // zones this close together have to be avoided at the same time
    private const int MaxWaves = 3;
    private const int MaxFollowUps = 16; // looking ahead is the expensive part, so only do it for the best spots
    private const float FollowUpReach = 14;
    private const float SameDirection = 0.95f; // cosine, about 18 degrees
    private const float OtherDistance = 3;
    private const float SameHit = 1.5f; // zones that activate this soon after the first one count as the same mechanic

    public readonly record struct Request(WPos Position, float Speed, DateTime Now, float Rtt, float LeaveMargin, Actor? Target = null, float AttackRange = 0);

    private readonly record struct Candidate(WPos Position, float Distance, float Score);
    public float LookAheadMilliseconds { get; init; } = 2; // a few fights have areas that take very long to calculate; then the best spot so far has to do

    private readonly List<Candidate> _candidates = [];
    private readonly List<Sdf> _blocking = [];
    private readonly List<(Sdf Shape, float Time)> _onTheWay = []; // zones that the player isn't in yet
    private readonly List<(float Time, List<Sdf> Shapes)> _waves = []; // what comes after the first hit
    private ArenaGrid? _grid;
    private float _padding;
    private readonly (DateTime At, DateTime HitAt, int NumZones, Candidate? Exit, bool Slow)[] _last = new (DateTime, DateTime, int, Candidate?, bool)[3]; // for each way to look at the areas
    private int _attempt;
    private readonly List<(Sdf shape, DateTime activation, ulong tag)> _fewer = [];
    private List<(Sdf shape, DateTime activation, ulong tag)> _zones = []; // what has to be avoided at all

    public DangerReport Scan(AIHints hints, in Request req)
    {
        var first = float.MaxValue;
        DateTime hitAt = default;
        ulong source = 0;
        var speed = Math.Max(req.Speed, 1);
        _zones = hints.ForbiddenZones;
        foreach (var (shape, activation, tag) in _zones)
        {
            if (!shape.Check(req.Position))
                continue;
            var time = SecondsToLeave(activation, req.Now, req.Rtt);
            if (time < first)
                (first, hitAt, source) = (time, activation, tag);
        }
        if (first == float.MaxValue)
            return default;

        var lingering = hitAt <= req.Now && source != DebuffWatch.CureZone;
        _grid = hints.PathfindMapBounds is ArenaBoundsCustom custom ? ArenaGrid.Of(custom) : null;
        _attempt = 0;
        CollectOnTheWay(req);

        var exit = FindExit(hints, req, first, hitAt, speed);
        if (exit == null && Compromise(hints, req, speed) is { } last)
            (exit, first, hitAt, source, lingering) = (last.Exit, last.Time, last.HitAt, last.Source, false);
        if (exit is not { } e)
            return new(DangerLevel.Unavoidable) { HitAt = hitAt, TimeToHit = first, Source = source, Lingering = lingering, Deadly = IsDeadly(hints, hitAt, source) };

        var walk = e.Distance / speed;
        var slack = first - walk;
        // the margin for ping and server is generous, so the attack is only certain to hit once even that isn't enough
        var certain = !lingering && source != DebuffWatch.CureZone && (hitAt - req.Now).TotalSeconds < walk;
        var deadly = IsDeadly(hints, hitAt, source);
        var level = certain ? DangerLevel.TooLate : slack <= req.LeaveMargin + (deadly ? DeadlyMargin : 0) ? DangerLevel.Leave : DangerLevel.Watch;
        return new(level) { HitAt = hitAt, TimeToHit = first, Slack = slack, Exit = e.Position, ExitDistance = e.Distance, Source = source, Lingering = lingering, Deadly = deadly };
    }

    // no spot is safe from everything: then being hit by what doesn't kill is the better deal, and getting rid of a debuff comes last
    private (Candidate Exit, float Time, DateTime HitAt, ulong Source)? Compromise(AIHints hints, in Request req, float speed)
    {
        for (var attempt = 0; attempt < 2; ++attempt)
        {
            _fewer.Clear();
            (float Time, DateTime HitAt, ulong Source) first = (float.MaxValue, default, 0);
            foreach (var zone in hints.ForbiddenZones)
            {
                if (attempt == 0 ? !IsDeadly(hints, zone.activation, zone.tag) : zone.tag == DebuffWatch.CureZone)
                    continue;
                _fewer.Add(zone);
                if (zone.shape.Check(req.Position) && SecondsToLeave(zone.activation, req.Now, req.Rtt) is var time && time < first.Time)
                    first = (time, zone.activation, zone.tag);
            }
            if (first.Time == float.MaxValue || _fewer.Count == hints.ForbiddenZones.Count)
                continue;
            _zones = _fewer;
            _attempt = attempt + 1;
            CollectOnTheWay(req);
            if (FindExit(hints, req, first.Time, first.HitAt, speed) is { } exit)
                return (exit, first.Time, first.HitAt, first.Source);
        }
        return null;
    }

    private void CollectOnTheWay(in Request req)
    {
        _onTheWay.Clear();
        foreach (var (shape, activation, _) in _zones)
            if (!shape.Check(req.Position))
                _onTheWay.Add((shape, SecondsToLeave(activation, req.Now, req.Rtt)));
    }

    // modules don't say which enemy an area belongs to, but both end at the same time
    public static bool IsDeadly(AIHints hints, DateTime activation, ulong tag)
    {
        if (tag == DebuffWatch.CureZone)
            return hints.Affliction.What.Deadly;
        if (hints.Affliction.What.Kind == AfflictionKind.NextHit && activation != default)
            return true;
        foreach (var hit in hints.LethalHits)
            if (tag == hit.Source || tag == 0 && Math.Abs((hit.At - activation).TotalSeconds) < LethalHit.SameTime)
                return true;
        return false;
    }

    public static float SecondsToLeave(DateTime activation, DateTime now, float rtt)
        => activation <= now ? 0 : Math.Max(0, (float)(activation - now).TotalSeconds - NavigationDecision.CushionFromRTT(rtt));

    // true if nothing is going to hit the spot within the given time
    public static bool IsSpotSafe(AIHints hints, WPos spot, DateTime until)
    {
        if (!InArena(hints, spot))
            return false;
        foreach (var (shape, activation, _) in hints.ForbiddenZones)
            if (activation <= until && shape.Check(spot))
                return false;
        return true;
    }

    // true if a straight walk doesn't leave the arena or lead through something that hits on the way
    public static bool IsWalkSafe(AIHints hints, WPos from, WPos to, float speed, DateTime now, float rtt)
    {
        var way = to - from;
        var length = way.Length();
        if (length < 0.01f)
            return true;
        var dir = way / length;
        for (var d = 1f; d < length; d += 1)
        {
            var p = from + d * dir;
            if (!InArena(hints, p))
                return false;
            foreach (var (shape, activation, _) in hints.ForbiddenZones)
                if (SecondsToLeave(activation, now, rtt) <= d / speed && shape.Check(p))
                    return false;
        }
        return true;
    }

    private static bool InArena(AIHints hints, WPos p) => hints.PathfindMapBounds.Contains(p - hints.PathfindMapCenter) && !IsBlocked(hints, p);

    private static bool IsBlocked(AIHints hints, WPos p)
    {
        foreach (var obstacle in hints.TemporaryObstacles)
            if (obstacle.Check(p))
                return true;
        return IsWall(hints, p);
    }

    private static bool IsWall(AIHints hints, WPos p)
    {
        var (bitmap, rect) = hints.PathfindMapObstacles;
        if (bitmap == null)
            return false;
        var cell = (p - hints.PathfindMapCenter) / bitmap.PixelSize;
        var x = (int)MathF.Floor(cell.X) + (rect.Left + rect.Right) / 2;
        var y = (int)MathF.Floor(cell.Z) + (rect.Top + rect.Bottom) / 2;
        return x >= 0 && y >= 0 && x < bitmap.Width && y < bitmap.Height ? bitmap[x, y] : hints.PathfindMapEdges.IsBeyond(x, y, bitmap);
    }

    private Candidate? FindExit(AIHints hints, in Request req, float timeToHit, DateTime hitAt, float speed)
    {
        // if finding the way took long, keep it for a moment instead of doing it again every frame
        var age = (req.Now - _last[_attempt].At).TotalSeconds;
        if (_last[_attempt].Slow && age is >= 0 and < SlowInterval && _last[_attempt].NumZones == _zones.Count && Math.Abs((_last[_attempt].HitAt - hitAt).TotalSeconds) < 0.1)
        {
            if (_last[_attempt].Exit is not { } known)
                return null;
            if (_zones == _fewer || IsSpotSafe(hints, known.Position, hitAt))
                return known with { Distance = (known.Position - req.Position).Length() };
        }

        // most ways out are short; only look at the whole arena if there is nothing close by
        // spots that something else hits a bit later are taken only if there are no better ones, and tight ones last
        var started = Stopwatch.GetTimestamp();
        var exit = FindExit(hints, req, timeToHit, speed, NearReach, SameHit * 2, Padding)
            ?? FindExit(hints, req, timeToHit, speed, MiddleReach, SameHit, Padding)
            ?? FindExit(hints, req, timeToHit, speed, FarReach, SameHit, Padding)
            ?? FindExit(hints, req, timeToHit, speed, FarReach, 0.1f, 0);
        _last[_attempt] = (req.Now, hitAt, _zones.Count, exit, Stopwatch.GetElapsedTime(started).TotalMilliseconds > SlowMilliseconds);
        return exit;
    }

    private Candidate? FindExit(AIHints hints, in Request req, float timeToHit, float speed, float reach, float horizon, float padding)
    {
        _padding = padding;
        _blocking.Clear();
        foreach (var (shape, activation, _) in _zones)
        {
            var time = SecondsToLeave(activation, req.Now, req.Rtt);
            if (time <= timeToHit + horizon)
                _blocking.Add(shape);
        }

        // the spots are counted from the centre of the arena
        _candidates.Clear();
        var center = hints.PathfindMapCenter;
        var start = (req.Position - center) / Step;
        var (startX, startZ, cells) = ((int)MathF.Round(start.X), (int)MathF.Round(start.Z), (int)(reach / Step));
        for (var iz = startZ - cells; iz <= startZ + cells; ++iz)
        {
            var z = iz * Step;
            for (var ix = startX - cells; ix <= startX + cells; ix += VFloat.Count)
            {
                var offset = new WVec(VV.CreateSequence(ix * Step, Step), VV.Create(z));
                var inside = _grid?.Inside(ix, iz) ?? hints.PathfindMapBounds.Contains(offset);
                if (VV.EqualsAll(inside, VBool.Zero))
                    continue;

                var row = offset + new WVec(center);
                var way = row - new WVec(req.Position);
                var hit = ~inside | VV.GreaterThan(way.X * way.X + way.Z * way.Z, VV.Create(reach * reach));
                foreach (var shape in _blocking)
                {
                    if (VV.EqualsAll(hit, VBool.AllBitsSet))
                        break;
                    hit |= shape.Distance(row) < padding;
                }
                if (VV.EqualsAll(hit, VBool.AllBitsSet))
                    continue;

                for (var i = 0; i < VFloat.Count; ++i)
                {
                    if (hit[i] != 0)
                        continue;
                    var p = center + new WDir((ix + i) * Step, z);
                    var distance = (p - req.Position).Length();
                    _candidates.Add(new(p, distance, Score(req, p, distance, timeToHit, speed)));
                }
            }
        }

        // checking the way costs more than checking the spot, so start with the best and stop at the first good one
        // with more mechanics on the way, a spot is only as good as the way it leaves for the next ones
        CollectWaves(hints, req, timeToHit + horizon);
        (Candidate Spot, float Score)? chosen = null;
        var followUps = 0;
        var started = Stopwatch.GetTimestamp();
        for (var attempts = 0; attempts < 24 && _candidates.Count > 0; ++attempts)
        {
            var best = 0;
            for (var i = 1; i < _candidates.Count; ++i)
                if (_candidates[i].Score < _candidates[best].Score)
                    best = i;
            var c = _candidates[best];
            if (chosen is { } known && c.Score >= known.Score)
                break; // even without a way to go afterwards it wouldn't be better
            if (InArena(hints, c.Position) && !CrossesSomethingElse(hints, req, c.Position, speed))
            {
                var later = FollowUp(hints, req, c.Position, timeToHit, speed);
                if (chosen is not { } other || c.Score + later < other.Score)
                    chosen = (c, c.Score + later);
                if (later <= 0 || ++followUps >= MaxFollowUps || Stopwatch.GetElapsedTime(started).TotalMilliseconds > LookAheadMilliseconds)
                    break;
                // the neighbours have the same problem, so look in another direction or at a different distance
                var (here, way) = (req.Position, c.Position - req.Position);
                _candidates.RemoveAll(o => Math.Abs(o.Distance - c.Distance) < OtherDistance && (o.Position - here).Dot(way) > SameDirection * o.Distance * c.Distance);
            }

            // its neighbours most likely have the same problem
            _candidates.RemoveAll(o => (o.Position - c.Position).LengthSq() < 1);
        }
        if (chosen is not { } result)
            return null;
        var refined = Refine(hints, req, result.Spot);
        // right at the edge the next mechanic may be harder to get out of
        return _waves.Count > 0 && refined.Score + FollowUp(hints, req, refined.Position, timeToHit, speed) > result.Score + 0.01f ? result.Spot : refined;
    }

    private void CollectWaves(AIHints hints, in Request req, float from)
    {
        _waves.Clear();
        foreach (var (shape, activation, _) in _zones) // sorted by time
        {
            var time = SecondsToLeave(activation, req.Now, req.Rtt);
            if (time <= from || time > from + LookAhead)
                continue;
            if (_waves.Count == 0 || time > _waves[^1].Time + SameWave)
            {
                if (_waves.Count == MaxWaves)
                    break;
                _waves.Add((time, []));
            }
            _waves[^1].Shapes.Add(shape);
        }
    }

    // how bad it is to stand there when the mechanics after this one come, in seconds like the score
    private float FollowUp(AIHints hints, in Request req, WPos spot, float timeToHit, float speed)
    {
        var cushion = NavigationDecision.CushionFromRTT(req.Rtt);
        var free = timeToHit + cushion; // from then on the player can leave the spot
        var cost = 0f;
        foreach (var (time, shapes) in _waves)
        {
            if (!shapes.Any(s => s.Distance(spot) < _padding))
                continue;
            if (ClosestClear(hints, spot, shapes) is not { } next)
                return cost + 10 * FollowUpReach / speed;
            var walk = (next - spot).Length() / speed;
            // walking there is a nuisance, not making it in time is a hit
            cost += 0.5f * walk + 10 * Math.Max(0, walk - (time - free));
            spot = next;
            free = time + cushion;
        }
        return cost;
    }

    private WPos? ClosestClear(AIHints hints, WPos from, List<Sdf> shapes)
    {
        for (var distance = 1f; distance <= FollowUpReach; distance += 1)
        {
            for (var i = 0; i < 16; i += VFloat.Count)
            {
                var angle = VV.CreateSequence(i * MathF.Tau / 16, MathF.Tau / 16);
                var points = new WVec(from) + new WVec(VV.Sin(angle), VV.Cos(angle)) * distance;
                var hit = VBool.Zero;
                foreach (var shape in shapes)
                    hit |= shape.Distance(points) < _padding;
                for (var j = 0; j < VFloat.Count; ++j)
                    if (hit[j] == 0 && new WPos(points.X[j], points.Z[j]) is var p && InArena(hints, p))
                        return p;
            }
        }
        return null;
    }

    // short ways first, but if there is time for it, prefer spots from which the target can still be attacked
    private static float Score(in Request req, WPos p, float distance, float timeToHit, float speed)
    {
        var walk = distance / speed;
        var score = walk;
        if (walk > timeToHit)
            score += 10 * (walk - timeToHit);
        else if (req.Target is { } target && req.AttackRange > 0)
            score += Math.Clamp((p - target.Position).Length() - req.AttackRange, 0, 10) * 0.25f;
        return score;
    }

    private bool CrossesSomethingElse(AIHints hints, in Request req, WPos to, float speed)
    {
        var way = to - req.Position;
        var length = way.Length();
        var dir = way / Math.Max(length, 0.01f);
        for (var d = 1f; d < length; d += 1)
        {
            var p = req.Position + d * dir;
            if (_grid != null ? !_grid.Contains(p - hints.PathfindMapCenter) || IsBlocked(hints, p) : !InArena(hints, p))
                return true;
        }

        foreach (var (shape, time) in _onTheWay)
        {
            // several steps of the way at once
            for (var d = Math.Max(1, MathF.Ceiling(time * speed)); d < length; d += VFloat.Count)
            {
                var steps = VV.CreateSequence(d, 1f);
                var points = new WVec(req.Position) + new WVec(steps * dir.X, steps * dir.Z);
                var hit = VV.LessThan(shape.Distance(points), VFloat.Zero) & VV.LessThan(steps, VV.Create(length));
                if (!VV.EqualsAll(hit, VBool.Zero))
                    return true;
            }
        }
        return false;
    }

    // the spots that are tried are half a yalm apart; walk back along the way until just outside the edge
    private Candidate Refine(AIHints hints, in Request req, Candidate c)
    {
        var from = req.Position;
        var (inside, outside) = (0f, 1f);
        for (var i = 0; i < 5; ++i)
        {
            var middle = (inside + outside) / 2;
            if (IsClear(from + middle * (c.Position - from)))
                outside = middle;
            else
                inside = middle;
        }
        var spot = from + outside * (c.Position - from);
        return InArena(hints, spot) ? new(spot, c.Distance * outside, c.Score) : c;
    }

    private bool IsClear(WPos p)
    {
        foreach (var shape in _blocking)
            if (shape.Distance(p) < _padding)
                return false;
        return true;
    }
}

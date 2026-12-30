namespace BossMod.Survival;

// walks the player out of a mechanic at the last moment and back in once it is over, for people who otherwise move themselves
public sealed class StepOutPlanner
{
    public enum Phase
    {
        Idle,
        Leaving,
        Waiting, // outside, the mechanic isn't over yet
        Returning,
    }

    public readonly record struct Input(
        DateTime Now,
        WPos Position,
        float Speed,
        float Rtt,
        DangerReport Danger,
        bool PlayerMoves, // the player holds a movement key
        bool Allowed, // in combat, on foot, nothing else moves the character
        Actor? Target,
        float AttackRange, // distance from the centre of the target from which attacks still reach
        bool StepBackIn,
        Positional Side = Positional.Any); // where the next attack wants us

    private const float ArriveTolerance = 0.15f;
    private const float RangeTolerance = 0.5f;
    private const float QuietTime = 1; // the way back must stay safe for this long after arriving
    private const float GiveUpAfter = 15;
    private const float LongestDetour = 1; // seconds that the way to the right side may take longer than the direct one
    // in degrees from where the target faces; a bit away from the borders between front, flank and rear
    private static readonly float[] _flank = [55, 70, 90, 110, 125];
    private static readonly float[] _rear = [145, 160, 180];

    public Phase Current { get; private set; }
    public WPos? Destination { get; private set; }
    public float BackIn { get; private set; } = float.MaxValue; // seconds until the target is in reach again
    private DateTime _since;

    public void Reset()
    {
        Current = Phase.Idle;
        Destination = null;
        BackIn = float.MaxValue;
    }

    // returns the spot to walk to, or null to leave the movement alone
    public WPos? Update(in Input input, AIHints hints)
    {
        BackIn = float.MaxValue;
        if (!input.Allowed)
        {
            Reset();
            return null;
        }

        if (input.PlayerMoves)
        {
            // never fight over the controls; and somebody who moves again doesn't need to be brought back either
            if (Current != Phase.Leaving || !input.Danger.InDanger)
                Reset();
            Destination = null;
            return null;
        }

        if (input.Danger.Exit is { } exit && (input.Danger.Level is DangerLevel.Leave or DangerLevel.TooLate || Current == Phase.Leaving && input.Danger.InDanger))
        {
            Enter(Phase.Leaving, input.Now);
            return Destination = exit;
        }

        switch (Current)
        {
            case Phase.Leaving:
                Enter(Phase.Waiting, input.Now);
                goto case Phase.Waiting;

            case Phase.Waiting:
            case Phase.Returning:
                if (!input.StepBackIn || input.Target is not { IsDead: false } target || (input.Now - _since).TotalSeconds > GiveUpAfter)
                {
                    Reset();
                    return null;
                }

                var toPlayer = input.Position - target.Position;
                var distance = toPlayer.Length();
                var inReach = distance <= input.AttackRange - RangeTolerance + ArriveTolerance;
                if (inReach && (Current != Phase.Returning || IsAt(target, input.Position, input.Side)))
                {
                    // back in reach; but stay ready if the mechanic pushed us out only partly
                    if (input.Danger.Level == DangerLevel.Safe)
                        Reset();
                    return null;
                }

                var direct = target.Position + Math.Min(distance, input.AttackRange - RangeTolerance) / Math.Max(distance, 0.01f) * toPlayer;
                if (SideSpot(input, target, direct, hints) is { } side)
                {
                    Enter(Phase.Returning, input.Now);
                    BackIn = Math.Max(0, distance - input.AttackRange) / input.Speed;
                    return Destination = side;
                }
                if (inReach)
                {
                    // the right side can't be reached any more, for example because the boss turned
                    if (input.Danger.Level == DangerLevel.Safe)
                        Reset();
                    return null;
                }
                if (CanGo(input, direct, hints))
                {
                    Enter(Phase.Returning, input.Now);
                    BackIn = Math.Max(0, distance - input.AttackRange) / input.Speed;
                    return Destination = direct;
                }
                BackIn = (float)Math.Max(0, (BlockedUntil(hints, direct) - input.Now).TotalSeconds) + Math.Max(0, distance - input.AttackRange) / input.Speed;
                Enter(Phase.Waiting, input.Now);
                Destination = null;
                return null;

            default:
                return null;
        }
    }

    private static bool CanGo(in Input input, WPos spot, AIHints hints)
    {
        var arrival = input.Now.AddSeconds((spot - input.Position).Length() / input.Speed + QuietTime);
        return DangerScanner.IsSpotSafe(hints, spot, arrival) && DangerScanner.IsWalkSafe(hints, input.Position, spot, input.Speed, input.Now, input.Rtt);
    }

    private static DateTime BlockedUntil(AIHints hints, WPos spot)
    {
        DateTime last = default;
        foreach (var (shape, activation, _) in hints.ForbiddenZones)
            if (activation > last && shape.Check(spot))
                last = activation;
        return last;
    }

    // the closest spot on the side the next attack wants, or null if the direct way is just as good or the only one
    private static WPos? SideSpot(in Input input, Actor target, WPos direct, AIHints hints)
    {
        if (input.Side is not (Positional.Flank or Positional.Rear) || IsAt(target, direct, input.Side))
            return null;
        var limit = (direct - input.Position).Length() + LongestDetour * input.Speed;
        WPos? best = null;
        foreach (var angle in input.Side == Positional.Flank ? _flank : _rear)
        {
            foreach (var sign in (ReadOnlySpan<int>)[-1, 1])
            {
                var spot = target.Position + (input.AttackRange - RangeTolerance) * (target.Rotation + (sign * angle).Degrees()).ToDirection();
                var way = (spot - input.Position).Length();
                if (way >= limit || !CanGo(input, spot, hints))
                    continue;
                best = spot;
                limit = way;
            }
        }
        return best;
    }

    public static bool IsAt(Actor target, WPos position, Positional side)
    {
        if (side is not (Positional.Flank or Positional.Rear) || target.Omnidirectional)
            return true;
        var offset = position - target.Position;
        if (offset.LengthSq() < 0.01f)
            return true;
        var front = target.Rotation.ToDirection().Dot(offset.Normalized());
        return side == Positional.Flank ? MathF.Abs(front) < 0.7071067f : front < -0.7071068f;
    }

    private void Enter(Phase phase, DateTime now)
    {
        if (Current == phase)
            return;
        // waiting and returning share one timer, so that going back and forth between them can't go on forever
        if (phase is not (Phase.Waiting or Phase.Returning) || Current is not (Phase.Waiting or Phase.Returning))
            _since = now;
        Current = phase;
    }
}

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
        bool StepBackIn);

    private const float ArriveTolerance = 0.15f;
    private const float RangeTolerance = 0.5f;
    private const float QuietTime = 1; // the way back must stay safe for this long after arriving
    private const float GiveUpAfter = 15;

    public Phase Current { get; private set; }
    public WPos? Destination { get; private set; }
    private DateTime _since;

    public void Reset()
    {
        Current = Phase.Idle;
        Destination = null;
    }

    // returns the spot to walk to, or null to leave the movement alone
    public WPos? Update(in Input input, AIHints hints)
    {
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
                if (distance <= input.AttackRange - RangeTolerance + ArriveTolerance)
                {
                    // back in reach; but stay ready if the mechanic pushed us out only partly
                    if (input.Danger.Level == DangerLevel.Safe)
                        Reset();
                    return null;
                }

                var spot = target.Position + (input.AttackRange - RangeTolerance) / distance * toPlayer;
                var arrival = input.Now.AddSeconds((spot - input.Position).Length() / input.Speed + QuietTime);
                if (DangerScanner.IsSpotSafe(hints, spot, arrival) && DangerScanner.IsWalkSafe(hints, input.Position, spot, input.Speed, input.Now, input.Rtt))
                {
                    Enter(Phase.Returning, input.Now);
                    return Destination = spot;
                }
                Enter(Phase.Waiting, input.Now);
                Destination = null;
                return null;

            default:
                return null;
        }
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

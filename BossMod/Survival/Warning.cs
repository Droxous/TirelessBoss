namespace BossMod.Survival;

// what to tell players who move themselves
public readonly record struct Warning(string Text, float SecondsLeft, bool Urgent)
{
    private static readonly string[] _directions = ["forward", "forward right", "right", "back right", "back", "back left", "left", "forward left"];

    // expected: share of the health the hit takes, null if nobody knows; azimuth: where the camera looks
    public static Warning? For(SurvivalConfig config, in DangerReport danger, float? expected, WPos position, Angle azimuth)
    {
        if (!danger.InDanger || danger.JustOut || danger.Slack > config.WarnSeconds || !danger.Deadly && expected * 100 < config.WarnShare)
            return null;
        if (danger.Exit is not { } exit)
            return null;
        if (danger.Level == DangerLevel.TooLate)
            return new("Brace yourself", 0, true);
        return new($"Move {Direction(exit - position, azimuth)}", Math.Max(0, danger.Slack), danger.Slack <= 0);
    }

    private const float DebuffSoon = 10;
    private const float ModeSoon = 3;

    // debuffs that kill, and those that tell the player to stand still or to keep moving
    public static Warning? For(in AfflictionReport debuff, WPos position, Angle azimuth, DateTime now)
    {
        if (!debuff.IsSet || debuff.ComingOff)
            return null;
        var left = debuff.EndsAt == DateTime.MaxValue ? 0 : (float)(debuff.EndsAt - now).TotalSeconds;
        var what = debuff.What;
        return what.Kind switch
        {
            AfflictionKind.StandStill => new("Stand still", left, true),
            AfflictionKind.KeepMoving => new("Keep moving", left, true),
            AfflictionKind.StandStillAtEnd when left is > 0 and < ModeSoon => new("Stand still", left, left < 1),
            AfflictionKind.KeepMovingAtEnd when left is > 0 and < ModeSoon => new("Keep moving", left, left < 1),
            AfflictionKind.Stacks when what.Deadly && what.Limit > 0 && debuff.Stacks >= what.Limit - 1 => new($"{debuff.Name}: one more kills", 0, true),
            AfflictionKind.RunsOut when left is > 0 and < DebuffSoon && (what.Deadly || what.Cure is Cure.Touch or Cure.GetHit)
                => new($"{debuff.Name}: {(debuff.Spot is { } spot ? Way(spot - position, azimuth) : what.Todo)}", left, what.Deadly),
            _ => null
        };
    }

    private static string Way(WDir way, Angle azimuth) => way.LengthSq() < 1 ? "stay here" : $"move {Direction(way, azimuth)}";

    // attacks that can't be avoided and kill
    public static Warning? For(IReadOnlyList<LethalHit> hits, DateTime now)
    {
        foreach (var hit in hits)
        {
            var left = (float)(hit.At - now).TotalSeconds;
            if (left > 0 && hit.Interruptible)
                return new("Interrupt it", left, true);
            if (left > 0 && hit.Enrage)
                return new("Kill it", left, left < 5);
            if (left > 0 && hit.AtPlayer)
                return new("Deadly hit on you", left, true);
        }
        return null;
    }

    // as seen on the screen, because nobody has time to think about north and south
    public static string Direction(WDir way, Angle azimuth)
    {
        var onScreen = SurvivalGuard.OnScreen(way, azimuth);
        var clockwise = MathF.Atan2(onScreen.X, -onScreen.Y) * 4 / MathF.PI;
        return _directions[((int)MathF.Round(clockwise) + 8) % 8];
    }
}

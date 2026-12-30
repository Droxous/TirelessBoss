namespace BossMod.Survival;

// what to tell players who move themselves
public readonly record struct Warning(string Text, float SecondsLeft, bool Urgent)
{
    private static readonly string[] _directions = ["forward", "forward right", "right", "back right", "back", "back left", "left", "forward left"];

    // expected: share of the health the hit takes, null if nobody knows; azimuth: where the camera looks
    public static Warning? For(SurvivalConfig config, in DangerReport danger, float? expected, WPos position, Angle azimuth)
    {
        if (!danger.InDanger || danger.JustOut || danger.Slack > config.WarnSeconds || expected * 100 < config.WarnShare)
            return null;
        if (danger.Exit is not { } exit)
            return null;
        if (danger.Level == DangerLevel.TooLate)
            return new("Brace yourself", 0, true);
        return new($"Move {Direction(exit - position, azimuth)}", Math.Max(0, danger.Slack), danger.Slack <= 0);
    }

    // as seen on the screen, because nobody has time to think about north and south
    public static string Direction(WDir way, Angle azimuth)
    {
        var onScreen = SurvivalGuard.OnScreen(way, azimuth);
        var clockwise = MathF.Atan2(onScreen.X, -onScreen.Y) * 4 / MathF.PI;
        return _directions[((int)MathF.Round(clockwise) + 8) % 8];
    }
}

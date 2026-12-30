using Dalamud.Bindings.ImGui;

namespace BossMod.UI;

// the line at the top of the window: the fight as a way with stops, the next one closest to where we are
public static class Trail
{
    public readonly record struct Stop(string Name, float Seconds, uint Color);

    public const float Horizon = 40;

    public static List<Stop> Collect(BossModule? module, AIHints hints, DateTime now)
    {
        List<Stop> stops = [];
        foreach (var damage in hints.PredictedDamage)
        {
            var seconds = (float)(damage.Activation - now).TotalSeconds;
            if (seconds is < 0 or > Horizon)
                continue;
            stops.Add(damage.Type switch
            {
                AIHints.PredictedDamageType.Tankbuster => new("Tankbuster", seconds, Theme.Danger),
                AIHints.PredictedDamageType.Shared => new("Stack", seconds, Theme.Goal),
                _ => new("Raidwide", seconds, Theme.Warning),
            });
        }

        // what the module knows about the rest of the fight
        if (module?.StateMachine is { ActiveState: { } state } machine)
        {
            var at = Math.Max(0, state.Duration - machine.TimeSinceTransition);
            for (var s = state; s != null && at <= Horizon && stops.Count < 12; s = s.NextStates is [var only] ? only : null)
            {
                if (s != state)
                    at += s.Duration;
                if (at > Horizon)
                    break;
                if (s.Name.Length > 0 && !stops.Any(known => Math.Abs(known.Seconds - at) < 1))
                    stops.Add(new(s.Name, at, ColorOf(s.EndHint)));
            }
        }
        stops.SortBy(s => s.Seconds);
        return stops;
    }

    private static uint ColorOf(StateMachine.StateHint hint)
        => hint.HasFlag(StateMachine.StateHint.Tankbuster) ? Theme.Danger
        : hint.HasFlag(StateMachine.StateHint.Raidwide) ? Theme.Warning
        : hint.HasFlag(StateMachine.StateHint.Knockback) ? Theme.Goal
        : Theme.Current.Main;

    public static void Draw(ImDrawListPtr list, Vector2 from, Vector2 to, IReadOnlyList<Stop> stops, float time)
    {
        var accent = Theme.Current;
        var length = to.X - from.X;
        list.AddLine(from, to, Theme.LineStrong, Theme.Px(3));

        // we are at the left end; the ring breathes
        var pulse = Theme.Config.Motion ? 0.5f + 0.5f * MathF.Sin(time * 3) : 0;
        list.AddCircleFilled(from, Theme.Px(9 + 3 * pulse), Theme.Fade(accent.Main, 0.25f));
        list.AddCircleFilled(from, Theme.Px(6), accent.Main);
        list.AddCircleFilled(from, Theme.Px(2.5f), Theme.Bar);

        var free = from.X + Theme.Px(18); // names must not run into each other
        foreach (var stop in stops)
        {
            // close things get more room than those far away
            var x = from.X + Theme.Px(18) + (length - Theme.Px(30)) * MathF.Sqrt(Math.Clamp(stop.Seconds / Horizon, 0, 1));
            var center = new Vector2(x, from.Y);
            list.AddCircleFilled(center, Theme.Px(5), stop.Color);
            list.AddCircleFilled(center, Theme.Px(2.5f), Theme.Bar);

            var label = stop.Seconds < 10 ? $"{stop.Name} {stop.Seconds:f1}" : $"{stop.Name} {stop.Seconds:f0}";
            var size = ImGui.CalcTextSize(label);
            var left = Math.Max(free, x - size.X * 0.5f);
            if (left > x + size.X * 0.25f || left + size.X > to.X + Theme.Px(12))
                continue;
            list.AddText(new(left, from.Y + Theme.Px(8)), stop.Color == accent.Main ? Theme.TextMuted : stop.Color, label);
            free = left + size.X + Theme.Px(14);
        }

        // the goal
        var d = Theme.Px(6);
        list.AddQuadFilled(to - new Vector2(0, d), to + new Vector2(d, 0), to + new Vector2(0, d), to - new Vector2(d, 0), Theme.Goal);
    }

    // a line that never ends, with a light running along
    public static void Logo(ImDrawListPtr list, Vector2 center, float size, float time)
    {
        const int Steps = 48;
        Vector2 at(float t)
        {
            var (sin, cos) = MathF.SinCos(t);
            var k = size / (1 + sin * sin);
            return center + new Vector2(k * cos, k * sin * cos * 1.25f);
        }
        var accent = Theme.Current;
        for (var i = 0; i < Steps; ++i)
            list.PathLineTo(at(i * MathF.Tau / Steps));
        list.PathStroke(accent.Main, ImDrawFlags.Closed, Math.Max(2, size * 0.16f));
        var head = Theme.Config.Motion ? time * 1.6f : 0.8f;
        for (var i = 5; i >= 0; --i)
            list.AddCircleFilled(at(head - i * 0.09f), size * (0.16f - i * 0.015f), Theme.Fade(Theme.Text, 1 - i * 0.17f));
    }
}

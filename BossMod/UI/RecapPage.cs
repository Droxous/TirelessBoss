using BossMod.Survival;
using Dalamud.Bindings.ImGui;

namespace BossMod.UI;

internal sealed class RecapPage(DeathRecap recap, Action<string, DateTime> watch)
{
    public void Draw()
    {
        Widgets.Heading("Death recap", "What killed you, and what would have helped. The last ten deaths since the plugin started.");
        if (recap.Deaths.Count == 0)
        {
            using var empty = Widgets.Card(Theme.Good);
            using (Theme.StrongFont())
                Widgets.CardText("You haven't died yet", Theme.Text);
            Widgets.CardText("If it happens, the last hits before it are listed here.", Theme.TextMuted);
            return;
        }

        foreach (var death in recap.Deaths)
        {
            ImGui.PushID(death.At.GetHashCode());
            Draw(death);
            ImGui.PopID();
        }
    }

    private void Draw(DeathRecap.Death death)
    {
        using var card = Widgets.Card(Theme.Danger);
        using (Theme.StrongFont())
            Widgets.CardText(DeathRecap.Headline(death), Theme.Text);
        Widgets.CardText(DeathRecap.Advice(death), Theme.TextSoft);
        Widgets.CardText($"{(death.Place.Length > 0 ? death.Place + ", " : "")}{death.At.ToLocalTime():HH:mm:ss}{(death.Overkill > 0 ? $", {death.Overkill:N0} damage more than you could take" : "")}", Theme.TextFaint);
        if (death.LastAction && death.LastActionAgo < 10)
            Widgets.CardText($"Your last action was {death.LastAction.Name()}, {death.LastActionAgo:f1} seconds before.", Theme.TextFaint);

        if (death.Clip is { } clip && Widgets.Button($"Watch the last {DeathClips.Before:f0} seconds", icon: Dalamud.Interface.FontAwesomeIcon.Play))
            watch(clip, death.At.AddSeconds(-DeathClips.Before));

        if (death.Hits.Count == 0)
            return;
        ImGui.Dummy(Theme.Px(0, 2));
        var list = ImGui.GetWindowDrawList();
        var width = Widgets.CardWidth;
        foreach (var hit in death.Hits.Skip(Math.Max(0, death.Hits.Count - 8)))
        {
            var origin = ImGui.GetCursorScreenPos();
            var height = ImGui.GetTextLineHeight() + Theme.Px(6);
            // the bar shows the health before the hit, and in red what the hit took from it
            var barLeft = origin.X + width - Theme.Px(180);
            var full = Theme.Px(180);
            var y = origin.Y + height * 0.5f;
            var before = Math.Clamp((float)hit.HPBefore / Math.Max(1, death.MaxHP), 0, 1);
            var after = Math.Clamp(((float)hit.HPBefore - hit.Amount) / Math.Max(1, death.MaxHP), 0, before);
            list.AddRectFilled(new(barLeft, y - Theme.Px(4)), new(barLeft + full, y + Theme.Px(4)), Theme.Field, Theme.Px(4));
            if (before > 0)
                list.AddRectFilled(new(barLeft, y - Theme.Px(4)), new(barLeft + full * before, y + Theme.Px(4)), Theme.Danger, Theme.Px(4));
            if (after > 0)
                list.AddRectFilled(new(barLeft, y - Theme.Px(4)), new(barLeft + full * after, y + Theme.Px(4)), Theme.Good, Theme.Px(4));

            var amount = hit.Amount.ToString("N0", System.Globalization.CultureInfo.CurrentCulture);
            var textY = origin.Y + Theme.Px(3);
            list.AddText(new(origin.X, textY), Theme.TextFaint, $"{(hit.At - death.At).TotalSeconds:f1} s");
            list.AddText(new(barLeft - Theme.Px(16) - ImGui.CalcTextSize(amount).X, textY), Theme.Text, amount);
            ImGui.PushClipRect(origin, new(barLeft - Theme.Px(90), origin.Y + height), true);
            list.AddText(new(origin.X + Theme.Px(64), textY), Theme.TextSoft, DeathRecap.Describe(hit));
            ImGui.PopClipRect();
            ImGui.Dummy(new(width, height - Theme.Px(6)));
        }
    }
}

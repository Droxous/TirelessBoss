using Dalamud.Bindings.ImGui;

namespace BossMod.UI;

internal sealed class LookPage
{
    public void Draw()
    {
        var config = Theme.Config;
        Widgets.Heading("Look", "Pick a color. The colors of the radar are in Settings, Color scheme.");
        using (Widgets.Card())
        {
            using (Theme.StrongFont())
                Widgets.CardText("Accent color", Theme.Text);
            foreach (var accent in Enum.GetValues<ThemeConfig.Accents>())
            {
                if (accent > 0)
                    ImGui.SameLine();
                DrawAccent(config, accent);
            }
        }
        using (Widgets.Card())
        {
            Widgets.SwitchRow(config, ref config.AllWindows, "All windows of the plugin", "Radar, hints and the other small windows look like this one. If this is off, they follow your Dalamud style.");
            Widgets.SwitchRow(config, ref config.Motion, "Motion", "The light on the logo and the pulse on the line at the top.");
        }
    }

    private static void DrawAccent(ThemeConfig config, ThemeConfig.Accents accent)
    {
        var size = Theme.Px(96, 64);
        var origin = ImGui.GetCursorScreenPos();
        if (ImGui.InvisibleButton(accent.ToString(), size))
        {
            config.Accent = accent;
            config.Modified.Fire();
        }
        var active = config.Accent == accent;
        var colors = Theme.AccentOf(accent);
        var list = ImGui.GetWindowDrawList();
        list.AddRectFilled(origin, origin + size, ImGui.IsItemHovered() ? Theme.FieldHovered : Theme.Field, Theme.Px(7));
        if (active)
            list.AddRect(origin, origin + size, colors.Main, Theme.Px(7), ImDrawFlags.None, Theme.Px(2));
        list.AddCircleFilled(origin + new Vector2(size.X * 0.5f, Theme.Px(22)), Theme.Px(9), colors.Main);
        var name = accent.ToString();
        var text = ImGui.CalcTextSize(name);
        list.AddText(origin + new Vector2((size.X - text.X) * 0.5f, size.Y - text.Y - Theme.Px(6)), active ? Theme.Text : Theme.TextMuted, name);
    }
}

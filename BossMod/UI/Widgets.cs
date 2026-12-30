using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace BossMod.UI;

// the controls of the main window; all of them draw themselves in the colors of the theme
public static class Widgets
{
    public static void Text(string text, uint color, bool wrap = true)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        if (wrap)
            ImGui.PushTextWrapPos(0);
        ImGui.TextUnformatted(text);
        if (wrap)
            ImGui.PopTextWrapPos();
        ImGui.PopStyleColor();
    }

    public static void Heading(string title, string description)
    {
        using (Theme.TitleFont())
            Text(title, Theme.Text);
        if (description.Length > 0)
            Text(description, Theme.TextMuted);
        ImGui.Dummy(Theme.Px(0, 4));
    }

    public static void Section(string title)
    {
        ImGui.Dummy(Theme.Px(0, 8));
        using (Theme.StrongFont())
            Text(title, Theme.TextSoft);
    }

    // there should be only one primary button on a screen
    public static bool Button(string label, bool primary = false, FontAwesomeIcon icon = FontAwesomeIcon.None, bool danger = false, float width = 0)
    {
        var accent = Theme.Current;
        var padding = Theme.Px(14);
        var text = ImGui.CalcTextSize(label, true);
        var iconSpace = icon != FontAwesomeIcon.None ? Theme.Px(24) : 0;
        var size = new Vector2(width > 0 ? width : text.X + iconSpace + 2 * padding, Theme.Px(34));
        var origin = ImGui.GetCursorScreenPos();
        var pressed = ImGui.InvisibleButton(label, size);
        var hovered = ImGui.IsItemHovered();
        var (background, foreground) = primary ? (hovered ? accent.Hovered : accent.Main, accent.Ink)
            : danger ? (hovered ? Theme.Fade(Theme.Danger, 0.3f) : Theme.Fade(Theme.Danger, 0.16f), Theme.Danger)
            : (hovered ? Theme.FieldHovered : Theme.Field, Theme.Text);
        var list = ImGui.GetWindowDrawList();
        list.AddRectFilled(origin, origin + size, background, Theme.Px(7));
        var x = origin.X + (size.X - text.X - iconSpace) * 0.5f;
        if (iconSpace > 0)
        {
            Theme.IconAt(list, icon, new(x + Theme.Px(8), origin.Y + size.Y * 0.5f), foreground);
            x += iconSpace;
        }
        list.AddText(new(x, origin.Y + (size.Y - text.Y) * 0.5f), foreground, Visible(label));
        return pressed;
    }

    private static string Visible(string label) => label.IndexOf("##", StringComparison.Ordinal) is >= 0 and var end ? label[..end] : label;

    public static bool Switch(string id, bool on, bool enabled = true)
    {
        var size = Theme.Px(40, 22);
        var origin = ImGui.GetCursorScreenPos();
        var pressed = ImGui.InvisibleButton(id, size) && enabled;
        var hovered = ImGui.IsItemHovered();
        var accent = Theme.Current;
        var list = ImGui.GetWindowDrawList();
        var track = on ? hovered ? accent.Hovered : accent.Main : hovered ? Theme.FieldHovered : Theme.LineStrong;
        list.AddRectFilled(origin, origin + size, Theme.Fade(track, enabled ? 1 : 0.4f), size.Y * 0.5f);
        var knob = origin + new Vector2(on ? size.X - size.Y * 0.5f : size.Y * 0.5f, size.Y * 0.5f);
        list.AddCircleFilled(knob, size.Y * 0.5f - Theme.Px(3), Theme.Fade(on ? accent.Ink : Theme.TextSoft, enabled ? 1 : 0.5f));
        return pressed;
    }

    // a card grows with what is drawn into it
    public readonly struct CardScope : IDisposable
    {
        private readonly Vector2 _origin;
        private readonly float _width;
        private readonly uint _stripe;

        public CardScope(uint stripe)
        {
            _stripe = stripe;
            _origin = ImGui.GetCursorScreenPos();
            _width = ImGui.GetContentRegionAvail().X;
            var list = ImGui.GetWindowDrawList();
            list.ChannelsSplit(2);
            list.ChannelsSetCurrent(1);
            ImGui.SetCursorScreenPos(_origin + Theme.Px(16, 12));
            ImGui.BeginGroup();
            ImGui.PushItemWidth(-Theme.Px(16));
        }

        public void Dispose()
        {
            ImGui.PopItemWidth();
            ImGui.EndGroup();
            var bottom = ImGui.GetItemRectMax().Y + Theme.Px(12);
            var list = ImGui.GetWindowDrawList();
            list.ChannelsSetCurrent(0);
            list.AddRectFilled(_origin, new(_origin.X + _width, bottom), Theme.Pane, Theme.Px(7));
            if (_stripe != 0)
                list.AddRectFilled(_origin, new(_origin.X + Theme.Px(4), bottom), _stripe, Theme.Px(7), ImDrawFlags.RoundCornersLeft);
            list.ChannelsMerge();
            ImGui.SetCursorScreenPos(new(_origin.X, bottom));
            ImGui.Dummy(Theme.Px(0, 4));
        }
    }

    public static CardScope Card(uint stripe = 0) => new(stripe);

    public static float CardWidth => ImGui.GetContentRegionAvail().X - Theme.Px(16);

    public static void CardText(string text, uint color)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + CardWidth);
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
        ImGui.PopStyleColor();
    }

    // name and explanation on the left, the control on the right
    private static void Row(string label, string description, float controlWidth, float controlHeight, bool enabled, Action control)
    {
        var start = ImGui.GetCursorPos();
        var width = CardWidth;
        var textWidth = width - controlWidth - Theme.Px(24);
        ImGui.BeginGroup();
        ImGui.PushTextWrapPos(start.X + textWidth);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Theme.Px(8, 2));
        using (Theme.StrongFont())
            WrappedText(label, enabled ? Theme.Text : Theme.TextFaint);
        if (description.Length > 0)
            WrappedText(description, enabled ? Theme.TextMuted : Theme.TextFaint);
        ImGui.PopStyleVar();
        ImGui.PopTextWrapPos();
        ImGui.EndGroup();
        var height = ImGui.GetItemRectSize().Y;
        ImGui.SetCursorPos(new(start.X + width - controlWidth, start.Y + Math.Max(0, (height - controlHeight) * 0.5f)));
        control();
        ImGui.SetCursorPos(new(start.X, start.Y + Math.Max(height, controlHeight) + Theme.Px(12)));
        ImGui.Dummy(default);
        ImGui.SetCursorPos(new(start.X, start.Y + Math.Max(height, controlHeight) + Theme.Px(12)));
    }

    private static void WrappedText(string text, uint color)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGui.TextUnformatted(text);
        ImGui.PopStyleColor();
    }

    public static bool SwitchRow(string label, string description, bool on, bool enabled = true)
    {
        var pressed = false;
        Row(label, description, Theme.Px(40), Theme.Px(22), enabled, () => pressed = Switch(label, on, enabled));
        return pressed;
    }

    // for settings: changes the value and tells everybody about it
    public static void SwitchRow(ConfigNode node, ref bool value, string label, string description, bool enabled = true)
    {
        if (!SwitchRow(label, description, value, enabled))
            return;
        value = !value;
        node.Modified.Fire();
    }

    public static void SliderRow(ConfigNode node, ref float value, float min, float max, string format, string label, string description, bool enabled = true)
    {
        var current = value;
        var changed = false;
        Row(label, description, Theme.Px(200), Theme.Px(28), enabled, () =>
        {
            ImGui.BeginDisabled(!enabled);
            ImGui.SetNextItemWidth(Theme.Px(200));
            changed = ImGui.SliderFloat($"##{label}", ref current, min, max, format, ImGuiSliderFlags.AlwaysClamp);
            ImGui.EndDisabled();
        });
        if (!changed)
            return;
        value = current;
        node.Modified.Fire();
    }

    public static bool Segmented(string id, string[] options, ref int selected, bool enabled = true)
    {
        var height = Theme.Px(32);
        var padding = Theme.Px(16);
        var origin = ImGui.GetCursorScreenPos();
        var widths = options.Select(o => ImGui.CalcTextSize(o).X + 2 * padding).ToArray();
        var list = ImGui.GetWindowDrawList();
        list.AddRectFilled(origin, origin + new Vector2(widths.Sum(), height), Theme.Field, Theme.Px(7));
        var changed = false;
        var x = origin.X;
        for (var i = 0; i < options.Length; ++i)
        {
            ImGui.SetCursorScreenPos(new(x, origin.Y));
            if (ImGui.InvisibleButton($"{id}-{i}", new(widths[i], height)) && enabled && selected != i)
            {
                selected = i;
                changed = true;
            }
            var hovered = ImGui.IsItemHovered() && enabled;
            var active = selected == i;
            if (active || hovered)
                list.AddRectFilled(new(x, origin.Y), new(x + widths[i], origin.Y + height), Theme.Fade(active ? Theme.Current.Main : Theme.FieldHovered, enabled ? 1 : 0.4f), Theme.Px(7));
            var text = ImGui.CalcTextSize(options[i]);
            list.AddText(new(x + padding, origin.Y + (height - text.Y) * 0.5f), active ? Theme.Current.Ink : enabled ? Theme.TextSoft : Theme.TextFaint, options[i]);
            x += widths[i];
        }
        return changed;
    }

    public static bool Chip(string label, bool active)
    {
        var padding = Theme.Px(12);
        var text = ImGui.CalcTextSize(label, true);
        var size = new Vector2(text.X + 2 * padding, Theme.Px(28));
        if (ImGui.GetContentRegionAvail().X < size.X && ImGui.GetCursorPosX() > ImGui.GetCursorStartPos().X + Theme.Px(20))
            ImGui.NewLine();
        var origin = ImGui.GetCursorScreenPos();
        var pressed = ImGui.InvisibleButton(label, size);
        var hovered = ImGui.IsItemHovered();
        var accent = Theme.Current;
        var list = ImGui.GetWindowDrawList();
        list.AddRectFilled(origin, origin + size, active ? accent.Soft : hovered ? Theme.FieldHovered : Theme.Field, size.Y * 0.5f);
        if (active)
            list.AddRect(origin, origin + size, accent.Main, size.Y * 0.5f, ImDrawFlags.None, Theme.Px(1));
        list.AddText(origin + new Vector2(padding, (size.Y - text.Y) * 0.5f), active ? accent.Main : Theme.TextSoft, Visible(label));
        return pressed;
    }

    public static void Notice(FontAwesomeIcon icon, uint color, string title, string text)
    {
        using var card = Card(color);
        Theme.Icon(icon, color);
        ImGui.SameLine();
        using (Theme.StrongFont())
            CardText(title, Theme.Text);
        CardText(text, Theme.TextMuted);
    }
}

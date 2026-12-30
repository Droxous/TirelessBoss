using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;
using System.IO;

namespace BossMod.UI;

// colors, fonts and spacing of the Tireless plugins
public static class Theme
{
    public readonly record struct Accent(uint Main, uint Hovered, uint Soft, uint Ink);

    private static uint C(uint rgb, byte alpha = 0xFF) => Color.FromRGBA((rgb << 8) | alpha).ABGR;

    public static readonly uint Page = C(0x0C121D);
    public static readonly uint Bar = C(0x101826);
    public static readonly uint Window = C(0x141D2D);
    public static readonly uint Pane = C(0x1B2639);
    public static readonly uint Field = C(0x263349);
    public static readonly uint FieldHovered = C(0x31415B);
    public static readonly uint Line = C(0x243148);
    public static readonly uint LineStrong = C(0x384964);
    public static readonly uint Text = C(0xEFF4FA);
    public static readonly uint TextSoft = C(0xCDD8E6);
    public static readonly uint TextMuted = C(0xA6B5C9);
    public static readonly uint TextFaint = C(0x8596AD);
    public static readonly uint Good = C(0x7DD98F);
    public static readonly uint Warning = C(0xF2A65A);
    public static readonly uint Danger = C(0xFF7D7A);
    public static readonly uint Goal = C(0xF7CB74);

    private static readonly Accent[] _accents =
    [
        new(C(0x4FD6C0), C(0x6FE3D0), C(0x4FD6C0, 0x26), C(0x06201C)),
        new(C(0xF7CB74), C(0xFAD88F), C(0xF7CB74, 0x26), C(0x2A1E05)),
        new(C(0x7BB8FF), C(0x9ACAFF), C(0x7BB8FF, 0x26), C(0x071A30)),
        new(C(0xF29AB8), C(0xF7B3CA), C(0xF29AB8, 0x26), C(0x2E0C19)),
    ];

    private static IFontHandle? _text;
    private static IFontHandle? _strong;
    private static IFontHandle? _title;
    private static IFontHandle? _large;

    public static ThemeConfig Config { get; } = Service.Config.Get<ThemeConfig>();
    public static Accent Current => AccentOf(Config.Accent);
    public static Accent AccentOf(ThemeConfig.Accents accent) => _accents[Math.Clamp((int)accent, 0, _accents.Length - 1)];

    public static float Scale => ImGuiHelpers.GlobalScale;
    public static Vector2 Px(float x, float y) => new Vector2(x, y) * Scale;
    public static float Px(float v) => v * Scale;

    public static void LoadFonts(IFontAtlas atlas)
    {
        DisposeFonts();
        _text = Load(atlas, "BarlowSemiCondensed-Medium.ttf", 18);
        _strong = Load(atlas, "BarlowSemiCondensed-SemiBold.ttf", 18);
        _title = Load(atlas, "BarlowSemiCondensed-SemiBold.ttf", 28);
        _large = Load(atlas, "BarlowSemiCondensed-SemiBold.ttf", 44, false); // only for our own words
    }

    public static void DisposeFonts()
    {
        _text?.Dispose();
        _strong?.Dispose();
        _title?.Dispose();
        _large?.Dispose();
        _text = _strong = _title = _large = null;
    }

    private static IFontHandle Load(IFontAtlas atlas, string file, float size, bool allLetters = true)
    {
        var data = ReadFont(file);
        return atlas.NewDelegateFontHandle(build => build.OnPreBuild(toolkit =>
        {
            var config = new SafeFontConfig { SizePx = size };
            var font = toolkit.AddFontFromMemory(data, config, file);
            if (allLetters)
            {
                // Barlow only has Latin letters; names from the game can have others
                config.MergeFont = font;
                toolkit.AddDalamudAssetFont(Dalamud.DalamudAsset.NotoSansCjkMedium, config);
                toolkit.AttachExtraGlyphsForDalamudLanguage(config);
            }
            toolkit.Font = font;
        }));
    }

    public static byte[] ReadFont(string file)
    {
        using var stream = typeof(Theme).Assembly.GetManifestResourceStream($"BossMod.UI.Fonts.{file}") ?? throw new FileNotFoundException(file);
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    private static IDisposable? Use(IFontHandle? font) => font is { Available: true } ? font.Push() : null;
    public static IDisposable? TextFont() => Use(_text);
    public static IDisposable? StrongFont() => Use(_strong);
    public static IDisposable? TitleFont() => Use(_title);
    public static IDisposable? LargeFont() => Use(_large);

    public readonly struct Scope(int colors, int styles) : IDisposable
    {
        public void Dispose()
        {
            if (colors > 0)
                ImGui.PopStyleColor(colors);
            if (styles > 0)
                ImGui.PopStyleVar(styles);
        }
    }

    // every standard control drawn inside of this scope looks like the rest of the plugin
    public static Scope Push()
    {
        var accent = Current;
        var colors = 0;
        var styles = 0;
        void color(ImGuiCol slot, uint value)
        {
            ImGui.PushStyleColor(slot, value);
            ++colors;
        }
        void style(ImGuiStyleVar slot, Vector2 value)
        {
            ImGui.PushStyleVar(slot, value * Scale);
            ++styles;
        }
        void rounding(ImGuiStyleVar slot, float value)
        {
            ImGui.PushStyleVar(slot, value * Scale);
            ++styles;
        }

        color(ImGuiCol.Text, Text);
        color(ImGuiCol.TextDisabled, TextFaint);
        color(ImGuiCol.WindowBg, Window);
        color(ImGuiCol.ChildBg, 0);
        color(ImGuiCol.PopupBg, Pane);
        color(ImGuiCol.Border, Line);
        color(ImGuiCol.BorderShadow, 0);
        color(ImGuiCol.FrameBg, Field);
        color(ImGuiCol.FrameBgHovered, FieldHovered);
        color(ImGuiCol.FrameBgActive, FieldHovered);
        color(ImGuiCol.TitleBg, Bar);
        color(ImGuiCol.TitleBgActive, Bar);
        color(ImGuiCol.TitleBgCollapsed, Bar);
        color(ImGuiCol.MenuBarBg, Bar);
        color(ImGuiCol.ScrollbarBg, 0);
        color(ImGuiCol.ScrollbarGrab, LineStrong);
        color(ImGuiCol.ScrollbarGrabHovered, TextFaint);
        color(ImGuiCol.ScrollbarGrabActive, TextFaint);
        color(ImGuiCol.CheckMark, accent.Main);
        color(ImGuiCol.SliderGrab, accent.Main);
        color(ImGuiCol.SliderGrabActive, accent.Hovered);
        color(ImGuiCol.Button, Field);
        color(ImGuiCol.ButtonHovered, FieldHovered);
        color(ImGuiCol.ButtonActive, LineStrong);
        color(ImGuiCol.Header, Pane);
        color(ImGuiCol.HeaderHovered, Field);
        color(ImGuiCol.HeaderActive, FieldHovered);
        color(ImGuiCol.Separator, Line);
        color(ImGuiCol.SeparatorHovered, accent.Main);
        color(ImGuiCol.SeparatorActive, accent.Main);
        color(ImGuiCol.ResizeGrip, Line);
        color(ImGuiCol.ResizeGripHovered, accent.Main);
        color(ImGuiCol.ResizeGripActive, accent.Main);
        color(ImGuiCol.Tab, Bar);
        color(ImGuiCol.TabHovered, FieldHovered);
        color(ImGuiCol.TabActive, Field);
        color(ImGuiCol.TabUnfocused, Bar);
        color(ImGuiCol.TabUnfocusedActive, Pane);
        color(ImGuiCol.TableHeaderBg, Pane);
        color(ImGuiCol.TableBorderStrong, LineStrong);
        color(ImGuiCol.TableBorderLight, Line);
        color(ImGuiCol.TextSelectedBg, accent.Soft);
        color(ImGuiCol.NavHighlight, accent.Main);

        rounding(ImGuiStyleVar.WindowRounding, 10);
        rounding(ImGuiStyleVar.ChildRounding, 7);
        rounding(ImGuiStyleVar.FrameRounding, 7);
        rounding(ImGuiStyleVar.PopupRounding, 7);
        rounding(ImGuiStyleVar.ScrollbarRounding, 7);
        rounding(ImGuiStyleVar.GrabRounding, 7);
        rounding(ImGuiStyleVar.TabRounding, 7);
        rounding(ImGuiStyleVar.ScrollbarSize, 12);
        style(ImGuiStyleVar.FramePadding, new(8, 4));
        style(ImGuiStyleVar.ItemSpacing, new(8, 8));
        return new(colors, styles);
    }

    // drawing helpers
    public static uint Fade(uint color, float alpha) => (color & 0x00FFFFFF) | ((uint)(Math.Clamp(alpha, 0, 1) * (color >> 24)) << 24);

    public static void Icon(FontAwesomeIcon icon, uint color)
    {
        using var _ = new IconFont(Service.UiBuilder.FontIcon);
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGui.TextUnformatted(icon.ToIconString());
        ImGui.PopStyleColor();
    }

    public static void IconAt(ImDrawListPtr list, FontAwesomeIcon icon, Vector2 center, uint color)
    {
        using var _ = new IconFont(Service.UiBuilder.FontIcon);
        var text = icon.ToIconString();
        list.AddText(center - ImGui.CalcTextSize(text) * 0.5f, color, text);
    }

    private readonly struct IconFont : IDisposable
    {
        public IconFont(ImFontPtr font) => ImGui.PushFont(font);
        public void Dispose() => ImGui.PopFont();
    }
}

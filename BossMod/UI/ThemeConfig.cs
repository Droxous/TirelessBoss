namespace BossMod.UI;

[ConfigDisplay(Name = "Look", Order = -8, Group = "General")]
public sealed class ThemeConfig : ConfigNode
{
    public enum Accents
    {
        Tireless,
        Gold,
        Sky,
        Rose
    }

    [PropertyDisplay("Accent color")]
    public Accents Accent = Accents.Tireless;

    [PropertyDisplay("Use the Tireless look for all windows of the plugin", tooltip: "If this is off, the radar, hints and other small windows follow your Dalamud style.")]
    public bool AllWindows = true;

    [PropertyDisplay("Animate the logo and the way out")]
    public bool Motion = true;
}

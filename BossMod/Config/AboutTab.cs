using BossMod.UI;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using System.Diagnostics;
using System.IO;

namespace BossMod;

public sealed class AboutTab(DirectoryInfo? replayDir)
{
    private string _lastErrorMessage = "";

    public void Draw()
    {
        Widgets.Heading("About", $"Tireless Boss, version {typeof(AboutTab).Assembly.GetName().Version?.ToString(3)}");

        using (Widgets.Card())
        {
            Title("Based on Boss Mod");
            Widgets.CardText("The boss modules, the radar, the rotations and the cooldown planner come from Boss Mod by veyn, xan and many contributors. Without their work this plugin would not exist. Please don't ask them for help with Tireless Boss.", Theme.TextMuted);
            if (Widgets.Button("Boss Mod on GitHub", icon: FontAwesomeIcon.ExternalLinkAlt))
                _lastErrorMessage = OpenLink("https://github.com/awgil/ffxiv_bossmod");
            ImGui.SameLine();
            if (Widgets.Button("Guides for rotations and plans", icon: FontAwesomeIcon.Book))
                _lastErrorMessage = OpenLink("https://github.com/awgil/ffxiv_bossmod/wiki");
        }

        using (Widgets.Card())
        {
            Title("Radar");
            Widgets.CardText("A small map of the arena with players, enemies and everything that is about to hit. It opens by itself at supported bosses, which are listed under Bosses.", Theme.TextMuted);
            Title("Rotations and plans");
            Widgets.CardText("A preset under Rotations presses the buttons of your job. For supported bosses you can also plan when to use which cooldown.", Theme.TextMuted);
            Title("Automatic movement");
            Widgets.CardText("Presets with a movement module walk for you during the whole fight. Survival works without them and only steps in when you would get hit.", Theme.TextMuted);
        }

        using (Widgets.Card())
        {
            Title("Found a problem?");
            Widgets.CardText($"A replay of the fight helps most. Turn on recording in Settings, Replays. The files are in {HideUserFolder(replayDir)} and contain the names of the players.", Theme.TextMuted);
            if (Widgets.Button("Report a problem", icon: FontAwesomeIcon.Bug))
                _lastErrorMessage = OpenLink("https://github.com/Droxous/TirelessBoss/issues");
            if (replayDir != null)
            {
                ImGui.SameLine();
                if (Widgets.Button("Open the replay folder", icon: FontAwesomeIcon.FolderOpen))
                    _lastErrorMessage = OpenDirectory(replayDir);
            }
        }

        if (_lastErrorMessage.Length > 0)
            Widgets.Text(_lastErrorMessage, Theme.Danger);
    }

    private static void Title(string text)
    {
        using (Theme.StrongFont())
            Widgets.CardText(text, Theme.Text);
    }

    private static string HideUserFolder(DirectoryInfo? dir)
    {
        var path = dir?.FullName ?? "";
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return appData.Length > 0 && path.StartsWith(appData, StringComparison.OrdinalIgnoreCase) ? "%APPDATA%" + path[appData.Length..] : path;
    }

    private string OpenLink(string link)
    {
        try
        {
            Process.Start(new ProcessStartInfo(link) { UseShellExecute = true });
            return "";
        }
        catch (Exception e)
        {
            Service.Log($"Error opening link {link}: {e}");
            return $"Failed to open link '{link}', open it manually in the browser.";
        }
    }

    private string OpenDirectory(DirectoryInfo dir)
    {
        if (!dir.Exists)
            return $"Directory '{dir}' not found.";

        try
        {
            Process.Start(new ProcessStartInfo(dir.FullName) { UseShellExecute = true });
            return "";
        }
        catch (Exception e)
        {
            Service.Log($"Error opening directory {dir}: {e}");
            return $"Failed to open folder '{dir}', open it manually.";
        }
    }
}

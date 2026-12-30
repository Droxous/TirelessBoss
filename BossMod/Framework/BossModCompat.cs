using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using System.IO;

namespace BossMod;

// Tireless Boss started as a copy of Boss Mod. This takes over the settings of an existing installation and notices when both run at once.
public static class BossModCompat
{
    private static readonly string[] Originals = ["BossMod", "BossModReborn"];

    // both plugins would press buttons and move the character, so only one of them can be on
    public static string? RunningOriginal(IDalamudPluginInterface dalamud)
        => dalamud.InstalledPlugins.FirstOrDefault(p => p.IsLoaded && Originals.Contains(p.InternalName))?.Name;

    // on the very first start, copy what Boss Mod had: settings, presets and cooldown plans; its own files are only read
    public static bool ImportOnFirstStart(FileInfo ownConfig, string ownStorage, string bossModStorage, IPluginLog? logger)
    {
        if (ownConfig.Exists || ownConfig.Directory is not { } configs)
            return false;

        try
        {
            var imported = false;
            var config = new FileInfo(Path.Join(configs.FullName, "BossMod.json"));
            if (config.Exists)
            {
                configs.Create();
                config.CopyTo(ownConfig.FullName);
                ownConfig.Refresh();
                imported = true;
            }

            var source = Path.Join(bossModStorage, "autorot");
            var target = Path.Join(ownStorage, "autorot");
            if (Directory.Exists(source) && !Directory.Exists(target))
            {
                Utils.CopyRecursive(source, target);
                imported = true;
            }
            if (imported)
                logger?.Info("Copied settings, presets and plans from Boss Mod");
            return imported;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger?.Warning(ex, "Could not copy the settings of Boss Mod, starting with the defaults");
            return false;
        }
    }
}

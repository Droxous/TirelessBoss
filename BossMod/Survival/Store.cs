using System.IO;
using System.Text.Json;

namespace BossMod.Survival;

// what the plugin remembers between sessions; a file that can't be read or written is no reason to stop
internal static class Store
{
    public static readonly JsonSerializerOptions Options = new() { WriteIndented = false };

    public static T Load<T>(FileInfo? file) where T : new()
    {
        if (file is not { Exists: true })
            return new();
        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(file.FullName), Options) ?? new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Service.Log($"[Survival] Could not read {file.Name}: {ex.Message}");
            return new();
        }
    }

    public static void Save<T>(FileInfo? file, T content)
    {
        if (file == null)
            return;
        try
        {
            file.Directory?.Create();
            // if the game crashes while writing, the old file is still there
            var unfinished = file.FullName + ".tmp";
            File.WriteAllText(unfinished, JsonSerializer.Serialize(content, Options));
            File.Move(unfinished, file.FullName, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Service.Log($"[Survival] Could not save {file.Name}: {ex.Message}");
        }
    }
}

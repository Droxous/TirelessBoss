using System.IO;
using System.IO.Compression;
using System.Text.Json;

namespace BossMod.Survival;

// packs what was learned into a line of text that can be sent to others; it only has numbers of attacks in it, nothing about players
public static class SharedKnowledge
{
    public sealed class Content
    {
        public Dictionary<uint, ShapeLearner.Record> Shapes { get; init; } = [];
        public AttackMemory.Content Attacks { get; init; } = new();
    }

    private const string Prefix = "TirelessBoss1:";
    private const int MaxCode = 2_000_000;
    private const int MaxText = 8_000_000; // a few bytes can unpack to a lot

    public static string Export(ShapeLearner shapes, AttackMemory attacks)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(new Content { Shapes = shapes.Records, Attacks = attacks.Known }, Store.Options);
        using var packed = new MemoryStream();
        using (var brotli = new BrotliStream(packed, CompressionLevel.Optimal, true))
            brotli.Write(json);
        return Prefix + Convert.ToBase64String(packed.GetBuffer(), 0, (int)packed.Length);
    }

    // returns what to tell the player
    public static string Import(string? code, ShapeLearner shapes, AttackMemory attacks)
    {
        code = code?.Trim() ?? "";
        if (!code.StartsWith(Prefix, StringComparison.Ordinal))
            return "There is no code from Tireless Boss in the clipboard.";
        if (code.Length > MaxCode || Unpack(code[Prefix.Length..]) is not { } content)
            return "The code is damaged. Copy it again, all of it.";

        var before = shapes.Count + attacks.Count;
        shapes.Merge(content.Shapes);
        attacks.Merge(content.Attacks);
        shapes.Save();
        attacks.Save();
        var added = shapes.Count + attacks.Count - before;
        return added > 0 ? $"Added {added} new entries." : "You knew all of that already.";
    }

    private static Content? Unpack(string text)
    {
        try
        {
            using var brotli = new BrotliStream(new MemoryStream(Convert.FromBase64String(text)), CompressionMode.Decompress);
            using var json = new MemoryStream();
            var buffer = new byte[65536];
            for (int read; (read = brotli.Read(buffer)) > 0;)
            {
                json.Write(buffer, 0, read);
                if (json.Length > MaxText)
                    return null;
            }
            return JsonSerializer.Deserialize<Content>(json.GetBuffer().AsSpan(0, (int)json.Length), Store.Options);
        }
        catch (Exception ex) when (ex is FormatException or IOException or InvalidDataException or InvalidOperationException or JsonException)
        {
            return null;
        }
    }
}

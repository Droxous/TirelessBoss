using System.Globalization;
using System.Text.RegularExpressions;

namespace BossMod.Survival;

public enum AfflictionKind
{
    RunsOut, // something bad happens when the time is up
    Stacks, // something bad happens when there are too many of them
    NextHit, // the next hit kills
    Confined, // leaving the area kills
    StandStill, // moving and acting hurts
    StandStillAtEnd, // moving or acting hurts when the time is up
    KeepMoving, // standing still hurts
    KeepMovingAtEnd, // standing still hurts when the time is up
    Moved, // the character walks or flies off when the time is up
    HurtsOthers, // hits everybody close by when the time is up
    Gaze, // whoever looks at the carrier when the time is up can't act any more
}

public enum Cure
{
    Unknown,
    Healed, // to full health
    Cleansed, // by Esuna
    Touch, // by stepping on, touching or passing through something
    GetHit, // by the right attack
}

// what a debuff does and how to get rid of it, in the words of the game: the description of every status says it, so this also works for fights nobody has seen yet
// Limit: how many stacks are too many, 0 if the game doesn't say; Deadly: it kills rather than hurts
public readonly partial record struct Affliction(AfflictionKind Kind, Cure Cure = Cure.Unknown, bool Deadly = false, int Limit = 0)
{
    // a few words on what to do about it
    public string Todo => Kind switch
    {
        AfflictionKind.StandStill => "stand still",
        AfflictionKind.StandStillAtEnd => "stand still at the end",
        AfflictionKind.KeepMoving => "keep moving",
        AfflictionKind.KeepMovingAtEnd => "be moving at the end",
        AfflictionKind.Moved => "watch where it sends you",
        AfflictionKind.HurtsOthers => "hits everybody near you",
        AfflictionKind.Gaze => "nobody should look at you",
        AfflictionKind.NextHit => "don't get hit",
        AfflictionKind.Confined => "don't leave the area",
        AfflictionKind.Stacks => Limit > 0 ? $"{Limit} stacks are too many" : "don't get more stacks",
        _ => Cure switch
        {
            Cure.Healed => "get healed to full",
            Cure.Cleansed => "needs Esuna",
            Cure.Touch => "find what takes it off",
            Cure.GetHit => "take the hit that removes it",
            _ => Deadly ? "get rid of it" : "ends with a hit",
        }
    };

    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string AtEnd = @"when (?:this |the )?(?:effect|status|time|timer|countdown|counter|count)?\s?(?:wears off|expires|ends|fades|runs out|reaches)";
    private const string Dead = @"(?:certain|instant) death|\bKO\b(?!')|\bdoom\b|\bperish\b|death\.";

    [GeneratedRegex(AtEnd, Options)] private static partial Regex Ends();
    [GeneratedRegex(@"KO is imminent|failure to remove this effect will result in KO|spelling doom after|death when counter|(?:perish|KO|death)\b[^.]{0,20}" + AtEnd + @"|(?:perish|KO|death) will occur when|" + AtEnd + @"[^.]*?(?:in KO|to KO)\b|before this effect expires will result in KO|cursed to die\b", Options)] private static partial Regex Kills();
    [GeneratedRegex(@"(?:a stack of|reaching|accumulating) (\d+|two|three|four|five)\b|(\d+|two|three|four|five) stacks will|(too many|maximum) stacks", Options)] private static partial Regex TooMany();
    [GeneratedRegex(@"\bKO\b|death|doom|severe|extreme|massive|zombi|mummif|petrif|deep freeze|unable|berserk|confused|hysteria|explosion", Options)] private static partial Regex Serious();
    [GeneratedRegex(Dead, Options)] private static partial Regex Deaths();
    [GeneratedRegex(@"same attack again will result in instant death|further \w+ will prove fatal|taking damage results in instant death", Options)] private static partial Regex OneMore();
    [GeneratedRegex(@"leaving the [\w ]+ results? in instant|leaving the [\w ]+ will result in instant", Options)] private static partial Regex Leaving();
    [GeneratedRegex(@"taken with every action", Options)] private static partial Regex Pyretic();
    [GeneratedRegex(@"mov(?:ement|ing) when (?:the )?effect wears off|become pyretic when", Options)] private static partial Regex PyreticSoon();
    [GeneratedRegex(@"failure to continue moving", Options)] private static partial Regex Freezing();
    [GeneratedRegex(@"freez(?:e|ing) up when", Options)] private static partial Regex FreezingSoon();
    [GeneratedRegex(@"order will be executed when|swept \w+ when|forcibly moved|fly forward when", Options)] private static partial Regex Pushed();
    [GeneratedRegex(@"petrifying (?:curse|light|attack|gaze)", Options)] private static partial Regex Petrifying();
    [GeneratedRegex(@"nearby|in proximity|surrounding area|(?:massive|spreading|expansive|intense|radiating) explosion", Options)] private static partial Regex Around();
    [GeneratedRegex(@"heavy damage|severe damage|extreme damage|explosive damage|petrification|deep freeze|hysteria|paralysis|control of (?:the )?body|succumb|panic|charmed|become possessed|you to explode|detonate|erupt", Options)] private static partial Regex Hurts();
    [GeneratedRegex(@"once fully healed|healed by an amount|at maximum HP when", Options)] private static partial Regex ByHealing();
    [GeneratedRegex(@"(?:being )?hit by (?:a )?certain|contact with [\w -]*attacks|upon taking [\w-]+ damage|taking damage from|by taking damage|exposure to", Options)] private static partial Regex ByHit();
    [GeneratedRegex(@"contact with|by touching|passing through|cleansed by", Options)] private static partial Regex ByTouch();
    [GeneratedRegex(@"remove|cleansed|dissipate|cancel|purged", Options)] private static partial Regex Removes();

    // null for everything that isn't worth a second look; text is the English description
    public static Affliction? Read(string text, bool canDispel)
    {
        if (text.Length == 0)
            return null;

        var cure = ByHealing().IsMatch(text) ? Cure.Healed
            : Removes().IsMatch(text) && ByHit().IsMatch(text) ? Cure.GetHit
            : Removes().IsMatch(text) && ByTouch().IsMatch(text) ? Cure.Touch
            : canDispel ? Cure.Cleansed
            : Cure.Unknown;

        if (Pyretic().IsMatch(text))
            return new(AfflictionKind.StandStill, cure);
        if (Freezing().IsMatch(text))
            return new(AfflictionKind.KeepMoving, cure);
        if (PyreticSoon().IsMatch(text))
            return new(AfflictionKind.StandStillAtEnd, cure);
        if (FreezingSoon().IsMatch(text))
            return new(AfflictionKind.KeepMovingAtEnd, cure);
        if (OneMore().IsMatch(text))
            return new(AfflictionKind.NextHit, cure, true);
        if (Leaving().IsMatch(text))
            return new(AfflictionKind.Confined, cure, true);
        if (TooMany().Match(text) is { Success: true } many && Serious().IsMatch(text[many.Index..]))
            return new(AfflictionKind.Stacks, cure, Deaths().IsMatch(text[many.Index..]), Number(many));
        if (Kills().IsMatch(text))
            return new(AfflictionKind.RunsOut, cure, true);
        if (Pushed().IsMatch(text))
            return new(AfflictionKind.Moved, cure);
        if (Petrifying().IsMatch(text))
            return new(AfflictionKind.Gaze, cure);
        if (!Ends().IsMatch(text))
            return null;
        if (cure is Cure.Healed or Cure.GetHit or Cure.Touch)
            return new(AfflictionKind.RunsOut, cure);
        if (Around().IsMatch(text))
            return new(AfflictionKind.HurtsOthers, cure);
        return Hurts().IsMatch(text) ? new(AfflictionKind.RunsOut, cure) : null;
    }

    private static int Number(Match many) => (many.Groups[1].Success ? many.Groups[1] : many.Groups[2]).Value.ToUpperInvariant() switch
    {
        "" => 0,
        "TWO" => 2,
        "THREE" => 3,
        "FOUR" => 4,
        "FIVE" => 5,
        var digits => int.Parse(digits, CultureInfo.InvariantCulture)
    };

    // the English sheet is part of every international client, no matter which language is selected; the Chinese and Korean ones don't have it
    private static readonly Lazy<Lumina.Excel.ExcelSheet<Lumina.Excel.Sheets.Status>?> _english = new(() =>
    {
        try
        {
            return Service.LuminaGameData?.GetExcelSheet<Lumina.Excel.Sheets.Status>(Lumina.Data.Language.English);
        }
        catch (Exception ex)
        {
            Service.Log($"[Affliction] No English texts, debuffs can't be read: {ex.Message}");
            return null;
        }
    });

    private static readonly Func<uint, Affliction?> _known = Utils.Memoize((uint id) =>
        _english.Value?.GetRowOrDefault(id) is { StatusCategory: 2 } row ? Read(row.Description.ToString(), row.CanDispel) : null);

    public static Affliction? Of(uint status) => _known(status);

    private static readonly Func<uint, bool> _vulnerability = Utils.Memoize((uint id) =>
        _english.Value?.GetRowOrDefault(id)?.Name.ToString().Contains("Vulnerability Up", StringComparison.OrdinalIgnoreCase) ?? false);

    // whoever carries one of these takes more damage than usual
    public static bool IsVulnerability(uint status) => _vulnerability(status);
}

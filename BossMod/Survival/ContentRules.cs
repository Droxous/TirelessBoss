namespace BossMod.Survival;

// how careful to be depends on what the fight does to somebody who makes a mistake
public static class ContentRules
{
    public enum Kind { Other, Dungeon, Raid, Hard, Old }

    private const int OldLevels = 10;
    private static readonly string[] _hardNames = ["(Savage)", "(Extreme)", "(Ultimate)", "(Unreal)", "Minstrel's Ballad"]; // the older ones aren't listed as high-end duties any more

    private static (uint Duty, WorldState.ContentFinderFlags Flags, int Level, Kind Kind) _last;

    public static Kind Of(WorldState ws)
    {
        var level = ws.Party.Player()?.Level ?? 0;
        if (_last.Duty != ws.CurrentCFCID || _last.Flags != ws.CurrentContentFlags || _last.Level != level)
        {
            var kind = Kind.Other;
            if (ws.CurrentCFCID != 0 && Service.LuminaRow<Lumina.Excel.Sheets.ContentFinderCondition>(ws.CurrentCFCID) is { } duty)
                kind = Of(duty.ContentType.RowId, duty.HighEndDuty, duty.Name.ToString(), duty.ClassJobLevelSync, ws.CurrentContentFlags.HasFlag(WorldState.ContentFinderFlags.Unrestricted), level);
            _last = (ws.CurrentCFCID, ws.CurrentContentFlags, level, kind);
        }
        return _last.Kind;
    }

    public static Kind Of(uint contentType, bool highEnd, string name, int syncLevel, bool unrestricted, int playerLevel)
    {
        if (unrestricted && playerLevel >= syncLevel + OldLevels)
            return Kind.Old;
        if (highEnd || _hardNames.Any(n => name.Contains(n, StringComparison.OrdinalIgnoreCase)))
            return Kind.Hard;
        return contentType switch
        {
            2 => Kind.Dungeon,
            4 or 5 or 37 => Kind.Raid,
            28 => Kind.Hard,
            _ => Kind.Other
        };
    }

    // the margin only changes if the content has a mode of its own
    public static (SurvivalConfig.GuardMode Mode, float Margin) Apply(SurvivalConfig config, Kind kind)
    {
        var mode = kind switch
        {
            Kind.Hard => config.ModeHard,
            Kind.Raid => config.ModeRaid,
            Kind.Dungeon => config.ModeDungeon,
            Kind.Old => config.ModeOld,
            _ => config.ModeOther
        };
        var margin = config.StepOutMargin;
        return mode switch
        {
            SurvivalConfig.ModeFor.Strict => (SurvivalConfig.GuardMode.Strict, margin + 0.2f),
            SurvivalConfig.ModeFor.Balanced => (SurvivalConfig.GuardMode.Balanced, margin),
            SurvivalConfig.ModeFor.Relaxed => (SurvivalConfig.GuardMode.Relaxed, Math.Max(0, margin - 0.1f)),
            _ => (config.Mode, margin)
        };
    }

    public static string Name(Kind kind) => kind switch
    {
        Kind.Hard => "savage, extreme and ultimate",
        Kind.Raid => "trials and raids",
        Kind.Dungeon => "dungeons",
        Kind.Old => "old duties without level sync",
        _ => "the open world and everything else"
    };
}

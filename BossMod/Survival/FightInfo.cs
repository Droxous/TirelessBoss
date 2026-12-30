using System.Text.Json;

namespace BossMod.Survival;

// why another plugin should wait with an action; the numbers are part of the calls and must not change
public enum HoldAnswer
{
    Go = 0,
    RootsYou = 1,
    CastTooLong = 2,
    TurnsYouBack = 3,
    BackSoon = 4,
    NoActionsAllowed = 5, // acting at all would hurt, for example Pyretic
    ForbiddenTarget = 6, // hitting this enemy would do harm
}

// what the plugin knows about the fight, for other plugins
// names and shapes follow the calls of BossmodReborn where it has the same
public sealed class FightInfo(WorldState ws, AIHints hints, SurvivalGuard guard, ActionTweaksConfig tweaks, SurvivalConfig config, JsonSerializerOptions serOptions)
{
    private readonly record struct Damage(AIHints.PredictedDamageType Type, float In, int Hits, List<ulong> Players);
    private readonly record struct Target(ulong ID, uint OID, int Priority, float AttackStrength, bool ShouldBeTanked, bool PreferProvoking, bool PreferShirking, bool ShouldBeInterrupted, bool ShouldBeStunned, bool ShouldBeDispelled,
        bool StayAtLongRange, bool Spikes, bool ForbidDOTs);
    private readonly record struct Debuff(ulong ID, float CleanseIn, float DoomIn, float NoHealingFor);

    private readonly JsonSerializerOptions _json = new(serOptions) { WriteIndented = false };

    // Level is a DangerLevel; ExpectedShare is how much of the full health the hit takes, -1 if that isn't known yet
    public (int Level, float TimeToHit, float Slack, bool Leaving, bool MovesPlayer, float ExpectedShare) Danger
        => ((int)guard.Danger.Level, guard.Danger.Level == DangerLevel.Safe ? float.MaxValue : guard.Danger.Level == DangerLevel.Unavoidable ? SecondsUntil(guard.Danger.HitAt) : guard.Danger.TimeToHit,
            guard.Danger.Slack, guard.Danger.Fleeing, guard.MovesPlayer, guard.ExpectedShare ?? -1);

    public HoldAnswer ShouldHold(uint spell, ulong targetID, float castTime)
    {
        if (ws.Party.Player() is not { } player)
            return HoldAnswer.Go;

        var action = new ActionID(ActionType.Spell, spell);
        var target = ws.Actors.Find(targetID);
        if (tweaks.AutoPyretic && hints.ImminentSpecialMode.mode.HasFlag(AIHints.SpecialMode.NoActions) && hints.ImminentSpecialMode.activation < ws.FutureTime(tweaks.PyreticThreshold + ApplicationDelay.Get(action)))
            return HoldAnswer.NoActionsAllowed;
        if (hints.FindEnemy(target)?.Priority == AIHints.Enemy.PriorityForbidden)
            return HoldAnswer.ForbiddenTarget;
        if (castTime > hints.EffectiveMaxCastTime)
            return HoldAnswer.CastTooLong;

        var def = ActionDefinitions.Instance[action] ?? new(action) { AllowedTargets = target is { IsAlly: false } ? ActionTargets.Hostile : ActionTargets.Self, Range = 25 };
        var entry = new ActionQueue.Entry(action, target, ActionQueue.Priority.Medium, float.MaxValue, 0, castTime, 0, default, null, false, false);
        return ActionGuard.Check(entry, def, player, hints, config) switch
        {
            HoldReason.None => HoldAnswer.Go,
            HoldReason.RootsYou => HoldAnswer.RootsYou,
            HoldReason.CastTooLong => HoldAnswer.CastTooLong,
            HoldReason.BackSoon => HoldAnswer.BackSoon,
            _ => HoldAnswer.TurnsYouBack,
        };
    }

    public float NextDamageIn(AIHints.PredictedDamageType? type = null)
    {
        foreach (var d in hints.PredictedDamage) // sorted by time
            if (type == null || d.Type == type)
                return SecondsUntil(d.Activation);
        return float.MaxValue;
    }

    public int NextDamageType => hints.PredictedDamage.Count > 0 ? (int)hints.PredictedDamage[0].Type : 0;

    public string PredictedDamage => JsonSerializer.Serialize(hints.PredictedDamage.Select(d => new Damage(d.Type, SecondsUntil(d.Activation), d.Hits, MemberIDs(d.Players))).ToList(), _json);

    public string Targets => JsonSerializer.Serialize(hints.PotentialTargets.Select(e => new Target(e.Actor.InstanceID, e.Actor.OID, e.Priority, e.AttackStrength, e.ShouldBeTanked, e.PreferProvoking, e.PreferShirking, e.ShouldBeInterrupted,
        e.ShouldBeStunned, e.ShouldBeDispelled, e.StayAtLongRange, e.Spikes, e.ForbidDOTs)).ToList(), _json);

    public int? TargetPriority(ulong id) => hints.PotentialTargets.FirstOrDefault(e => e.Actor.InstanceID == id)?.Priority;

    public List<ulong> CleanseTargets => [.. ws.Party.WithSlot(true).Where(m => hints.ShouldCleanse(m.Item1, out _)).Select(m => m.Item2.InstanceID)];

    // only party members with a debuff that matters for healing
    public string Debuffs
    {
        get
        {
            List<Debuff> result = [];
            foreach (var (slot, member) in ws.Party.WithSlot(true))
            {
                var cleanse = hints.ShouldCleanse(slot, out var cleanseBy);
                var doom = hints.HasDoom(slot, out var doomAt);
                var noHeal = hints.HasNoHeal(slot, out var noHealUntil);
                if (cleanse || doom || noHeal)
                    result.Add(new(member.InstanceID, SecondsUntil(cleanseBy), SecondsUntil(doomAt), noHeal ? SecondsUntil(noHealUntil) : 0));
            }
            return JsonSerializer.Serialize(result, _json);
        }
    }

    public float SpecialModeIn => hints.ImminentSpecialMode == default ? float.MaxValue : SecondsUntil(hints.ImminentSpecialMode.activation);

    // seconds until a spot gets hit: 0 if it can't be reached at all, the largest number if nothing is known to hit it
    public float PositionSafeFor(Vector3 position)
    {
        var spot = new WPos(position.X, position.Z);
        if (!hints.PathfindMapBounds.Contains(spot - hints.PathfindMapCenter))
            return 0;
        foreach (var (shape, activation, _) in hints.ForbiddenZones) // sorted by time
            if (shape.Distance(spot) <= 0)
                return SecondsUntil(activation);
        return float.MaxValue;
    }

    public bool IsRotationSafe(float radians, float withinSeconds)
        => !hints.ForbiddenDirections.Any(d => SecondsUntil(d.activation) <= withinSeconds && radians.Radians().AlmostEqual(d.center, d.halfWidth.Rad));

    public float SecondsUntil(DateTime time) => time == DateTime.MaxValue ? float.MaxValue : Math.Max(0, (float)(time - ws.CurrentTime).TotalSeconds);

    private List<ulong> MemberIDs(BitMask slots) => [.. ws.Party.WithSlot(true).IncludedInMask(slots).Select(m => m.Item2.InstanceID)];
}

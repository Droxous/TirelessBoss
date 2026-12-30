namespace BossMod.Survival;

public enum HoldReason
{
    None,
    RootsYou, // the animation keeps the character in place
    CastTooLong, // the cast doesn't finish before it is time to go
    TurnsYouBack, // the character would face the enemy again instead of running
    BackSoon, // a weak ranged attack right before the real ones reach again
}

// decides whether an action may be used while the player is in danger
// every action goes through this, no matter which job, rotation or preset it comes from
public static class ActionGuard
{
    private const float MeleeReach = 3;
    private const float FacingCone = 45; // the game doesn't turn the character if the target is within this many degrees
    private const float WorthAFiller = 1.2f; // walking back for less than this costs less than the time the weak attack takes away from a real one
    private const float WayOutCone = 75; // targets within this many degrees of the way out don't lead back

    public static HoldReason Check(in ActionQueue.Entry entry, ActionDefinition def, Actor player, AIHints hints, SurvivalConfig config)
    {
        var danger = hints.Danger;
        if (!config.GuardActions || entry.Priority >= ActionQueue.Priority.Rescue || entry.Force || entry.Manual && !config.GuardManual)
            return HoldReason.None;
        if (config.HoldFillers && !entry.Manual && hints.BackInReachIn < WorthAFiller && entry.Target is { IsAlly: false } enemy && IsFiller(def, player, enemy))
            return HoldReason.BackSoon;
        if (!danger.InDanger)
            return HoldReason.None;

        // 1. anything that keeps the character in place
        var rooted = RootTime(entry, def);
        if (rooted > 0 && (danger.Fleeing || rooted > danger.Slack))
            return HoldReason.RootsYou;
        if (entry.CastTime > 0 && entry.CastTime + rooted > Math.Max(0, danger.Slack))
            return HoldReason.CastTooLong;

        // 2. anything that turns the character around
        return TurnsBack(entry, def, player, danger, hints.GuardMode ?? config.Mode) ? HoldReason.TurnsYouBack : HoldReason.None;
    }

    // the rotations never fill in how long an attack roots, only the definition knows
    public static float RootTime(in ActionQueue.Entry entry, ActionDefinition def) => Math.Max(entry.PositionLock, def.PositionLock);

    private static bool TurnsBack(in ActionQueue.Entry entry, ActionDefinition def, Actor player, in DangerReport danger, SurvivalConfig.GuardMode mode)
    {
        if (!danger.Fleeing || !def.AllowedTargets.HasFlag(ActionTargets.Hostile) || entry.Target is not { IsAlly: false } target || target == player)
            return false;

        var toTarget = target.Position - player.Position;
        if (toTarget.LengthSq() < 0.01f)
            return false;
        var direction = Angle.FromDirection(toTarget);
        if (danger.Exit is { } exit && (exit - player.Position).LengthSq() > 0.01f && direction.AlmostEqual(Angle.FromDirection(exit - player.Position), WayOutCone.Degrees().Rad))
            return false; // the enemy is where we are going
        if (mode != SurvivalConfig.GuardMode.Strict && player.Rotation.AlmostEqual(direction, FacingCone.Degrees().Rad))
            return false; // facing it already, for example while strafing

        return mode switch
        {
            SurvivalConfig.GuardMode.Strict => true,
            SurvivalConfig.GuardMode.Relaxed => danger.Slack < 0.3f,
            // out already: as long as the character doesn't run where it faces, turning around costs nothing
            _ => danger.JustOut ? danger.TurningChangesCourse : danger.TurningChangesCourse || danger.Slack < 1 || IsFiller(def, player, target)
        };
    }

    // tanks and melee jobs out of reach of the enemy only have weak attacks left, for example Piercing Talon; they are never worth turning around for
    private static bool IsFiller(ActionDefinition def, Actor player, Actor target)
        => player.Role is Role.Tank or Role.Melee && player.DistanceToHitbox(target) > MeleeReach && def.Range > MeleeReach;
}

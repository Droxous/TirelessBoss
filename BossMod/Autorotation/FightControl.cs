using BossMod.Survival;

namespace BossMod.Autorotation;

// lets another plugin press the buttons while this one goes on moving the character and watching the mechanics
// it has to be asked for again and again, so that a plugin that crashes or is switched off never leaves the player without both
public sealed class FightControl
{
    public const float Timeout = 3; // seconds without a sign of life until the rotations here come back
    private const float LongestFrame = 0.1f; // a loading screen stops both plugins, that is no sign of a crash

    // these press skills or pick targets on their own; the other helpers only move the character or deal with FATEs
    private static readonly string[] _fightingHelpers = ["BossMod.Autorotation.MiscAI.AutoTarget", "BossMod.Autorotation.MiscAI.PassiveAggressive"];

    // one job of every role: a skill that all of them have belongs to the duty and not to a job
    private static readonly Class[] _roles = [Class.PLD, Class.WHM, Class.DRG, Class.BRD, Class.BLM];

    private float _left;

    public string? Owner { get; private set; }
    public Positional WantedPositional { get; private set; }
    public bool PositionalImminent { get; private set; }

    // the same call takes over and keeps it; false if somebody else is fighting already
    public bool TakeOver(string owner)
    {
        if (string.IsNullOrWhiteSpace(owner) || Owner != null && Owner != owner)
            return false;
        if (Owner == null)
            Service.Log($"[FightControl] {owner} fights now, rotations and defensive skills stay off");
        Owner = owner;
        _left = Timeout;
        return true;
    }

    public bool GiveBack(string owner)
    {
        if (Owner == null || Owner != owner)
            return false;
        Service.Log($"[FightControl] {owner} gave the fight back");
        Reset();
        return true;
    }

    // which side of the target the next attack of the owner wants
    public bool SetPositional(string owner, int positional, bool imminent)
    {
        if (Owner == null || Owner != owner || !Enum.IsDefined((Positional)positional))
            return false;
        WantedPositional = (Positional)positional;
        PositionalImminent = imminent;
        return true;
    }

    public void Update(float elapsed)
    {
        if (Owner == null)
            return;
        _left -= Math.Min(elapsed, LongestFrame);
        if (_left > 0)
            return;
        Service.Log($"[FightControl] No sign of {Owner} for {Timeout} seconds, going on without it");
        Reset();
    }

    // someone who plays another character in a story fight has skills that only the scripts here know
    public bool Applies(Actor? player) => Owner != null && player != null && !player.Statuses.Any(RotationModuleManager.IsTransformStatus);

    public static bool OnlyHelps(RotationModuleDefinition definition, Type type)
        => definition.RelatedBossModule != null || type.Namespace == "BossMod.Autorotation.MiscAI" && !_fightingHelpers.Contains(type.FullName);

    // the rotations also say where to stand, so without them a melee job would never walk up to the enemy
    public void AddGoal(AIHints hints, WorldState ws, Actor player, Actor? target)
    {
        if (target == null || target.IsAlly || target.IsDead)
            return;

        var positional = target.Omnidirectional || target.TargetID == player.InstanceID ? Positional.Any : WantedPositional;
        if (positional != Positional.Any)
        {
            var side = target.Rotation.ToDirection().Dot((player.Position - target.Position).Normalized());
            var correct = positional switch
            {
                Positional.Flank => MathF.Abs(side) < 0.7071067f,
                Positional.Rear => side < -0.7071068f,
                Positional.Front => side > 0.7071068f,
                _ => true
            };
            hints.RecommendedPositional = (target, positional, PositionalImminent, correct);
        }
        else if (hints.GoalZones.Count > 0)
        {
            return; // the preset knows better how close it should be
        }
        hints.GoalZones.Add(hints.GoalSingleTarget(target, positional, player, ws.Actors, SurvivalGuard.Reach(player)));
    }

    // scripts of some fights use skills of the job, but only one plugin may do that
    // skills of the duty, items, the buttons the player presses and everything that gets the player out of danger stay
    public void RemoveJobSkills(AIHints hints, Actor? player)
    {
        if (Applies(player))
            hints.ActionsToExecute.Entries.RemoveAll(e => !e.Manual && !e.Force && e.Priority < ActionQueue.Priority.Rescue && IsJobSkill(e.Action) && !EscapeTools.IsForMovement(e.Action));
    }

    public static bool IsJobSkill(ActionID action)
        => action.Type == ActionType.Spell && ActionDefinitions.Instance[action] is { } def && _roles.Any(r => !def.AllowedClasses[(int)r]);

    private void Reset()
    {
        Owner = null;
        _left = 0;
        WantedPositional = Positional.Any;
        PositionalImminent = false;
    }
}

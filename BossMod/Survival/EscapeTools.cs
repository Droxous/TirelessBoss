namespace BossMod.Survival;

// skills of every job that help when walking out of a mechanic isn't enough
public static class EscapeTools
{
    public enum Kind
    {
        Forward, // jumps the given distance where the character faces
        Backward, // jumps the given distance away from where the character faces
        Ground, // jumps to a spot on the ground
        Ally, // jumps to a party member
        Enemy, // jumps to an enemy
        AwayFromEnemy, // jumps the given distance away from an enemy next to us
    }

    public readonly record struct Tool(ActionID Action, Kind Kind, float Distance);

    public readonly record struct Use(ActionID Action, Actor? Target, Vector3 TargetPos, Angle? Facing, WPos Landing);

    private static Tool T<AID>(AID aid, Kind kind, float distance) where AID : Enum => new(ActionID.MakeSpell(aid), kind, distance);
    private static ActionID A<AID>(AID aid) where AID : Enum => ActionID.MakeSpell(aid);

    // the ones that don't cost damage or need no target come first
    public static readonly Dictionary<Class, Tool[]> Movement = new()
    {
        [Class.PLD] = [T(PLD.AID.Intervene, Kind.Enemy, 20)],
        [Class.WAR] = [T(WAR.AID.Onslaught, Kind.Enemy, 20)],
        [Class.DRK] = [T(DRK.AID.Shadowstride, Kind.Enemy, 20)],
        [Class.GNB] = [T(GNB.AID.Trajectory, Kind.Enemy, 20)],
        [Class.WHM] = [T(WHM.AID.AetherialShift, Kind.Forward, 15)],
        [Class.SGE] = [T(SGE.AID.Icarus, Kind.Ally, 25), T(SGE.AID.Icarus, Kind.Enemy, 25)],
        [Class.MNK] = [T(MNK.AID.Thunderclap, Kind.Ally, 20), T(MNK.AID.Thunderclap, Kind.Enemy, 20)],
        [Class.LNC] = [T(DRG.AID.ElusiveJump, Kind.Backward, 15)],
        [Class.DRG] = [T(DRG.AID.ElusiveJump, Kind.Backward, 15), T(DRG.AID.WingedGlide, Kind.Enemy, 20)],
        [Class.NIN] = [T(NIN.AID.Shukuchi, Kind.Ground, 20)],
        [Class.SAM] = [T(SAM.AID.HissatsuYaten, Kind.AwayFromEnemy, 10), T(SAM.AID.HissatsuGyoten, Kind.Enemy, 20)],
        [Class.RPR] = [T(RPR.AID.HellsIngress, Kind.Forward, 15), T(RPR.AID.HellsEgress, Kind.Backward, 15)],
        [Class.VPR] = [T(VPR.AID.Slither, Kind.Ally, 20), T(VPR.AID.Slither, Kind.Enemy, 20)],
        [Class.ARC] = [T(BRD.AID.RepellingShot, Kind.AwayFromEnemy, 10)],
        [Class.BRD] = [T(BRD.AID.RepellingShot, Kind.AwayFromEnemy, 10)],
        [Class.DNC] = [T(DNC.AID.EnAvant, Kind.Forward, 10)],
        [Class.BLM] = [T(BLM.AID.AetherialManipulation, Kind.Ally, 25)],
        [Class.RDM] = [T(RDM.AID.Displacement, Kind.AwayFromEnemy, 15), T(RDM.AID.CorpsACorps, Kind.Enemy, 25)],
        [Class.PCT] = [T(PCT.AID.Smudge, Kind.Forward, 15)],
    };

    // short defensive skills for hits that can't be avoided any more; invulnerabilities are left for the player to decide
    public static readonly Dictionary<Class, ActionID[]> Mitigation = new()
    {
        [Class.GLA] = [A(ClassShared.AID.Rampart)],
        [Class.PLD] = [A(PLD.AID.HolySheltron), A(PLD.AID.Sheltron), A(ClassShared.AID.Rampart)],
        [Class.MRD] = [A(ClassShared.AID.Rampart)],
        [Class.WAR] = [A(WAR.AID.Bloodwhetting), A(WAR.AID.RawIntuition), A(ClassShared.AID.Rampart)],
        [Class.DRK] = [A(DRK.AID.TheBlackestNight), A(DRK.AID.Oblation), A(ClassShared.AID.Rampart)],
        [Class.GNB] = [A(GNB.AID.HeartOfCorundum), A(GNB.AID.HeartOfStone), A(ClassShared.AID.Rampart)],
        [Class.WHM] = [A(WHM.AID.DivineBenison), A(WHM.AID.Aquaveil)],
        [Class.AST] = [A(AST.AID.CelestialIntersection)],
        [Class.SGE] = [A(SGE.AID.Haima)],
        [Class.MNK] = [A(MNK.AID.RiddleOfEarth)],
        [Class.NIN] = [A(NIN.AID.ShadeShift)],
        [Class.ROG] = [A(NIN.AID.ShadeShift)],
        [Class.SAM] = [A(SAM.AID.Tengentsu), A(SAM.AID.ThirdEye)],
        [Class.RPR] = [A(RPR.AID.ArcaneCrest)],
        [Class.BRD] = [A(BRD.AID.Troubadour)],
        [Class.MCH] = [A(MCH.AID.Tactician)],
        [Class.DNC] = [A(DNC.AID.ShieldSamba)],
        [Class.THM] = [A(BLM.AID.Manaward)],
        [Class.BLM] = [A(BLM.AID.Manaward)],
        [Class.SMN] = [A(SMN.AID.RadiantAegis)],
        [Class.ACN] = [A(SMN.AID.RadiantAegis)],
        [Class.RDM] = [A(RDM.AID.MagickBarrier)],
        [Class.PCT] = [A(PCT.AID.TemperaCoat)],
    };

    // where the tool would put us, and how to use it for that; null if it doesn't lead anywhere safe
    public static Use? Aim(Tool tool, Actor player, AIHints hints, IEnumerable<Actor> party, WPos exit, DateTime safeUntil)
    {
        bool safe(WPos landing) => DangerScanner.IsSpotSafe(hints, landing, safeUntil) && ActionPredicate.IsDashSafe(player.Position, landing, hints);

        switch (tool.Kind)
        {
            case Kind.Forward:
            case Kind.Backward:
                // start with the direct way out and turn further away from it step by step
                var ideal = Angle.FromDirection(exit - player.Position);
                for (var i = 0; i <= 24; ++i)
                {
                    var direction = ideal + ((i + 1) / 2 * (i % 2 == 0 ? 1 : -1) * 15).Degrees();
                    var landing = player.Position + tool.Distance * direction.ToDirection();
                    if (safe(landing))
                        return new(tool.Action, player, default, tool.Kind == Kind.Forward ? direction : direction + 180.Degrees(), landing);
                }
                return null;

            case Kind.Ground:
                return (exit - player.Position).Length() <= tool.Distance && safe(exit) ? new(tool.Action, null, exit.ToVec3(player.PosRot.Y), null, exit) : null;

            case Kind.Ally:
                foreach (var ally in party.Where(a => a != player && !a.IsDead && a.IsTargetable && InRange(player, a, tool.Distance)).OrderBy(a => (a.Position - player.Position).LengthSq()))
                    if (safe(ally.Position))
                        return new(tool.Action, ally, default, null, ally.Position);
                return null;

            case Kind.Enemy:
                foreach (var enemy in hints.PotentialTargets)
                {
                    if (enemy.Priority < 0 || !InRange(player, enemy.Actor, tool.Distance))
                        continue;
                    var landing = player.Position + player.DirectionTo(enemy.Actor) * Math.Max(0, player.DistanceToHitbox(enemy.Actor));
                    if (safe(landing))
                        return new(tool.Action, enemy.Actor, default, null, landing);
                }
                return null;

            case Kind.AwayFromEnemy:
                foreach (var enemy in hints.PotentialTargets)
                {
                    if (enemy.Priority < 0 || player.DistanceToHitbox(enemy.Actor) > 5 || (enemy.Actor.Position - player.Position).LengthSq() < 0.01f)
                        continue;
                    var landing = player.Position + tool.Distance * enemy.Actor.DirectionTo(player);
                    if (safe(landing))
                        return new(tool.Action, enemy.Actor, default, null, landing);
                }
                return null;

            default:
                return null;
        }
    }

    private static bool InRange(Actor player, Actor target, float range) => player.DistanceToHitbox(target) <= range;
}

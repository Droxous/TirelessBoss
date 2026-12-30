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

    // these stay with whoever moves the character
    public static bool IsForMovement(ActionID action)
        => action == A(ClassShared.AID.ArmsLength) || action == A(ClassShared.AID.Surecast) || Movement.Values.Any(tools => tools.Any(t => t.Action == action));

    public enum Size
    {
        Small, // short cooldown, fine for every hit
        Medium,
        Big, // for hits that would kill otherwise
    }

    public enum On
    {
        Self,
        Enemy, // makes the enemy weaker
        Ground, // where we stand
        Heal, // gives health back, so it only helps if some is missing
    }

    public readonly record struct Defense(ActionID Action, Size Size, On On = On.Self);

    private static Defense D<AID>(AID aid, Size size, On on = On.Self) where AID : Enum => new(ActionID.MakeSpell(aid), size, on);

    private static readonly Defense _rampart = D(ClassShared.AID.Rampart, Size.Medium);
    private static readonly Defense _reprisal = D(ClassShared.AID.Reprisal, Size.Medium);
    private static readonly Defense _feint = D(ClassShared.AID.Feint, Size.Medium, On.Enemy);
    private static readonly Defense _addle = D(ClassShared.AID.Addle, Size.Medium, On.Enemy);
    private static readonly Defense _secondWind = D(ClassShared.AID.SecondWind, Size.Medium, On.Heal);

    // for hits that can't be avoided any more; invulnerabilities are left for the player to decide
    public static readonly Dictionary<Class, Defense[]> Defenses = new()
    {
        [Class.GLA] = [D(PLD.AID.Sheltron, Size.Small), _rampart, _reprisal, D(PLD.AID.Sentinel, Size.Big)],
        [Class.PLD] = [D(PLD.AID.HolySheltron, Size.Small), D(PLD.AID.Sheltron, Size.Small), _rampart, D(PLD.AID.Bulwark, Size.Medium), _reprisal, D(PLD.AID.Guardian, Size.Big), D(PLD.AID.Sentinel, Size.Big)],
        [Class.MRD] = [_rampart, _reprisal, D(WAR.AID.Vengeance, Size.Big)],
        [Class.WAR] = [D(WAR.AID.Bloodwhetting, Size.Small), D(WAR.AID.RawIntuition, Size.Small), _rampart, _reprisal, D(WAR.AID.Damnation, Size.Big), D(WAR.AID.Vengeance, Size.Big)],
        [Class.DRK] = [D(DRK.AID.TheBlackestNight, Size.Small), D(DRK.AID.Oblation, Size.Small), _rampart, _reprisal, D(DRK.AID.ShadowedVigil, Size.Big), D(DRK.AID.ShadowWall, Size.Big)],
        [Class.GNB] = [D(GNB.AID.HeartOfCorundum, Size.Small), D(GNB.AID.HeartOfStone, Size.Small), _rampart, D(GNB.AID.Camouflage, Size.Medium), _reprisal, D(GNB.AID.GreatNebula, Size.Big), D(GNB.AID.Nebula, Size.Big)],
        [Class.WHM] = [D(WHM.AID.DivineBenison, Size.Small), D(WHM.AID.Aquaveil, Size.Small), D(WHM.AID.Temperance, Size.Big)],
        [Class.SCH] = [D(SCH.AID.Protraction, Size.Small), D(SCH.AID.SacredSoil, Size.Small, On.Ground), D(SCH.AID.FeyIllumination, Size.Medium)],
        [Class.AST] = [D(AST.AID.CelestialIntersection, Size.Small), D(AST.AID.Exaltation, Size.Small)],
        [Class.SGE] = [D(SGE.AID.Kerachole, Size.Small), D(SGE.AID.Taurochole, Size.Small), D(SGE.AID.Haima, Size.Medium), D(SGE.AID.Panhaima, Size.Big)],
        [Class.PGL] = [_feint, _secondWind],
        [Class.MNK] = [D(MNK.AID.RiddleOfEarth, Size.Small), _feint, _secondWind],
        [Class.LNC] = [_feint, _secondWind],
        [Class.DRG] = [_feint, _secondWind],
        [Class.ROG] = [D(NIN.AID.ShadeShift, Size.Medium), _feint, _secondWind],
        [Class.NIN] = [D(NIN.AID.ShadeShift, Size.Medium), _feint, _secondWind],
        [Class.SAM] = [D(SAM.AID.Tengentsu, Size.Small), D(SAM.AID.ThirdEye, Size.Small), _feint, _secondWind],
        [Class.RPR] = [D(RPR.AID.ArcaneCrest, Size.Small), _feint, _secondWind],
        [Class.VPR] = [_feint, _secondWind],
        [Class.ARC] = [_secondWind],
        [Class.BRD] = [D(BRD.AID.Troubadour, Size.Medium), _secondWind],
        [Class.MCH] = [D(MCH.AID.Tactician, Size.Medium), _secondWind],
        [Class.DNC] = [D(DNC.AID.ShieldSamba, Size.Medium), _secondWind],
        [Class.THM] = [D(BLM.AID.Manaward, Size.Medium), _addle],
        [Class.BLM] = [D(BLM.AID.Manaward, Size.Medium), _addle],
        [Class.ACN] = [D(SMN.AID.RadiantAegis, Size.Small), _addle],
        [Class.SMN] = [D(SMN.AID.RadiantAegis, Size.Small), _addle],
        [Class.RDM] = [D(RDM.AID.MagickBarrier, Size.Medium), _addle],
        [Class.PCT] = [D(PCT.AID.TemperaCoat, Size.Medium), _addle],
    };

    private const float Harmless = 0.1f; // hits below this share of the full health aren't worth a cooldown
    private const float Heavy = 0.4f;
    private const float WorthHealing = 0.75f;

    // which defenses fit a hit, best first; expected is the share of the full health it takes, null if unknown, and left is the share that is left
    public static IEnumerable<Defense> Choose(Class job, float? expected, float left)
    {
        if (!Defenses.TryGetValue(job, out var all) || expected < Harmless && expected < left * 0.9f)
            return [];
        var fitting = all.Where(d => d.On != On.Heal || left < WorthHealing);
        if (expected >= left * 0.9f)
            return fitting.OrderByDescending(d => d.Size); // it would kill
        return expected switch
        {
            null => fitting.Where(d => d.Size < Size.Big),
            >= Heavy => fitting.Where(d => d.Size < Size.Big).OrderByDescending(d => d.Size),
            _ => fitting.Where(d => d.Size == Size.Small)
        };
    }

    public static ActionID AntiKnockback(Class job) => job.GetClassCategory() is ClassCategory.Tank or ClassCategory.Melee or ClassCategory.PhysRanged ? A(ClassShared.AID.ArmsLength) : A(ClassShared.AID.Surecast);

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

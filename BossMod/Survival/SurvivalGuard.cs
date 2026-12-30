using BossMod.Autorotation;
using BossMod.Interfaces;
using BossMod.Services;

namespace BossMod.Survival;

// watches over the player: works out every frame whether the current spot gets hit, holds back what would keep the player there and helps to get out
public sealed class SurvivalGuard : IDisposable
{
    private const float FleeHorizon = 6; // walking about in an area that is hit much later isn't running away
    private const float SettleDistance = 1; // still running and this close to the edge counts as not out yet
    private const float SettleTime = 0.5f; // but only for a moment, the player may want to run along the edge
    private const float SprintSpeedup = 1.3f;
    private const float MeleeReach = 3;
    private const float RangedReach = 25;
    private const float EscapePriority = ActionQueue.Priority.Rescue; // before everything the rotations use, after a button the player hammers
    private const float KnockbackLead = 1.2f; // long enough for the server to know about it, short enough to see whether walking solves it
    private const float DefenseLead = 1.5f;
    private const float PaceReach = 1.5f;
    private const float PaceAhead = 1; // look this many yalms and seconds ahead
    private const float CureLead = 10; // enough for two tries with Esuna
    private const float HealLead = 4; // healers get the first try
    private const float SameTime = 0.45f;

    private readonly WorldState ws;
    private readonly AIHints hints;
    private readonly IMovementOverride movement;
    private readonly IAmex amex;
    private readonly AttackMemory? memory;
    private readonly FightControl? control;
    private readonly SurvivalConfig _config;
    private readonly EventSubscriptions _subscriptions;
    private readonly DangerScanner _scanner = new();
    public readonly StepOutPlanner StepOut = new();

    public DangerReport Danger { get; private set; }
    public AfflictionReport Debuff => hints.Affliction;
    public bool MovesPlayer { get; private set; }
    public bool WillMove { get; private set; } // as soon as it has to, unless the player does it
    public string LastRescue { get; private set; } = "";
    public DateTime LastRescueAt { get; private set; }
    public ContentRules.Kind Content { get; private set; }
    public float Margin { get; private set; }

    private DangerReport _previous;
    private DateTime _doNotRepeatBefore;
    private DateTime _lastInside;
    private DateTime _defendedAt;
    private float? _defendedAgainst;
    private WPos? _paceAround; // where the player stood before having to move all the time
    private WDir _pace;

    public SurvivalGuard(WorldState ws, AIHints hints, IMovementOverride movement, IAmex amex, ConfigRoot configRoot, AttackMemory? memory = null, FightControl? control = null)
    {
        this.ws = ws;
        this.hints = hints;
        this.movement = movement;
        this.amex = amex;
        this.memory = memory;
        this.control = control;
        _config = configRoot.Get<SurvivalConfig>();
        _subscriptions = new(ws.Client.ActionRequested.Subscribe(op => ActionUsed(op.Request.Action)));
    }

    public void Dispose() => _subscriptions.Dispose();

    // has to run after the rotations filled the queue and before the next action is picked
    public void Update()
    {
        MovesPlayer = WillMove = false;
        var player = ws.Party.Player();
        if (player == null || player.IsDead || ws.IsPvPArea || ws.Client.Flying)
        {
            Danger = _previous = default;
            StepOut.Reset();
            return;
        }

        Content = ContentRules.Of(ws);
        (hints.GuardMode, Margin) = ContentRules.Apply(_config, Content);
        var speed = Math.Max(1, ws.Client.MoveSpeed);
        var rtt = ws.Network.LastRTT;
        var target = ws.Actors.Find(player.TargetID) is { IsAlly: false } enemy ? enemy : hints.PriorityTargets.FirstOrDefault()?.Actor;
        var attackRange = AttackRange(player, target);
        var danger = _scanner.Scan(hints, new(player.Position, speed, ws.CurrentTime, rtt, Margin, target, attackRange));

        // the direction the character really moves in, or is about to
        var direction = hints.ForcedMovement is { } forced && forced != default ? new WDir(forced.X, forced.Z) : player.LastFrameMovement;
        var moving = movement.IsMoving() || direction.LengthSq() > 0.0001f;
        danger = MarkFleeing(danger, player, direction, moving);

        WillMove = MayMove(player);
        var walkTo = StepOut.Update(new(ws.CurrentTime, player.Position, speed, rtt, danger, movement.IsMoveRequested(), WillMove, target, attackRange, _config.StepBackIn, SideFor(player, target)), hints);
        hints.BackInReachIn = StepOut.BackIn;
        if (danger.Deadly)
            hints.GuardMode = SurvivalConfig.GuardMode.Strict;
        if (walkTo is { } destination)
        {
            var way = destination - player.Position;
            hints.ForcedMovement = way.LengthSq() > 0.01f ? way.ToVec3() : default;
            MovesPlayer = true;
            if (danger.InDanger)
                danger = danger with { Fleeing = true };
        }

        Danger = hints.Danger = danger;
        if (!MovesPlayer)
            KeepMoving(player, target, attackRange);
        if (danger.InDanger)
            Protect(player, speed);
        else if (danger is { Level: DangerLevel.Unavoidable, Lingering: false, IsCure: false } && danger.HitAt < ws.FutureTime(DefenseLead))
            Defend(player, ExpectedShare);
        AnswerLethal(player);
        CureMyself(player);
        ResistKnockback(player);
        _previous = danger;
    }

    // the side of the target that the next attack wants, if walking there makes a difference
    private Positional SideFor(Actor player, Actor? target)
    {
        var (wanted, side, _, _) = hints.RecommendedPositional;
        if (!_config.ReturnToSide || target == null || wanted != target || target.Omnidirectional || target.TargetID == player.InstanceID || player.FindStatus(ClassShared.SID.TrueNorth) != null)
            return Positional.Any;
        return side;
    }

    // how much of the full health the coming hit takes, if it was seen before
    public float? ExpectedShare
    {
        get
        {
            if (memory == null || Danger.IsCure || Danger.Level == DangerLevel.Safe || ws.Party.Player() is not { } player)
                return null;
            var tank = player.Role == Role.Tank;
            if (ws.Actors.Find(Danger.Source)?.CastInfo is { } cast)
                return memory.ExpectedShare(cast.Action.ID, tank);
            if (Danger.Source != 0)
                return null;
            // modules don't say who it is, but the cast ends when the area goes off
            float? worst = null;
            foreach (var enemy in ws.Actors)
                if (!enemy.IsAlly && enemy.CastInfo is { } other && other.IsSpell() && Math.Abs((ws.FutureTime(other.RemainingTime) - Danger.HitAt).TotalSeconds) < SameTime
                    && memory.ExpectedShare(other.Action.ID, tank) is { } share && !(share < worst))
                    worst = share;
            return worst;
        }
    }

    // debuffs like Freezing Up: a few steps back and forth where nothing hits
    private void KeepMoving(Actor player, Actor? target, float attackRange)
    {
        var (mode, activation) = hints.ImminentSpecialMode;
        if (!_config.KeepMoving || !WillMove || !mode.HasFlag(AIHints.SpecialMode.MustMove) || activation > ws.FutureTime(0.3f))
        {
            _paceAround = null;
            return;
        }
        if (movement.IsMoveRequested())
        {
            _paceAround = null;
            return;
        }
        var around = _paceAround ??= player.Position;
        if (_pace == default || !fits(_pace, true))
        {
            _pace = default;
            var back = (around - player.Position).LengthSq() > 0.1f ? Angle.FromDirection(around - player.Position) : player.Rotation + 180.Degrees();
            // freezing is worse than being out of reach, but not worse than walking into something
            for (var i = 0; i < 24 && _pace == default; ++i)
                if ((back + ((i % 12 + 1) / 2 * (i % 2 == 0 ? 1 : -1) * 30).Degrees()).ToDirection() is var way && fits(way, i < 12))
                    _pace = way;
            if (_pace == default)
                return;
        }
        hints.ForcedMovement = _pace.ToVec3();
        MovesPlayer = true;

        bool fits(WDir way, bool stayClose)
        {
            var next = player.Position + PaceAhead * way;
            var before = (player.Position - around).LengthSq();
            var after = (next - around).LengthSq();
            return DangerScanner.IsSpotSafe(hints, next, ws.FutureTime(PaceAhead)) && (!stayClose || (after < PaceReach * PaceReach || after < before)
                && (target == null || (next - target.Position).Length() is var distance && (distance < attackRange || distance < (player.Position - target.Position).Length())));
        }
    }

    // attacks that would kill: stop them, or take them with everything there is
    private void AnswerLethal(Actor player)
    {
        foreach (var hit in hints.LethalHits)
        {
            if (hit.Interruptible && _config.InterruptLethal && control?.Applies(player) != true && ws.Actors.Find(hit.Source) is { } caster && Interrupt(player.Class) is { } interrupt
                && Ready(interrupt, player) && InRange(interrupt, player, caster) && !Danger.TurningChangesCourse)
            {
                Push(interrupt, caster, default, null, interrupt.Name());
                return;
            }
            if (!hit.Enrage && (hit.AtPlayer || hit.Everybody && !Danger.InDanger) && hit.At > ws.CurrentTime && hit.At < ws.FutureTime(DefenseLead))
            {
                Defend(player, memory?.ExpectedShare(hit.Action.ID, player.Role == Role.Tank));
                return;
            }
        }
    }

    private static ActionID? Interrupt(Class job) => job.GetClassCategory() switch
    {
        ClassCategory.Tank => ActionID.MakeSpell(ClassShared.AID.Interject),
        ClassCategory.PhysRanged => ActionID.MakeSpell(ClassShared.AID.HeadGraze),
        _ => null
    };

    private void CureMyself(Actor player)
    {
        var debuff = hints.Affliction;
        if (!_config.CureMyself || !debuff.What.Deadly || debuff.What.Kind != AfflictionKind.RunsOut || debuff.ComingOff || control?.Applies(player) == true)
            return;
        var left = (debuff.EndsAt - ws.CurrentTime).TotalSeconds;
        if (debuff.What.Cure == Cure.Cleansed && left < CureLead)
        {
            var cleanse = player.Class.CanEsuna() ? ActionID.MakeSpell(ClassShared.AID.Esuna) : player.Class == Class.BRD ? ActionID.MakeSpell(BRD.AID.WardensPaean) : default;
            if (cleanse != default && Ready(cleanse, player))
                Push(cleanse, player, default, null, cleanse.Name());
        }
        else if (debuff.What.Cure == Cure.Healed && left < HealLead && player.HPMP.CurHP < player.HPMP.MaxHP)
        {
            foreach (var heal in (ReadOnlySpan<ActionID>)[ActionID.MakeSpell(WHM.AID.Benediction), ActionID.MakeSpell(ClassShared.AID.SecondWind)])
            {
                if (ActionDefinitions.Instance[heal]?.AllowedClasses[(int)player.Class] != true || !Ready(heal, player))
                    continue;
                Push(heal, player, default, null, heal.Name());
                return;
            }
        }
    }

    private DangerReport MarkFleeing(in DangerReport danger, Actor player, WDir direction, bool moving)
    {
        // when keys move the character relative to where it faces, turning it to the enemy sends it back in
        var turning = movement.TurningChangesCourse;
        if (danger.InDanger)
        {
            _lastInside = ws.CurrentTime;
            var outwards = danger.Exit is not { } exit || direction.LengthSq() < 0.0001f || direction.Dot(exit - player.Position) > 0;
            return danger with
            {
                Fleeing = moving && (outwards || danger.Level != DangerLevel.Watch) && danger.TimeToHit < FleeHorizon,
                TurningChangesCourse = turning,
            };
        }

        // just past the edge and still running: the server sees us a bit behind, and turning around now would lead straight back
        if (moving && _previous.Fleeing && _previous.Exit != null && _lastInside.AddSeconds(SettleTime) > ws.CurrentTime && CloseToSameZone(player.Position))
            return _previous with { Level = DangerLevel.Watch, Slack = 0, Fleeing = true, JustOut = true, TurningChangesCourse = turning };

        return danger;
    }

    private bool CloseToSameZone(WPos position)
    {
        foreach (var (shape, activation, source) in hints.ForbiddenZones)
            if (source == _previous.Source && Math.Abs((activation - _previous.HitAt).TotalSeconds) < 0.5 && shape.Distance(position) < SettleDistance)
                return true;
        return false;
    }

    private bool MayMove(Actor player)
    {
        if (!_config.StepOut || movement.FollowPathActive() || !player.InCombat || player.MountId != 0 || hints.ForcedMovement != null || player.PendingKnockbacks.Count > 0)
            return false;
        // some debuffs kill whoever leaves, and only a module can know how far that is
        if (hints.Affliction is { What.Kind: AfflictionKind.Confined, KnownToModule: false })
            return false;
        var (mode, activation) = hints.ImminentSpecialMode;
        return !mode.HasFlag(AIHints.SpecialMode.NoMovement) && !mode.HasFlag(AIHints.SpecialMode.Misdirection) || activation > ws.FutureTime(1);
    }

    private void Protect(Actor player, float speed)
    {
        if (_config.GuardActions)
        {
            if (_config.HoldTarget && Danger.Fleeing && hints.ForcedTarget is { IsAlly: false })
                hints.ForcedTarget = null;

            // a cast that ends in time may finish, the last half second can be spent walking
            if (_config.InterruptCasts && player.CastInfo is { EventHappened: false } cast && Danger.Level is DangerLevel.Leave or DangerLevel.TooLate && Danger.Slack < cast.RemainingTime - 0.5f)
                hints.WantCancelCast = true;
        }

        // if the player stands still on purpose and nothing moves them, spending cooldowns to get out would be wrong
        if (!Danger.Lingering && Danger.Fleeing && Danger.Slack < 0)
            Rescue(player, speed);
    }

    private void Rescue(Actor player, float speed)
    {
        if (ws.CurrentTime < _doNotRepeatBefore)
            return;

        var walk = Danger.ExitDistance / speed;
        var sprinting = player.FindStatus(ClassShared.SID.Sprint) != null;
        if (_config.UseSprint && !sprinting && Danger.ExitDistance > 2 && Ready(ActionDefinitions.IDSprint, player))
        {
            Push(ActionDefinitions.IDSprint, player, default, null, "Sprint");
            if (Danger.TimeToHit >= walk / SprintSpeedup)
                return; // that is enough
        }

        // the server delay is counted generously, so walking still works out most of the time; from here on it really doesn't
        if (Danger.Level != DangerLevel.TooLate)
            return;

        if (_config.UseDashes && Danger.Exit is { } exit && EscapeTools.Movement.TryGetValue(player.Class, out var tools))
        {
            var party = ws.Party.WithoutSlot().Where(a => a.Position != player.Position);
            foreach (var tool in tools)
            {
                if (!Ready(tool.Action, player) || EscapeTools.Aim(tool, player, hints, party, exit, Danger.HitAt.AddSeconds(0.5f)) is not { } use)
                    continue;
                Push(use.Action, use.Target, use.TargetPos, use.Facing, use.Action.Name());
                return;
            }
        }

        Defend(player, ExpectedShare);
    }

    private void Defend(Actor player, float? expected)
    {
        if (!_config.UseMitigation || ws.CurrentTime < _doNotRepeatBefore || control?.Applies(player) == true)
            return; // whoever fights also takes care of defensive skills

        var left = (float)(player.HPMP.CurHP + player.HPMP.Shield) / Math.Max(1, player.HPMP.MaxHP);
        foreach (var defense in EscapeTools.Choose(player.Class, expected, left))
        {
            if (!Ready(defense.Action, player))
                continue;
            _defendedAt = ws.CurrentTime;
            _defendedAgainst = expected;
            switch (defense.On)
            {
                case EscapeTools.On.Enemy:
                    // turning around must not lead back in
                    if (Danger.TurningChangesCourse || hints.PotentialTargets.FirstOrDefault(e => e.Priority >= 0 && InRange(defense.Action, player, e.Actor))?.Actor is not { } enemy)
                        continue;
                    Push(defense.Action, enemy, default, null, defense.Action.Name());
                    return;
                case EscapeTools.On.Ground:
                    Push(defense.Action, null, player.PosRot.XYZ(), null, defense.Action.Name());
                    return;
                default:
                    Push(defense.Action, player, default, null, defense.Action.Name());
                    return;
            }
        }
    }

    // walking comes first: only if we still stand wrong right before it happens
    private void ResistKnockback(Actor player)
    {
        if (!_config.UseAntiKnockback || !player.InCombat || player.PendingKnockbacks.Count > 0)
            return;
        foreach (var (activation, isUnsafe) in hints.Knockbacks)
        {
            if (!isUnsafe || activation < ws.CurrentTime || activation > ws.FutureTime(KnockbackLead))
                continue;
            var action = EscapeTools.AntiKnockback(player.Class);
            if (!IsImmune(player) && Ready(action, player))
                Push(action, player, default, null, action.Name());
            return;
        }
    }

    public static bool IsImmune(Actor player)
        => player.FindStatus(ClassShared.SID.Surecast) != null || player.FindStatus(WAR.SID.ArmsLength) != null || player.FindStatus(WAR.SID.InnerStrength) != null;

    private static bool InRange(ActionID action, Actor player, Actor target)
        => ActionDefinitions.Instance[action] is { } def && player.DistanceToHitbox(target) <= def.Range;

    private bool Ready(ActionID action, Actor player)
        => ActionDefinitions.Instance[action] is { } def && def.IsUnlocked(ws, player) && def.ReadyIn(ws.Client.Cooldowns, ws.Client.DutyActions) <= amex.EffectiveAnimationLock;

    private void Push(ActionID action, Actor? target, Vector3 position, Angle? facing, string name)
    {
        var (mode, activation) = hints.ImminentSpecialMode;
        if (mode.HasFlag(AIHints.SpecialMode.NoActions) && activation < ws.FutureTime(1))
            return; // that would be worse than the hit
        hints.ActionsToExecute.Push(action, target, EscapePriority, targetPos: position, facingAngle: facing);
        if (amex.EffectiveAnimationLock <= 0)
        {
            LastRescue = name;
            LastRescueAt = ws.CurrentTime;
        }
    }

    // one emergency shouldn't use up everything at once
    private void ActionUsed(ActionID action)
    {
        var defended = _defendedAt.AddSeconds(1) > ws.CurrentTime;
        if (action != ActionDefinitions.IDSprint && (Danger.Level is DangerLevel.TooLate or DangerLevel.Unavoidable || defended) && LastRescueAt.AddSeconds(1) > ws.CurrentTime)
            _doNotRepeatBefore = ws.FutureTime((defended ? _defendedAgainst : ExpectedShare) is { } share && ws.Party.Player() is { } player && share * player.HPMP.MaxHP >= player.HPMP.CurHP ? 0.6f : 1.5f); // a deadly hit needs all we have
    }

    // up is where the camera looks, the same way the radar turns
    public static Vector2 OnScreen(WDir direction, Angle cameraAzimuth)
    {
        var towards = Angle.FromDirection(direction) - cameraAzimuth;
        return new(towards.Sin(), towards.Cos());
    }

    public static float AttackRange(Actor player, Actor? target)
        => target == null ? 0 : player.HitboxRadius + target.HitboxRadius + Reach(player);

    public static float Reach(Actor player) => player.Role is Role.Tank or Role.Melee ? MeleeReach : RangedReach;
}

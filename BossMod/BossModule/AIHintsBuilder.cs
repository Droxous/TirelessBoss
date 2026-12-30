using BossMod.Data;
using BossMod.Survival;

namespace BossMod;

// utility that recalculates ai hints based on different data sources (eg active bossmodule, etc)
// when there is no active bossmodule (eg in outdoor or on trash), we try to guess things based on world state (eg actor casts)
public sealed class AIHintsBuilder : IDisposable
{
    public const float RaidwideSize = 30;
    public const float MaxError = 2000f / 65535f; // TODO: this should really be handled by the rasterization itself...

    private readonly SmartRotationConfig _gazeConfig = Service.Config.Get<SmartRotationConfig>();
    private readonly AIHintsConfig _hintConfig = Service.Config.Get<AIHintsConfig>();

    public readonly Pathfinding.ObstacleMapManager Obstacles;
    private readonly WorldState _ws;
    private readonly BossModuleManager _bmm;
    private readonly ZoneModuleManager _zmm;
    private readonly EventSubscriptions _subscriptions;
    private readonly Dictionary<ulong, (Actor Caster, Actor? Target, AOEShape Shape, bool IsCharge, bool IsLyingAboutTarget)> _activeAOEs = [];
    private readonly HashSet<ulong> _telegraphed = []; // casters whose attack shows an indicator on the ground
    private readonly Dictionary<ulong, (Actor Caster, float Range, DateTime FinishAt)> _activeRaidwides = [];
    private readonly Dictionary<ulong, (ActionID Action, ShapeLearner.Kind Kind, WPos Origin, Angle Rotation, float Range)> _studied = []; // casts with a shape that isn't known for sure
    private readonly List<(ulong Target, Knowledge.Marker Marker, DateTime Activation)> _markers = [];
    private readonly StepPredictor _steps = new();
    private readonly ShapeLearner _learner;
    private readonly AttackMemory _memory;
    private readonly Dictionary<ulong, (Actor Caster, AttackMemory.Push Push, AOEShape? Shape, bool SingleTarget)> _activePushes = [];
    private readonly SurvivalConfig _survival = Service.Config.Get<SurvivalConfig>();
    private readonly Dictionary<ulong, (Actor Caster, Actor? Target, AOEShape Shape)> _activeGazes = [];
    private ArenaBoundsCircle? _activeFateBounds;
    private bool AvoidGazes => _gazeConfig.Enabled2 && _gazeConfig.AvoidGazes;

    private float ConeFallback => Math.Clamp(_hintConfig.ConeFallbackAngle, 1, 180);

    // invincibility statuses
    // `f` refers to the Flags column, only specified if nonzero
    // `mod` refers to the ParamModifier column
    // `???` means the status appears to have no attributes that distinguish it from other buffs unrelated to invincibility (this is why the list is incomplete, the majority of these have no useful data)
    // invincibility can also be purely serverside, e.g. garuda normal
    public static readonly uint[] InvincibleStatuses =
    [
        151, // stoneskin f=12
        325, // invincibility ???
        328, // heart of the mountain ???
        385,
        394, // invincibility f=1
        469, // high and mighty ???
        529, // invincibility ???
        592, // ring of fire mod=100
        656,
        671,
        775,
        776,
        895,
        969,
        981,
        1240,
        1302,
        1303,
        1567,
        1570,
        1697,
        1829,
        1936,
        2413,
        2654,
        3012,
        3039,
        3052,
        3054,
        4410,
        4175
    ];

    // everything called "HP Recovery Down"
    public static readonly uint[] NoHealStatuses = [
        2852,
        2977,
        2978,
        3967,
    ];

    public AIHintsBuilder(WorldState ws, BossModuleManager bmm, ZoneModuleManager zmm, Pathfinding.ObstacleMapManager obstacles, ShapeLearner? learner = null, AttackMemory? memory = null)
    {
        _ws = ws;
        _bmm = bmm;
        _zmm = zmm;
        Obstacles = obstacles;
        _learner = learner ?? new();
        _memory = memory ?? new();
        _subscriptions = new
        (
            ws.Actors.CastStarted.Subscribe(OnCastStarted),
            ws.Actors.CastFinished.Subscribe(OnCastFinished),
            ws.Actors.CastEvent.Subscribe(OnCastEvent),
            ws.Actors.IconAppeared.Subscribe(OnIconAppeared),
            ws.CurrentZoneChanged.Subscribe(_ => ForgetFight()),
            ws.Client.ActiveFateChanged.Subscribe(_ => _activeFateBounds = null)
        );
    }

    public void Dispose()
    {
        _subscriptions.Dispose();
        _learner.Save();
        _memory.Save();
    }

    private void ForgetFight()
    {
        _steps.Clear();
        _markers.Clear();
        _studied.Clear();
        _activeRaidwides.Clear();
        _activePushes.Clear();
        _learner.Save();
        _memory.Save();
    }

    private BossModule? _failedModule; // write its error to the log only once

    public void Update(AIHints hints, int playerSlot, bool moveImminent)
    {
        var player = _ws.Party[playerSlot];

        hints.Clear();
        if (moveImminent || player?.PendingKnockbacks.Count > 0)
            hints.MaxCastTime = 0;
        if (player != null)
        {
            var playerAssignment = Service.Config.Get<PartyRolesConfig>()[_ws.Party.Members[playerSlot].ContentId];
            var activeModule = _bmm.DrawnModule?.StateMachine.ActivePhase != null ? _bmm.DrawnModule : null;
            var outOfCombatPriority = activeModule?.ShouldPrioritizeAllEnemies == true ? 0 : AIHints.Enemy.PriorityUndesirable;
            FillEnemies(hints, playerAssignment == PartyRolesConfig.Assignment.MT || playerAssignment == PartyRolesConfig.Assignment.OT && !_ws.Party.WithoutSlot().Any(p => p != player && p.Role == Role.Tank), outOfCombatPriority);
            if (activeModule != null)
            {
                if (activeModule.Components.Count == 0)
                    CalculateAutoHints(hints, player, false);
                else if (_survival.AvoidUnknownCasts)
                    AddUnknownCasts(hints, player, activeModule);
                try
                {
                    activeModule.CalculateAIHints(playerSlot, player, playerAssignment, hints, Obstacles);
                    foreach (var component in activeModule.Components)
                        if (component is Components.Knockback knockback)
                            hints.Knockbacks.AddRange(knockback.Threats(playerSlot, player));
                }
                catch (Exception ex)
                {
                    // what was found until then still counts; without this the rotation and everything that protects the player would stop as well
                    if (_failedModule != activeModule)
                        Service.Log($"[AIHints] {activeModule.GetType()} failed: {ex}");
                    _failedModule = activeModule;
                }
            }
            else
            {
                CalculateAutoHints(hints, player, true);
                _zmm.ActiveModule?.CalculateAIHints(playerSlot, player, hints);
            }
        }
        hints.Normalize();
    }

    // fill list of potential targets from world state
    private void FillEnemies(AIHints hints, bool playerIsDefaultTank, int priorityPassive = AIHints.Enemy.PriorityUndesirable)
    {
        var allowedFateID = Utils.IsPlayerSyncedToFate(_ws) ? _ws.Client.ActiveFate.ID : 0;
        foreach (var actor in _ws.Actors.Where(a => IsTargetable(a) && !a.IsAlly && !a.IsDead))
        {
            var index = actor.CharacterSpawnIndex;
            if (index < 0 || index >= hints.Enemies.Length)
                continue;

            // determine default priority for the enemy
            var (priority, reason) = actor.FateID > 0 && actor.FateID != allowedFateID ? (AIHints.Enemy.PriorityInvincible, $"fate {actor.FateID} != {allowedFateID}") // fate mob in fate we are NOT a part of can't be damaged at all
                : actor.Visibility == Visibility.Blocked ? (AIHints.Enemy.PriorityInvincible, "los failed") // blocked by terrain
                : actor.PendingDead ? (AIHints.Enemy.PriorityPointless, "dying") // this mob is about to be dead, any attacks will likely ghost
                : actor.AggroPlayer ? (0, "aggro table") // enemies in our enmity list can be attacked, regardless of who they are targeting (since they are keeping us in combat)
                : actor.InCombat && _ws.Party.FindSlot(actor.TargetID) >= 0 ? (0, "attacking party") // we generally want to assist our party members (note that it includes allied npcs in duties)
                : (priorityPassive, "passive"); // this enemy is either not pulled yet or fighting someone we don't care about - try not to aggro it by default

            var enemy = hints.Enemies[index] = new(actor, priority, playerIsDefaultTank, reason);

            // maybe unnecessary?
            if (actor.FateID > 0 && actor.FateID == allowedFateID && !Utils.IsBossFate(actor.FateID))
                enemy.ForbidDOTs = true;

            if (actor.Type == ActorType.Part)
                enemy.CanMove = false;

            if (EnemyBehavior.TryGet(actor.OID, out var beh))
            {
                enemy.TankDistance = beh.TankDistance;
                enemy.CanMove = beh.CanMove;
            }

            hints.PotentialTargets.Add(enemy);
        }
    }

    private bool IsTargetable(Actor a) => a.IsTargetable; //|| a.Statuses.Any(s => s.ID is 676 or 1621 or 3997);

    private void CalculateAutoHints(AIHints hints, Actor player, bool setBounds)
    {
        if (setBounds)
        {
            var inFate = Utils.IsPlayerSyncedToFate(_ws);
            var center = inFate ? _ws.Client.ActiveFate.Center : player.PosRot.XYZ();
            var (e, bitmap) = Obstacles.Find(center);
            var resolution = bitmap?.PixelSize ?? 0.5f;
            if (inFate)
            {
                hints.PathfindMapCenter = new(_ws.Client.ActiveFate.Center.XZ());
                hints.PathfindMapBounds = (_activeFateBounds ??= new ArenaBoundsCircle(_ws.Client.ActiveFate.Radius, resolution));
                if (e != null && bitmap != null)
                {
                    var originCell = (hints.PathfindMapCenter - e.Origin) / resolution;
                    var originX = (int)originCell.X;
                    var originZ = (int)originCell.Z;
                    var halfSize = (int)(_ws.Client.ActiveFate.Radius / resolution);
                    hints.PathfindMapObstacles = new(bitmap, new(originX - halfSize, originZ - halfSize, originX + halfSize, originZ + halfSize));
                }
            }
            else if (e != null && bitmap != null)
            {
                var originCell = (player.Position - e.Origin) / resolution;
                var originX = (int)originCell.X;
                var originZ = (int)originCell.Z;
                // if player is too close to the border, adjust origin
                originX = Math.Min(originX, bitmap.Width - e.ViewWidth);
                originZ = Math.Min(originZ, bitmap.Height - e.ViewHeight);
                originX = Math.Max(originX, e.ViewWidth);
                originZ = Math.Max(originZ, e.ViewHeight);
                // TODO: consider quantizing even more, to reduce jittering when player moves?..
                hints.PathfindMapCenter = e.Origin + resolution * new WDir(originX, originZ);
                hints.PathfindMapBounds = new ArenaBoundsRect(e.ViewWidth * resolution, e.ViewHeight * resolution, MapResolution: resolution); // note: we don't bother caching these bounds, they are very lightweight
                hints.PathfindMapObstacles = new(bitmap, new(originX - e.ViewWidth, originZ - e.ViewHeight, originX + e.ViewWidth, originZ + e.ViewHeight));
            }
            else
            {
                hints.PathfindMapCenter = player.Position.Rounded(5);
                // try to keep player near grid center
                var playerOffset = player.Position - hints.PathfindMapCenter;
                if (playerOffset.X < -1.25f)
                    hints.PathfindMapCenter.X -= 2.5f;
                else if (playerOffset.X > 1.25f)
                    hints.PathfindMapCenter.X += 2.5f;
                if (playerOffset.Z < -1.25f)
                    hints.PathfindMapCenter.Z -= 2.5f;
                else if (playerOffset.Z > 1.25f)
                    hints.PathfindMapCenter.Z += 2.5f;
                // keep default bounds
            }
        }

        foreach (var caster in _activeAOEs.Keys)
            AddCast(hints, player, caster);

        if (_survival.PredictSteps)
            foreach (var next in _steps.Predict(_ws.CurrentTime))
                hints.AddForbiddenZone(next.Shape, next.Origin, next.Rotation, next.Activation);

        if (_survival.ReadMarkers)
            AddMarkers(hints, player);

        AddPushes(hints, player);

        if (_activeRaidwides.Count > 0)
        {
            var everyone = BitMask.Build([.. _ws.Party.WithSlot(excludeAlliance: true).Select(member => member.Item1)]);
            foreach (var (caster, range, finishAt) in _activeRaidwides.Values)
                if (player.Position.InCircle(caster.Position, range))
                    hints.AddPredictedDamage(everyone, finishAt);
        }

        foreach (var gaze in _activeGazes.Values)
        {
            var target = gaze.Target?.Position ?? gaze.Caster.CastInfo!.LocXZ;
            var rot = gaze.Caster.CastInfo!.Rotation;
            var finishAt = _ws.FutureTime(gaze.Caster.CastInfo.RemainingTime);
            if (gaze.Shape.Check(player.Position, target, rot))
                hints.ForbiddenDirections.Add((Angle.FromDirection(target - player.Position), 45.Degrees(), finishAt));
        }

        foreach (var (slot, ally) in _ws.Party.WithSlot())
        {
            if (ally.IsDead || !ally.IsTargetable)
                continue;

            var dispel = ally.PendingDispels.Count > 0;
            var bene = ally.PendingHPRaw >= ally.HPMP.MaxHP;

            foreach (var s in ally.Statuses)
            {
                if (!dispel && Utils.StatusIsRemovable(s.ID))
                    hints.SetCleanseDeadline(slot, s.ExpireAt);

                if (NoHealStatuses.Contains(s.ID))
                    hints.SetNoHealDuration(slot, s.ExpireAt);

                if (!bene && s.ID == 1769)
                    hints.SetDoomDeadline(slot, s.ExpireAt);
            }
        }
    }

    private void AddCast(AIHints hints, Actor player, ulong caster)
    {
        var aoe = _activeAOEs[caster];
        if (aoe.Caster.IsAlly || aoe.Caster.CastInfo is not { } cast)
            return;

        if (cast.TargetID == player.InstanceID && !aoe.IsLyingAboutTarget)
            return;

        var targetPos = cast.LocXZ;
        if (!aoe.IsLyingAboutTarget && aoe.Target is { } tar && tar != aoe.Caster)
            targetPos = tar.Position;
        var finishAt = _ws.FutureTime(cast.RemainingTime);

        var f = aoe.IsCharge
            ? ShapeDistance.Rect(aoe.Caster.Position, targetPos, ((AOEShapeRect)aoe.Shape).HalfWidth)
            : aoe.Shape.Distance(targetPos, cast.Rotation);

        hints.AddForbiddenZone(p => f.Call(p) - MaxError, finishAt, aoe.Caster.InstanceID);
    }

    // modules describe the attacks their author has seen; if there is an indicator on the ground for one that isn't on the list, better leave it
    private void AddUnknownCasts(AIHints hints, Actor player, BossModule module)
    {
        if (module.Info?.ActionIDType is not { } known)
            return;
        foreach (var (caster, aoe) in _activeAOEs)
            if (_telegraphed.Contains(caster) && aoe.Caster.CastInfo is { } cast && !Enum.IsDefined(known, cast.Action.ID))
                AddCast(hints, player, caster);
    }

    private void AddMarkers(AIHints hints, Actor player)
    {
        _markers.RemoveAll(m => m.Activation < _ws.CurrentTime || _ws.Actors.Find(m.Target) is not { IsDead: false });
        var party = _ws.Party.WithoutSlot(excludeAlliance: true).Where(p => p != player).ToList();
        if (party.Count == 0)
            return;

        var carriesStack = false;
        var stacks = new List<(WPos Center, float Radius, DateTime Activation)>();
        foreach (var (id, marker, activation) in _markers)
        {
            if (_ws.Actors.Find(id) is not { } target)
                continue;
            switch (marker.Kind)
            {
                case Knowledge.MarkerKind.Spread when target == player:
                    foreach (var other in party)
                        hints.AddForbiddenZone(ShapeDistance.Circle(other.Position, marker.Radius), activation, id);
                    break;
                case Knowledge.MarkerKind.Spread:
                    hints.AddForbiddenZone(ShapeDistance.Circle(target.Position, marker.Radius), activation, id);
                    break;
                case Knowledge.MarkerKind.Stack:
                    carriesStack |= target == player;
                    stacks.Add((target.Position, marker.Radius, activation));
                    break;
                case Knowledge.MarkerKind.Tankbuster:
                    if (_ws.Party.FindSlot(id) is >= 0 and var slot)
                        hints.AddPredictedDamage(BitMask.Build(slot), activation, AIHints.PredictedDamageType.Tankbuster);
                    break;
            }
        }

        // whoever carries the stack stays put; everybody else goes to the closest one
        if (!carriesStack && stacks.Count > 0)
        {
            var (center, radius, activation) = stacks.MinBy(s => (s.Center - player.Position).LengthSq());
            hints.AddForbiddenZone(ShapeDistance.InvertedCircle(center, radius - 1), activation);
        }
    }

    // stand so that the push ends somewhere safe; only what is known to be dangerous counts, because without a module nobody knows where the arena ends
    private void AddPushes(AIHints hints, Actor player)
    {
        if (!_survival.LearnAttacks || _activePushes.Count == 0)
            return;
        var known = hints.ForbiddenZones.ToArray();
        foreach (var (caster, push, shape, singleTarget) in _activePushes.Values)
        {
            if (caster.IsAlly || caster.CastInfo is not { } cast || singleTarget && cast.TargetID != player.InstanceID || SurvivalGuard.IsImmune(player))
                continue;
            var at = _ws.FutureTime(cast.RemainingTime);
            var (origin, rotation) = (cast.LocXZ, cast.Rotation);
            var dangers = known.Where(z => z.activation > at.AddSeconds(-0.5f) && z.activation < at.AddSeconds(3) || z.activation <= _ws.CurrentTime).Where(z => z.tag != caster.InstanceID).Select(z => z.shape).ToArray();
            var ends = AttackMemory.BadStarts(push, shape, origin, rotation, dangers);
            if (dangers.Length > 0)
                hints.AddForbiddenZone(ends, at);
            if (shape?.Check(player.Position, origin, rotation) != false)
                hints.Knockbacks.Add((at, dangers.Length > 0 && ends.Check(player.Position)));
        }
    }

    private bool IsValidEnemy(Actor actor) => actor is { Type: ActorType.Enemy or ActorType.Helper, IsAlly: false };

    private void OnCastStarted(Actor actor)
    {
        if (!IsValidEnemy(actor))
            return;

        if (Service.LuminaRow<Lumina.Excel.Sheets.Action>(actor.CastInfo!.Action.ID) is not { } data)
            return;

        if (_memory.PushOf(data.RowId) is { } push && actor.CastInfo.IsSpell())
            _activePushes[actor.InstanceID] = (actor, push, data.CastType is 2 or 5 && data.EffectRange >= RaidwideSize ? null : GuessShape(data, actor), data.CastType == 1);

        if (_hintConfig.OmenSetting == AIHintsConfig.OmenBehavior.OmenOnly && data.Omen.RowId == 0)
            return;

        // gaze
        if (data.VFX.RowId == 25 && AvoidGazes)
        {
            if (GuessShape(data, actor) is AOEShape sh)
                _activeGazes[actor.InstanceID] = (actor, _ws.Actors.Find(actor.CastInfo.TargetID), sh);
            return;
        }

        if (!actor.CastInfo!.IsSpell() || data.CastType == 1)
            return;
        //if (data.Omen.Row == 0)
        //    return; // to consider: ignore aoes without omen, such aoes typically need a module to resolve...

        // too large to walk out of; healers and tanks still want to know about it
        if (data.CastType is 2 or 5 && data.EffectRange >= RaidwideSize)
            _activeRaidwides[actor.InstanceID] = (actor, data.EffectRange, _ws.FutureTime(actor.CastInfo.RemainingTime));

        if (_hintConfig.OmenSetting != AIHintsConfig.OmenBehavior.AutomaticConservative && data.CastType is 2 or 5 && data.EffectRange >= RaidwideSize)
            return;
        if (GuessShape(data, actor) is not AOEShape shape)
        {
            Service.Log($"[AutoHints] Unknown cast type {data.CastType} for {actor.CastInfo.Action}");
            return;
        }
        var target = _ws.Actors.Find(actor.CastInfo.TargetID);
        _activeAOEs[actor.InstanceID] = (actor, target, shape, data.CastType == 8, data.RowId == 12218);
        if (data.Omen.RowId != 0)
            _telegraphed.Add(actor.InstanceID);
    }

    private void OnCastFinished(Actor actor)
    {
        _activeAOEs.Remove(actor.InstanceID);
        _activeGazes.Remove(actor.InstanceID);
        _telegraphed.Remove(actor.InstanceID);
        _activeRaidwides.Remove(actor.InstanceID);
        _activePushes.Remove(actor.InstanceID);
    }

    private void OnCastEvent(Actor actor, ActorCastEvent ev)
    {
        if (!IsValidEnemy(actor) || !ev.IsSpell())
            return;

        if (_survival.LearnAttacks)
            Remember(ev);

        if (_survival.LearnShapes && _studied.Remove(actor.InstanceID, out var studied) && studied.Action == ev.Action)
        {
            var players = _ws.Party.WithoutSlot().Where(p => p.IsTargetable).Select(p => (p.Position, ev.Targets.Any(t => t.ID == p.InstanceID)));
            _learner.Observe(ev.Action.ID, studied.Kind, studied.Origin, studied.Rotation, studied.Range, players);
        }

        if (!_survival.PredictSteps || _bmm.DrawnModule?.StateMachine.ActivePhase != null)
            return;
        // only shapes that are the same for everybody; a boss that swings at different players isn't a row of attacks
        if (Service.LuminaRow<Lumina.Excel.Sheets.Action>(ev.Action.ID) is { CastType: 2 or 5 or 4 or 12, EffectRange: > 0 and < 30 } data && GuessShape(data, actor) is { } shape)
        {
            var onPlayer = _ws.Party.FindSlot(ev.MainTargetID) >= 0;
            var origin = ev.MainTargetID == actor.InstanceID ? actor.Position : ev.TargetXZ;
            if (!onPlayer)
                _steps.Observe(actor.InstanceID, ev.Action.ID, shape, origin, ev.Rotation, _ws.CurrentTime);
        }
    }

    private void Remember(ActorCastEvent ev)
    {
        foreach (var target in ev.Targets)
        {
            if (_ws.Party.FindSlot(target.ID) < 0 || _ws.Actors.Find(target.ID) is not { } member)
                continue;
            var damage = 0;
            foreach (var effect in target.Effects)
            {
                if (effect.AtSource)
                    continue;
                if (effect.Type is ActionEffectType.Damage or ActionEffectType.BlockedDamage or ActionEffectType.ParriedDamage)
                    damage += effect.DamageHealValue;
                else if (AttackMemory.Read(effect) is { } push)
                    _memory.ObservePush(ev.Action.ID, push);
            }
            _memory.ObserveDamage(ev.Action.ID, member.Role == Role.Tank, damage, member.HPMP.MaxHP);
        }
    }

    private void OnIconAppeared(Actor actor, uint icon, ulong targetID)
    {
        if (Knowledge.HeadMarker(icon) is { } marker && _ws.Party.FindSlot(actor.InstanceID) >= 0)
            _markers.Add((actor.InstanceID, marker, _ws.FutureTime(marker.Delay)));
    }

    private AOEShape? GuessShape(Lumina.Excel.Sheets.Action data, Actor actor)
    {
        switch (data.CastType)
        {
            case 2:
                return new AOEShapeCircle(data.EffectRange); // used for some point-blank aoes and enemy location-targeted - does not add caster hitbox
            case 3:
                return new AOEShapeCone(data.EffectRange + actor.HitboxRadius, DetermineConeAngle(data, actor) * 0.5f);
            case 4:
                return new AOEShapeRect(data.EffectRange + actor.HitboxRadius, data.XAxisModifier * 0.5f);
            case 5:
                return new AOEShapeCircle(data.EffectRange + actor.HitboxRadius);
            case 8:
                return new AOEShapeRect(1, data.XAxisModifier * 0.5f);
            case 10:
                var inner = DetermineDonutInner(data, actor);
                if (inner == 0 && _hintConfig.DonutFallback == AIHintsConfig.DonutFallbackBehavior.Ignore)
                    return null;
                return new AOEShapeDonut(MathF.Max(0, inner), data.EffectRange);
            case 11:
                return new AOEShapeCross(data.EffectRange, data.XAxisModifier * 0.5f);
            case 12:
                return new AOEShapeRect(data.EffectRange, data.XAxisModifier * 0.5f);
            case 13:
                return new AOEShapeCone(data.EffectRange, DetermineConeAngle(data, actor) * 0.5f);

            case 6: // ???
            case 7: // new AOEShapeCircle(data.EffectRange), used for player ground-targeted circles like asylum
            default:
                return null;
        }
    }

    // in this order: what the indicator on the ground looks like, what the modules know, what was learned from earlier hits, and the guess from the settings
    private Angle DetermineConeAngle(Lumina.Excel.Sheets.Action data, Actor actor)
    {
        if (data.Omen.ValueNullable is { RowId: not 0 } omen)
        {
            var path = omen.Path.ToString();
            var pos = path.IndexOf("fan", StringComparison.Ordinal);
            if (pos >= 0 && pos + 6 <= path.Length && int.TryParse(path.AsSpan(pos + 3, 3), out var angle))
                return angle.Degrees();
        }

        if (Knowledge.ConeAngle(data.RowId) is { } known)
            return known;

        Study(data, actor, ShapeLearner.Kind.Cone);
        if (_survival.LearnShapes && _learner.HalfAngle(data.RowId, ConeFallback.Degrees() * 0.5f) is { } learned)
            return learned * 2;

        Service.Log($"[AutoHints] Angle of the cone is unknown for {data.RowId} '{data.Name}'...");
        return ConeFallback.Degrees();
    }

    private float DetermineDonutInner(Lumina.Excel.Sheets.Action data, Actor actor)
    {
        if (Utils.GuessDonutInner(data, out var radius) && radius != null)
            return radius.Value;

        if (Knowledge.DonutInner(data.RowId) is { } known)
            return known;

        Study(data, actor, ShapeLearner.Kind.Donut);
        if (_survival.LearnShapes && _learner.InnerRadius(data.RowId) is { } learned)
            return learned;

        Service.Log($"[AutoHints] Inner radius of the donut is unknown for {data.RowId} '{data.Name}'...");
        return 0;
    }

    private void Study(Lumina.Excel.Sheets.Action data, Actor actor, ShapeLearner.Kind kind)
    {
        if (actor.CastInfo is not { } cast || cast.Action.ID != data.RowId)
            return;
        var target = _ws.Actors.Find(cast.TargetID);
        if (target != null && target != actor)
            return; // it moves along with its target, so the origin isn't known well enough
        var range = data.EffectRange + (data.CastType == 3 ? actor.HitboxRadius : 0);
        _studied[actor.InstanceID] = (cast.Action, kind, cast.LocXZ, cast.Rotation, range);
    }
}

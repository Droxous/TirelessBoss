namespace BossMod.Survival;

// the debuff of the player that matters most right now; the default value means none
public readonly record struct AfflictionReport(uint Status, string Name, Affliction What)
{
    public DateTime EndsAt { get; init; } // MaxValue if it stays
    public int Stacks { get; init; }
    public WPos? Spot { get; init; } // where it comes off
    public bool Guess { get; init; } // nobody has seen it come off there yet
    public bool ComingOff { get; init; } // somebody is taking care of it already
    public bool KnownToModule { get; init; } // then the module may have better advice

    public bool IsSet => Status != 0;
    public bool Matters => IsSet && What.Kind is AfflictionKind.RunsOut or AfflictionKind.Stacks or AfflictionKind.NextHit or AfflictionKind.Confined;
}

// knows which debuffs are dangerous, watches where they come off, and sends the player there in time
// the texts of the game say what a debuff does, and everybody in the group who gets rid of one shows where that works
public sealed class DebuffWatch : IDisposable
{
    public const ulong CureZone = ulong.MaxValue - 1; // marks the area around the cure among the areas to avoid

    private const float Reach = 3.5f; // further away from an object it was something else that took the debuff off
    private const float LeadOfGuess = 6; // on top, so that there is time for another try
    private const float SpotRadius = 1; // the area that works is often smaller than it looks
    private const float Lead = 4; // be there this much earlier, because being late means death
    private const float LeadOfModule = 2.5f; // a module that knows the debuff gets the first try
    private const float Settle = 0.5f; // wait this long to see whether others lost it at the same moment
    private const float Together = 6; // people that lose it at once further apart than this didn't step on anything
    private const float Patience = 3; // a spot that doesn't work after this long is the wrong one
    private const float LitBefore = 15; // things that light up show up this long before the debuff at most
    private const float Dispelled = 3;
    private const float Longest = 600;
    private const float OthersRadius = 6;
    private const float OthersSoon = 5;
    private const float MaxHitbox = 3; // anything larger is an enemy, not something to step on

    private readonly record struct Loss(DateTime At, ulong Actor, uint Status, WPos Position, uint Object, ushort State, WPos ObjectPosition, float Dwell);

    private readonly WorldState _ws;
    private readonly AttackMemory _memory;
    private readonly SurvivalConfig _config;
    private readonly Func<uint, Affliction?> _lookup;
    private readonly EventSubscriptions _subscriptions;
    private readonly List<Loss> _losses = [];
    private readonly Dictionary<(ulong Actor, uint Status), DateTime> _gained = [];
    private readonly Dictionary<(ulong Actor, uint Status), DateTime> _dispelled = [];
    private readonly Dictionary<ulong, (ulong Object, DateTime Since)> _near = []; // who stands at what, and since when
    private readonly Dictionary<ulong, DateTime> _lit = []; // objects that changed the way they look
    private readonly Dictionary<ulong, DateTime> _appeared = [];
    private readonly HashSet<ulong> _tried = []; // objects that didn't work
    private readonly HashSet<uint> _triedPlaces = [];
    private (ulong Object, uint Status, WPos Spot, AttackMemory.CurePlace? Place, bool Guess)? _choice;
    private DateTime _standingSince;

    public DebuffWatch(WorldState ws, AttackMemory memory, SurvivalConfig config, Func<uint, Affliction?>? lookup = null)
    {
        _ws = ws;
        _memory = memory;
        _config = config;
        _lookup = lookup ?? Affliction.Of;
        _subscriptions = new
        (
            ws.Actors.StatusGain.Subscribe(OnStatusGain),
            ws.Actors.StatusLose.Subscribe(OnStatusLose),
            ws.Actors.CastEvent.Subscribe(OnCastEvent),
            ws.Actors.Added.Subscribe(a => _appeared[a.InstanceID] = ws.CurrentTime),
            ws.Actors.Removed.Subscribe(Forget),
            ws.Actors.EventStateChanged.Subscribe(LightUp),
            ws.Actors.TimelineStateChanged.Subscribe((a, _, _) => LightUp(a)),
            ws.CurrentZoneChanged.Subscribe(_ => Clear())
        );
    }

    public void Dispose() => _subscriptions.Dispose();

    private void Forget(Actor actor)
    {
        _lit.Remove(actor.InstanceID);
        _appeared.Remove(actor.InstanceID);
        _tried.Remove(actor.InstanceID);
        _near.Remove(actor.InstanceID);
    }

    private void Clear()
    {
        _losses.Clear();
        _gained.Clear();
        _dispelled.Clear();
        _near.Clear();
        _lit.Clear();
        _appeared.Clear();
        _tried.Clear();
        _triedPlaces.Clear();
        _choice = null;
    }

    public Affliction? Look(uint status) => _lookup(status);

    // hasModule: a module runs the fight; isKnown: it knows this debuff, so it says itself what to do
    public void Update(AIHints hints, Actor player, bool hasModule, Func<uint, bool> isKnown)
    {
        TrackNear();
        Learn();
        if (!_config.WatchDebuffs)
            return;

        AfflictionReport worst = default;
        foreach (var s in player.Statuses)
        {
            if (s.ID == 0 || s.SourceID == player.InstanceID || _lookup(s.ID) is not { } what)
                continue;
            var known = isKnown(s.ID);
            var ends = s.ExpireAt;
            if (ends == default || (ends - _ws.CurrentTime).TotalSeconds > Longest)
                ends = DateTime.MaxValue;
            AddMode(hints, what, ends);
            if (!known && !hasModule && what.Kind == AfflictionKind.HurtsOthers && ends != DateTime.MaxValue)
                foreach (var other in _ws.Party.WithoutSlot(excludeAlliance: true))
                    if (other != player)
                        hints.AddForbiddenZone(ShapeDistance.Circle(other.Position, OthersRadius), ends, player.InstanceID);

            var report = new AfflictionReport(s.ID, "", what) { EndsAt = ends, Stacks = s.Extra, KnownToModule = known, ComingOff = player.PendingDispels.Any(d => d.StatusId == s.ID) || what.Cure == Cure.Healed && player.PendingHPRaw >= player.HPMP.MaxHP };
            if (IsWorse(report, worst))
                worst = report;
        }

        if (!hasModule)
            AddOthers(hints, player);
        if (!worst.IsSet)
        {
            _choice = null;
            return;
        }
        worst = worst with { Name = NameOf(worst.Status) };
        if (worst.Matters && !worst.ComingOff && FindCure(hints, player, worst) is { } cure)
        {
            worst = worst with { Spot = cure.Spot, Guess = cure.Guess };
            var goAt = GoAt(worst, cure.Place?.Dwell ?? 0);
            if (_config.GoToCure && goAt != DateTime.MaxValue)
            {
                hints.AddForbiddenZone(ShapeDistance.InvertedCircle(cure.Spot, SpotRadius), goAt, CureZone);
                // things that can be clicked on want to be clicked on
                if (goAt <= _ws.FutureTime(Lead) && _ws.Actors.Find(cure.Object) is { IsTargetable: true } thing && (thing.Position - player.Position).LengthSq() < Reach * Reach)
                    hints.InteractWithTarget ??= thing;
            }
        }
        hints.Affliction = worst;
    }

    private static string NameOf(uint status) => Service.LuminaRow<Lumina.Excel.Sheets.Status>(status)?.Name.ToString() ?? "Debuff";

    // what kills comes first, then what ends first
    private static bool IsWorse(in AfflictionReport a, in AfflictionReport b)
        => a.Matters != b.Matters ? a.Matters : a.What.Deadly != b.What.Deadly ? a.What.Deadly : !b.IsSet || a.EndsAt < b.EndsAt;

    private DateTime GoAt(in AfflictionReport report, float dwell)
    {
        if (report.What.Kind == AfflictionKind.Stacks)
        {
            // one more would be too many; if the game doesn't say how many, two are enough to take it seriously
            var enough = report.What.Limit > 0 ? Math.Max(1, report.What.Limit - 1) : 2;
            return report.Stacks >= enough ? _ws.CurrentTime : DateTime.MaxValue;
        }
        if (report.What.Kind != AfflictionKind.RunsOut || report.EndsAt == DateTime.MaxValue)
            return DateTime.MaxValue;
        var at = report.EndsAt.AddSeconds(-dwell - (report.Guess ? LeadOfGuess : 0) - (report.KnownToModule ? LeadOfModule : Lead));
        return at < _ws.CurrentTime ? _ws.CurrentTime : at;
    }

    private void AddMode(AIHints hints, in Affliction what, DateTime ends)
    {
        switch (what.Kind)
        {
            case AfflictionKind.StandStill:
                hints.AddSpecialMode(AIHints.SpecialMode.Pyretic, _ws.CurrentTime);
                break;
            case AfflictionKind.StandStillAtEnd when ends != DateTime.MaxValue:
                hints.AddSpecialMode(AIHints.SpecialMode.Pyretic, ends);
                break;
            case AfflictionKind.KeepMoving:
                hints.AddSpecialMode(AIHints.SpecialMode.MustMove, _ws.CurrentTime);
                break;
            case AfflictionKind.KeepMovingAtEnd when ends != DateTime.MaxValue:
                hints.AddSpecialMode(AIHints.SpecialMode.MustMove, ends);
                break;
        }
    }

    // what others carry can hit us as well
    private void AddOthers(AIHints hints, Actor player)
    {
        foreach (var other in _ws.Party.WithoutSlot(excludeAlliance: true))
        {
            if (other == player)
                continue;
            foreach (var s in other.Statuses)
            {
                if (s.ID == 0 || _lookup(s.ID) is not { Kind: AfflictionKind.HurtsOthers or AfflictionKind.Gaze } what || s.ExpireAt < _ws.CurrentTime || s.ExpireAt > _ws.FutureTime(OthersSoon))
                    continue;
                if (what.Kind == AfflictionKind.HurtsOthers)
                    hints.AddForbiddenZone(ShapeDistance.Circle(other.Position, OthersRadius), s.ExpireAt, other.InstanceID);
                else if (other.Position != player.Position)
                    hints.ForbiddenDirections.Add((Angle.FromDirection(other.Position - player.Position), 45.Degrees(), s.ExpireAt));
            }
        }
    }

    private (ulong Object, WPos Spot, AttackMemory.CurePlace? Place, bool Guess)? FindCure(AIHints hints, Actor player, in AfflictionReport report)
    {
        // stay with a decision as long as it makes sense, running back and forth helps nobody
        if (_choice is { } made)
        {
            var stillThere = made.Status == report.Status && (made.Object == 0 || _ws.Actors.Find(made.Object) is { } thing && CanUse(hints, thing));
            if (stillThere && made.Object != 0)
                made.Spot = _ws.Actors.Find(made.Object)!.Position;
            if (stillThere && !GaveUp(player, made.Spot, made.Object, made.Place, made.Status))
            {
                // knowing beats guessing
                if (!made.Guess || !_memory.CuresOf(report.Status).Any(p => p.IsTrusted))
                    return (made.Object, made.Spot, made.Place, made.Guess);
            }
            _choice = null;
        }

        if (report.What.Cure == Cure.Healed)
            return null;
        if (FindKnown(hints, player, report.Status) is not { } found)
        {
            // somebody who can cleanse is quicker than a guess
            var byHealer = report.What.Cure == Cure.Cleansed && _ws.Party.WithoutSlot(excludeAlliance: true).Any(p => !p.IsDead && p.Class.CanEsuna());
            if (!_config.GuessCure || !report.What.Deadly || report.What.Cure == Cure.GetHit || byHealer || Guess(hints, player, report) is not { } lit)
                return null;
            found = (lit.InstanceID, lit.Position, null, true);
        }
        _choice = (found.Object, report.Status, found.Spot, found.Place, found.Guess);
        _standingSince = default;
        return found;
    }

    private (ulong Object, WPos Spot, AttackMemory.CurePlace? Place, bool Guess)? FindKnown(AIHints hints, Actor player, uint status)
    {
        foreach (var place in _memory.CuresOf(status).Where(p => p.IsTrusted).OrderByDescending(p => p.Object != 0).ThenByDescending(p => p.Seen - p.Failed))
        {
            if (place.Object != 0)
            {
                Actor? best = null;
                foreach (var a in _ws.Actors)
                    if (a.OID == place.Object && !_tried.Contains(a.InstanceID) && CanUse(hints, a) && (best == null || Rank(a) < Rank(best)))
                        best = a;
                if (best != null)
                    return (best.InstanceID, best.Position, place, false);

                // of several the one that looks like the one that worked, then the closest
                float Rank(Actor a) => (a.TimelineState == place.State ? 0 : 1000) + (a.Position - player.Position).Length();
            }
            else if (place.Zone == _ws.CurrentZone && !_triedPlaces.Contains(status) && IsInArena(hints, new(place.X, place.Z)))
            {
                return (0, new(place.X, place.Z), place, false);
            }
        }
        return null;
    }

    // something that lit up around the time the debuff came is most likely there for a reason
    private Actor? Guess(AIHints hints, Actor player, in AfflictionReport report)
    {
        var since = _gained.GetValueOrDefault((player.InstanceID, report.Status), _ws.CurrentTime).AddSeconds(-LitBefore);
        Actor? best = null;
        foreach (var a in _ws.Actors)
        {
            if (!IsThing(a) || _tried.Contains(a.InstanceID) || Knowledge.Puddle(a.OID) != null || !CanUse(hints, a))
                continue;
            var lit = _lit.TryGetValue(a.InstanceID, out var at) && at >= since;
            // new objects are puddles more often than not, unless the game says that there is something to touch
            if (!lit && report.What.Cure == Cure.Touch)
                lit = _appeared.TryGetValue(a.InstanceID, out at) && at >= since;
            if (lit && (best == null || (a.Position - player.Position).LengthSq() < (best.Position - player.Position).LengthSq()))
                best = a;
        }
        return best;
    }

    private bool GaveUp(Actor player, WPos spot, ulong thing, AttackMemory.CurePlace? place, uint status)
    {
        if ((player.Position - spot).LengthSq() > SpotRadius * SpotRadius * 1.5f)
        {
            _standingSince = default;
            return false;
        }
        if (_standingSince == default)
            _standingSince = _ws.CurrentTime;
        if (_standingSince.AddSeconds(Patience + 1.5f * (place?.Dwell ?? 0)) > _ws.CurrentTime)
            return false;
        if (thing != 0)
            _tried.Add(thing);
        else
            _triedPlaces.Add(status);
        if (place is { } known)
            _memory.CureFailed(status, known);
        return true;
    }

    private static bool CanUse(AIHints hints, Actor a) => !a.IsDead && !a.IsDestroyed && a.EventState != 7 && IsInArena(hints, a.Position);

    private static bool IsInArena(AIHints hints, WPos p) => hints.PathfindMapBounds.Contains(p - hints.PathfindMapCenter);

    private static bool IsThing(Actor a) => a.Type == ActorType.EventObj || a.Type == ActorType.Enemy && !a.IsTargetable && a.CastInfo == null && a.HitboxRadius <= MaxHitbox;

    private void LightUp(Actor a)
    {
        if (!IsThing(a) || _appeared.TryGetValue(a.InstanceID, out var at) && at.AddSeconds(1) > _ws.CurrentTime)
            return; // everything that appears changes the way it looks once
        _lit[a.InstanceID] = _ws.CurrentTime;
        _tried.Remove(a.InstanceID);
    }

    private static bool IsPlayer(Actor a) => a.Type is ActorType.Player or ActorType.DutySupport;

    private void OnStatusGain(Actor actor, int index)
    {
        var s = actor.Statuses[index];
        if (IsPlayer(actor) && _lookup(s.ID) is { Kind: AfflictionKind.RunsOut or AfflictionKind.Stacks })
            _gained.TryAdd((actor.InstanceID, s.ID), _ws.CurrentTime);
    }

    private void OnStatusLose(Actor actor, int index)
    {
        var s = actor.Statuses[index];
        if (!IsPlayer(actor) || !_gained.Remove((actor.InstanceID, s.ID), out var gained) || !_config.LearnAttacks)
            return;
        if (_lookup(s.ID) is not { Cure: not Cure.Healed } || actor.IsDead || actor.IsDestroyed || actor.HPMP.CurHP == 0 || !actor.InCombat)
            return;
        var ranOut = s.ExpireAt != default && s.ExpireAt < _ws.FutureTime(0.7f);
        if (ranOut || gained.AddSeconds(1) > _ws.CurrentTime)
            return;
        if (actor.PendingDispels.Any(d => d.StatusId == s.ID) || _dispelled.TryGetValue((actor.InstanceID, s.ID), out var at) && at.AddSeconds(Dispelled) > _ws.CurrentTime)
            return;

        var thing = ClosestThing(actor.Position);
        var dwell = thing != null && _near.TryGetValue(actor.InstanceID, out var near) && near.Object == thing.InstanceID ? (float)(_ws.CurrentTime - near.Since).TotalSeconds : 0;
        _losses.Add(new(_ws.CurrentTime, actor.InstanceID, s.ID, actor.Position, thing?.OID ?? 0, thing?.TimelineState ?? 0, thing?.Position ?? actor.Position, Math.Min(dwell, AttackMemory.MaxDwell)));
    }

    // every status that an action takes off, no matter whether a healer or an enemy uses it
    private void OnCastEvent(Actor caster, ActorCastEvent ev)
    {
        foreach (var target in ev.Targets)
            foreach (var effect in target.Effects)
                if (effect.Type is ActionEffectType.RecoveredFromStatusEffect or ActionEffectType.LoseStatusEffectTarget)
                    _dispelled[(target.ID, effect.Value)] = _ws.CurrentTime;
    }

    private Actor? ClosestThing(WPos position)
    {
        Actor? best = null;
        var limit = Reach * Reach;
        foreach (var a in _ws.Actors)
        {
            if (!IsThing(a) || Knowledge.Puddle(a.OID) != null)
                continue;
            var distance = (a.Position - position).LengthSq();
            if (distance < limit)
                (best, limit) = (a, distance);
        }
        return best;
    }

    private void TrackNear()
    {
        if (_gained.Count == 0)
        {
            _near.Clear();
            return;
        }
        foreach (var (actor, _) in _gained.Keys)
        {
            if (_ws.Actors.Find(actor) is not { } member || ClosestThing(member.Position) is not { } thing)
                _near.Remove(actor);
            else if (!_near.TryGetValue(actor, out var near) || near.Object != thing.InstanceID)
                _near[actor] = (thing.InstanceID, _ws.CurrentTime);
        }
    }

    private void Learn()
    {
        if (_losses.Count == 0 || _losses[0].At.AddSeconds(Settle) > _ws.CurrentTime)
            return;
        var first = _losses[0];
        var group = _losses.Where(l => l.Status == first.Status && l.At <= first.At.AddSeconds(Settle)).ToList();
        _losses.RemoveAll(group.Contains);
        // all at once and all over the place: the fight took it off
        if (group.Any(l => (l.Position - first.Position).LengthSq() > Together * Together))
            return;
        foreach (var loss in group)
        {
            if (_ws.Actors.Find(loss.Actor) is not { IsDead: false } actor || actor.Statuses.Any(s => s.ID == loss.Status))
                continue; // it only changed hands
            _memory.ObserveCure(loss.Status, new(loss.Object, loss.State, _ws.CurrentZone, MathF.Round(loss.ObjectPosition.X, 1), MathF.Round(loss.ObjectPosition.Z, 1), MathF.Round(loss.Dwell, 1)));
        }
    }
}

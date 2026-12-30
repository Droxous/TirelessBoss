namespace BossMod.Survival;

// remembers the last seconds, so that a death can be explained
public sealed class DeathRecap : IDisposable
{
    public readonly record struct Hit(DateTime At, string Source, ActionID Action, int Amount, uint HPBefore);

    public sealed record class Death(DateTime At, string Place, IReadOnlyList<Hit> Hits, uint MaxHP)
    {
        public bool StoodInDanger { get; init; } // the plugin knew that the spot would be hit
        public float Warning { get; init; } // for how many seconds it had known
        public float Missing { get; init; } // how many yalms it would have been to the closest safe spot
        public bool WasCasting { get; init; }
        public ActionID LastAction { get; init; }
        public float LastActionAgo { get; init; }
        public (string Name, Affliction What, bool SpotKnown)? Debuff { get; init; } // what killed by running out
        public string? Clip { get; set; } // the file to watch it again, as soon as it is written

        public Hit? Killer => Hits.Count > 0 ? Hits[^1] : null;
        public int Overkill => Hits.Count > 0 ? Math.Max(0, Hits[^1].Amount - (int)Hits[^1].HPBefore) : 0;
    }

    private const float Remember = 15;
    private const int KeepDeaths = 10;
    private const float RecentDanger = 1.5f; // the hit shows up a bit later than the attack that caused it

    private readonly WorldState _ws;
    private readonly SurvivalGuard _guard;
    private readonly DeathClips? _clips;
    private readonly AIHints? _hints;
    private readonly SurvivalConfig _config = Service.Config.Get<SurvivalConfig>();
    private readonly EventSubscriptions _subscriptions;
    private readonly List<Hit> _hits = [];
    private DateTime _dangerSince;
    private DateTime _dangerSeen;
    private float _missing;
    private AfflictionReport _debuff;
    private DateTime _debuffSeen;
    private bool _casting;
    private (ActionID Action, DateTime At) _lastAction;

    public List<Death> Deaths { get; } = []; // latest first
    public int Count { get; private set; } // since the start, also those that are no longer kept

    public DeathRecap(WorldState ws, SurvivalGuard guard, DeathClips? clips = null, AIHints? hints = null)
    {
        _hints = hints;
        _clips = clips;
        _ws = ws;
        _guard = guard;
        _subscriptions = new
        (
            ws.Actors.CastEvent.Subscribe(OnCastEvent),
            ws.Actors.IsDeadChanged.Subscribe(OnDeadChanged),
            ws.Client.ActionRequested.Subscribe(op => _lastAction = (op.Request.Action, ws.CurrentTime))
        );
    }

    public void Dispose() => _subscriptions.Dispose();

    public void Update()
    {
        _clips?.Update();
        if (_hints?.Affliction is { IsSet: true, What: { Deadly: true, Kind: AfflictionKind.RunsOut } } debuff)
            (_debuff, _debuffSeen) = (debuff, _ws.CurrentTime);
        var danger = _guard.Danger;
        if (danger.InDanger)
        {
            if (_dangerSeen.AddSeconds(RecentDanger) < _ws.CurrentTime)
                _dangerSince = _ws.CurrentTime;
            _dangerSeen = _ws.CurrentTime;
            _missing = danger.ExitDistance;
            _casting = _ws.Party.Player()?.CastInfo != null;
        }
        _hits.RemoveAll(h => h.At.AddSeconds(Remember) < _ws.CurrentTime);
    }

    private void OnCastEvent(Actor source, ActorCastEvent ev)
    {
        var player = _ws.Party.Player();
        if (player == null || source.IsAlly && source.Type == ActorType.Player)
            return;
        foreach (var target in ev.Targets)
        {
            if (target.ID != player.InstanceID)
                continue;
            var amount = 0;
            foreach (var effect in target.Effects)
                if (effect.Type is ActionEffectType.Damage or ActionEffectType.BlockedDamage or ActionEffectType.ParriedDamage && !effect.AtSource)
                    amount += effect.DamageHealValue;
            if (amount > 0)
                _hits.Add(new(_ws.CurrentTime, source.Name, ev.Action, amount, player.HPMP.CurHP + player.HPMP.Shield));
        }
    }

    private void OnDeadChanged(Actor actor)
    {
        if (!actor.IsDead || actor != _ws.Party.Player())
            return;

        var known = _dangerSeen.AddSeconds(RecentDanger) >= _ws.CurrentTime;
        // the debuff is gone by the time the death shows up, but it was there until its very end
        var ranOut = _debuff.IsSet && _debuffSeen.AddSeconds(RecentDanger) >= _ws.CurrentTime && _debuff.EndsAt < _ws.FutureTime(0.5f);
        var death = new Death(_ws.CurrentTime, PlaceName(), [.. _hits], actor.HPMP.MaxHP)
        {
            StoodInDanger = known,
            Warning = known ? (float)(_dangerSeen - _dangerSince).TotalSeconds : 0,
            Missing = known ? _missing : 0,
            Debuff = ranOut ? (_debuff.Name, _debuff.What, _debuff.Spot != null) : null,
            WasCasting = known && _casting,
            LastAction = _lastAction.Action,
            LastActionAgo = _lastAction.At == default ? 0 : (float)(_ws.CurrentTime - _lastAction.At).TotalSeconds,
        };
        _hits.Clear();
        _clips?.Keep(path => death.Clip = path);
        Deaths.Insert(0, death);
        ++Count;
        if (Deaths.Count > KeepDeaths)
            Deaths.RemoveAt(KeepDeaths);
        if (_config.DeathMessage && !Service.IsMock)
            Service.ChatMessage(Headline(death));
    }

    private string PlaceName()
    {
        if (Service.LuminaRow<Lumina.Excel.Sheets.ContentFinderCondition>(_ws.CurrentCFCID) is { } duty && !duty.Name.IsEmpty)
            return ModuleViewer.FixCase(duty.Name);
        return Service.LuminaRow<Lumina.Excel.Sheets.TerritoryType>(_ws.CurrentZone)?.PlaceName.ValueNullable?.Name.ToString() ?? "";
    }

    public static string Summary(Death death) => $"{Headline(death)} {Advice(death)}";

    public static string Headline(Death death)
        => death.Debuff is { } debuff ? $"{debuff.Name} ran out and killed you." : death.Killer is { } hit ? $"{Describe(hit)} killed you with {hit.Amount:N0} damage." : "You died without a direct hit, most likely from damage over time or a fall.";

    public static string Describe(in Hit hit)
    {
        var action = hit.Action.Name();
        var named = action.Length > 0 && action != "<not found>";
        return (named, hit.Source.Length > 0) switch
        {
            (true, true) => $"{action} from {hit.Source}",
            (true, false) => action,
            (false, true) => $"An attack from {hit.Source}",
            _ => "An unknown attack",
        };
    }

    // what to do differently next time, from most to least useful
    public static string Advice(Death death)
    {
        if (death.Debuff is { } debuff)
        {
            return debuff.What.Cure switch
            {
                Cure.Healed => "It goes away when you are healed to full health.",
                Cure.Cleansed => "Esuna takes it off.",
                Cure.GetHit => "A certain attack of the enemy takes it off, so you have to let it hit you.",
                _ when debuff.SpotKnown => "The spot that takes it off was marked, but you didn't get there in time.",
                Cure.Touch => "It comes off at something in the arena. The plugin remembers the spot as soon as it sees somebody get rid of it.",
                _ => "The game doesn't say how it comes off. The plugin remembers it as soon as it sees somebody get rid of it."
            };
        }
        if (death.StoodInDanger && death.WasCasting)
            return $"You were casting in an area that was about to be hit, {death.Missing:f1} yalms from safety.";
        if (death.StoodInDanger)
            return $"You stood in an area that had been marked for {death.Warning:f1} seconds, {death.Missing:f1} yalms from safety.";
        if (death.Killer is not { } hit)
            return "Nothing hit you in the last seconds.";
        if (hit.HPBefore < death.MaxHP * 0.5f)
            return $"You had only {100f * hit.HPBefore / Math.Max(1, death.MaxHP):f0}% health left when it hit. A heal or a defensive skill would have helped.";
        if (hit.Amount >= death.MaxHP)
            return "It hits for more than your full health. It has to be avoided, shared or taken with a strong defensive skill.";
        return "The plugin didn't see it coming. A replay of the fight would help to add it.";
    }
}

using System.IO;

namespace BossMod.Survival;

// compares what was expected with what really happened: how early the player has to be out of an area so that the server agrees
public sealed class Tuning : IDisposable
{
    // Early: how long before the expected hit the player left; Cushion: the part of it that is already counted for ping and server
    public readonly record struct Outcome(float Early, float Cushion, bool Hit);

    public sealed class Content
    {
        public List<Outcome> Outcomes { get; init; } = []; // latest last
        public List<float> Delays { get; init; } = []; // how much later than expected the attacks landed
    }

    private sealed class Watched
    {
        public ActionID Action;
        public DateTime Expected;
        public DateTime LastInside;
        public float Cushion;
        public bool Ignore; // an area to stand in rather than one to leave
    }

    public const int Needed = 10; // this many close ones before anything is suggested
    private const int Kept = 60;
    private const float Close = 2; // who left earlier than this says nothing about the limit
    private const float OnTime = 1.5f; // later than this it is another attack
    private const float Reserve = 0.15f;
    private const float Probe = 0.1f; // how much to try less if nothing ever hit
    private const float TooEarly = 1;
    private const float StillInside = 0.1f; // some frames, in case it doesn't run smoothly
    private const float FarAway = 300;
    public const float MaxMargin = 2;

    private readonly WorldState _ws;
    private readonly AIHints _hints;
    private readonly SurvivalConfig _config;
    private readonly FileInfo? _store;
    private readonly EventSubscriptions _subscriptions;
    private readonly Content _content;
    private readonly Dictionary<ulong, Watched> _watched = [];
    private bool _modified;

    public Tuning(WorldState ws, AIHints hints, ConfigRoot configRoot, FileInfo? store = null)
    {
        _ws = ws;
        _hints = hints;
        _config = configRoot.Get<SurvivalConfig>();
        _store = store;
        var saved = Store.Load<Content>(store);
        _content = new()
        {
            Outcomes = [.. (saved.Outcomes ?? []).Where(o => o.Early is >= 0 and <= Close && o.Cushion is >= 0 and <= Close).TakeLast(Kept)],
            Delays = [.. (saved.Delays ?? []).Where(d => Math.Abs(d) <= OnTime).TakeLast(Kept)]
        };
        _subscriptions = new
        (
            ws.Actors.CastEvent.Subscribe(OnCastEvent),
            ws.CurrentZoneChanged.Subscribe(_ => Leave())
        );
    }

    public void Dispose()
    {
        _subscriptions.Dispose();
        Save();
    }

    public List<Outcome> Outcomes => _content.Outcomes;
    public int Escapes => _content.Outcomes.Count(o => !o.Hit);
    public int Hits => _content.Outcomes.Count(o => o.Hit);
    public float? Delay => _content.Delays.Count < 5 ? null : _content.Delays.Order().ElementAt(_content.Delays.Count / 2);
    public float? Suggestion => Suggest(_content.Outcomes, _config.StepOutMargin);

    // has to run while the hints of the frame are complete
    public void Update()
    {
        if (_ws.Party.Player() is not { IsDead: false } player || _ws.IsPvPArea)
        {
            _watched.Clear();
            return;
        }

        foreach (var (shape, activation, source) in _hints.ForbiddenZones)
        {
            if (source == 0 || activation <= _ws.CurrentTime || !shape.Check(player.Position))
                continue;
            if (!_watched.TryGetValue(source, out var w) || Math.Abs((w.Expected - activation).TotalSeconds) > 0.5)
            {
                if (_ws.Actors.Find(source) is not { IsAlly: false, CastInfo: { } cast })
                    continue;
                _watched[source] = w = new() { Action = cast.Action, Ignore = shape.Check(player.Position + new WDir(FarAway, 0)) && shape.Check(player.Position - new WDir(FarAway, 0)) };
            }
            w.Expected = activation;
            w.LastInside = _ws.CurrentTime;
            w.Cushion = Pathfinding.NavigationDecision.CushionFromRTT(_ws.Network.LastRTT);
        }

        if (_config.TuneMargin && Suggestion is { } margin && Math.Abs(margin - _config.StepOutMargin) > 0.01f)
        {
            _config.StepOutMargin = margin;
            _config.Modified.Fire();
        }
    }

    private void OnCastEvent(Actor source, ActorCastEvent ev)
    {
        if (!_watched.TryGetValue(source.InstanceID, out var w) || w.Action != ev.Action)
            return;
        _watched.Remove(source.InstanceID);
        var delay = (float)(_ws.CurrentTime - w.Expected).TotalSeconds;
        if (w.Ignore || Math.Abs(delay) > OnTime || _ws.Party.Player() is not { } player)
            return;

        Add(_content.Delays, MathF.Round(delay, 3));
        var early = (float)(w.Expected - w.LastInside).TotalSeconds;
        // whoever was still inside at the end didn't get out at all, and that says nothing about the timing
        if (early is > StillInside and < Close)
            Add(_content.Outcomes, new(MathF.Round(early, 3), MathF.Round(w.Cushion, 3), ev.Targets.Any(t => t.ID == player.InstanceID)));
    }

    private void Add<T>(List<T> list, T value)
    {
        list.Add(value);
        if (list.Count > Kept)
            list.RemoveAt(0);
        _modified = true;
    }

    // null as long as too little is known, or if nothing has to change
    public static float? Suggest(List<Outcome> outcomes, float current)
    {
        // counted from what the cushion covers already, so that a change of the ping doesn't matter
        // somebody who left a full second earlier than needed and was hit anyway stood in an area that is larger than we thought; more time doesn't help
        var hits = outcomes.Where(o => o.Hit).Select(o => o.Early - o.Cushion).Where(e => e < TooEarly).OrderDescending().ToList();

        // one odd hit, for example during a lag, must not decide anything
        if (hits.Count > 1 && outcomes.Count >= Needed && Math.Min(hits[1] + Reserve, MaxMargin) is var needed && needed > current + 0.05f)
            return MathF.Round(needed, 2);

        // it can be a bit less if enough of those who left as late as the setting allows got away; but never into what has hit before
        var less = MathF.Round(current - Probe, 2);
        var close = outcomes.Count(o => !o.Hit && o.Early - o.Cushion <= current + Probe);
        return less >= 0 && close >= Needed && (hits.Count == 0 || less >= hits[0] + Reserve) ? less : null;
    }

    private void Leave()
    {
        _watched.Clear();
        Save();
    }

    private void Save()
    {
        if (!_modified)
            return;
        _modified = false;
        Store.Save(_store, _content);
    }

    public void Forget()
    {
        _content.Outcomes.Clear();
        _content.Delays.Clear();
        _modified = true;
        Save();
    }
}

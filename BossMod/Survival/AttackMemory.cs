using System.IO;
using System.Text.Json.Serialization;

namespace BossMod.Survival;

// what attacks did to the party before: how hard they hit and how far they push
public sealed class AttackMemory(FileInfo? store = null)
{
    public enum PushKind
    {
        Away, // from the origin of the attack
        Forward, // the way the enemy faces
        Left,
        Right,
        Towards, // pulled in
    }

    // Near: how close a pull brings the player at most
    public readonly record struct Push(PushKind Kind, float Distance, float Near = 0)
    {
        public bool IsPlausible => Enum.IsDefined(Kind) && Distance is > 0 and <= MaxPush && Near is >= 0 and <= MaxPush;
    }

    // where a debuff came off: at an object, or at a spot of the arena if there was nothing
    // State: what the object looked like then; Dwell: how many seconds it took at least
    public readonly record struct CurePlace(uint Object, ushort State, uint Zone, float X, float Z, float Dwell, int Seen = 1, int Failed = 0)
    {
        [JsonIgnore] public bool IsPlausible => (Object != 0 || Zone != 0) && float.IsFinite(X) && float.IsFinite(Z) && Dwell is >= 0 and <= MaxDwell && Seen is > 0 and <= MaxSeen && Failed is >= 0 and <= MaxSeen;
        [JsonIgnore] public bool IsTrusted => Seen > Failed && (Object != 0 || Seen >= 2); // a spot without anything on it can be a coincidence

        public bool IsSame(in CurePlace other) => Object != 0 ? Object == other.Object : other.Object == 0 && Zone == other.Zone && new WDir(X - other.X, Z - other.Z).LengthSq() < SameSpot * SameSpot;
    }

    public sealed class Content
    {
        // the largest share of the full health that it took lately, by action; tanks take a lot less, so they are kept apart
        public Dictionary<uint, float> Damage { get; init; } = [];
        public Dictionary<uint, float> TankDamage { get; init; } = [];
        public Dictionary<uint, Push> Pushes { get; init; } = [];
        public Dictionary<uint, List<CurePlace>> Cures { get; init; } = []; // by status
        public Dictionary<uint, uint> Covers { get; init; } = []; // behind which object an attack doesn't reach
        public Dictionary<uint, float> Falloffs { get; init; } = []; // at which distance an attack stops hurting a lot
    }

    public const int MaxEntries = 5000;
    private const float MaxPush = 60;
    private const float MaxShare = 20;
    public const float MaxDwell = 15;
    private const float Fading = 0.05f; // how much of the difference is forgotten each time an attack hits less hard
    private const int MaxSeen = 1000;
    private const int MaxPlaces = 8;
    private const float SameSpot = 3;
    private const float MaxFalloff = 60;

    private const int SmallerHits = 12; // so many hits in a row that are a lot smaller are no coincidence

    private bool _modified;
    private readonly Dictionary<(uint Action, bool Tank), (int Times, float Largest)> _smaller = [];

    public int Count => Known.Damage.Count + Known.TankDamage.Count + Known.Pushes.Count + Known.Covers.Count + Known.Falloffs.Count + CureCount;
    public int CureCount => Known.Cures.Values.Sum(places => places.Count);
    public Content Known { get; } = Clean(Store.Load<Content>(store));

    // the share of the full health; null if it never hit anybody yet
    public float? ExpectedShare(uint action, bool tank)
        => (tank ? Known.TankDamage : Known.Damage).TryGetValue(action, out var share) ? share : null;

    public Push? PushOf(uint action) => Known.Pushes.TryGetValue(action, out var push) ? push : null;

    public uint? CoverFrom(uint action) => Known.Covers.TryGetValue(action, out var cover) ? cover : null;
    public float? FalloffOf(uint action) => Known.Falloffs.TryGetValue(action, out var distance) ? distance : null;
    public List<CurePlace> CuresOf(uint status) => Known.Cures.TryGetValue(status, out var places) ? places : [];

    // it killed without showing damage
    public void ObserveKill(uint action, bool tank) => Raise(tank ? Known.TankDamage : Known.Damage, action, MaxShare);

    public bool IsKiller(uint action) => Known.Damage.GetValueOrDefault(action) >= MaxShare;

    // somebody survived it after all; the real damage is learned again
    public void NoKiller(uint action) => _modified |= Known.Damage.Remove(action);

    public void ObserveCover(uint action, uint cover)
    {
        if (cover == 0 || Known.Covers.TryGetValue(action, out var known) && known == cover || Known.Covers.Count >= MaxEntries)
            return;
        Known.Covers[action] = cover;
        _modified = true;
    }

    public void NoFalloff(uint action) => _modified |= Known.Falloffs.Remove(action);

    public void NoCover(uint action) => _modified |= Known.Covers.Remove(action);

    public void ObserveFalloff(uint action, float distance)
    {
        distance = MathF.Round(distance, 1);
        // somebody stood closer and was fine, or the first time was too optimistic
        if (distance is not (> 0 and <= MaxFalloff) || Known.Falloffs.TryGetValue(action, out var known) && known == distance || Known.Falloffs.Count >= MaxEntries)
            return;
        Known.Falloffs[action] = distance;
        _modified = true;
    }

    public void ObserveCure(uint status, in CurePlace place)
    {
        if (!place.IsPlausible || !Known.Cures.ContainsKey(status) && Known.Cures.Count >= MaxEntries)
            return;
        var places = Known.Cures.TryGetValue(status, out var known) ? known : Known.Cures[status] = [];
        for (var i = 0; i < places.Count; ++i)
        {
            if (!places[i].IsSame(place))
                continue;
            places[i] = places[i] with { State = place.State, Dwell = Math.Min(places[i].Dwell, place.Dwell), Seen = Math.Min(places[i].Seen + 1, MaxSeen) };
            _modified = true;
            return;
        }
        if (places.Count < MaxPlaces)
        {
            places.Add(place);
            _modified = true;
        }
    }

    // stood there long enough and nothing happened
    public void CureFailed(uint status, CurePlace place)
    {
        if (!Known.Cures.TryGetValue(status, out var places) || places.FindIndex(p => p.IsSame(place)) is var i && i < 0)
            return;
        places[i] = places[i] with { Failed = Math.Min(places[i].Failed + 1, MaxSeen) };
        _modified = true;
    }

    public void ObserveDamage(uint action, bool tank, int amount, uint maxHP)
    {
        if (amount <= 0 || maxHP <= 0)
            return;
        var shares = tank ? Known.TankDamage : Known.Damage;
        var share = (float)amount / maxHP;
        // better gear and more levels make the same attack smaller; a lot smaller means a shield or a defensive skill, which says nothing
        // unless it happens every time
        if (!shares.TryGetValue(action, out var known) || known >= MaxShare || share >= known / 2)
        {
            _smaller.Remove((action, tank));
        }
        else
        {
            var (times, largest) = _smaller.GetValueOrDefault((action, tank));
            (times, largest) = (times + 1, Math.Max(largest, share));
            if (times < SmallerHits)
            {
                _smaller[(action, tank)] = (times, largest);
                return;
            }
            _smaller.Remove((action, tank));
            shares[action] = MathF.Round(largest, 2);
            _modified = true;
            return;
        }
        if (known < MaxShare && share < known)
        {
            shares[action] = known - (known - share) * Fading;
            _modified = true;
            return;
        }
        Raise(shares, action, share);
    }

    // more than usual, because the player carried a debuff for that; still better than knowing nothing
    public void ObserveWeakened(uint action, bool tank, int amount, uint maxHP)
    {
        if (!(tank ? Known.TankDamage : Known.Damage).ContainsKey(action))
            ObserveDamage(action, tank, amount, maxHP);
    }

    public void ObservePush(uint action, Push push)
    {
        if (!push.IsPlausible || Known.Pushes.TryGetValue(action, out var known) && known == push || Known.Pushes.Count >= MaxEntries)
            return;
        Known.Pushes[action] = push;
        _modified = true;
    }

    public void Merge(Content? other)
    {
        if (other == null)
            return;
        other = Clean(other);
        foreach (var (action, share) in other.Damage)
            Raise(Known.Damage, action, share);
        foreach (var (action, share) in other.TankDamage)
            Raise(Known.TankDamage, action, share);
        foreach (var (action, push) in other.Pushes)
            if (!Known.Pushes.ContainsKey(action)) // what we have seen ourselves counts more
                ObservePush(action, push);
        foreach (var (action, cover) in other.Covers)
            if (!Known.Covers.ContainsKey(action))
                ObserveCover(action, cover);
        foreach (var (action, distance) in other.Falloffs)
            if (!Known.Falloffs.ContainsKey(action))
                ObserveFalloff(action, distance);
        foreach (var (status, places) in other.Cures)
            foreach (var place in places)
                if (!CuresOf(status).Any(p => p.IsSame(place)))
                    ObserveCure(status, place);
    }

    public AttackMemory Copy()
    {
        var copy = new AttackMemory();
        copy.Merge(Known);
        return copy;
    }

    public void Save()
    {
        if (!_modified)
            return;
        _modified = false;
        Store.Save(store, Known);
    }

    public void Forget()
    {
        Known.Damage.Clear();
        Known.TankDamage.Clear();
        Known.Pushes.Clear();
        Known.Cures.Clear();
        Known.Covers.Clear();
        Known.Falloffs.Clear();
        _modified = true;
        Save();
    }

    private void Raise(Dictionary<uint, float> shares, uint action, float share)
    {
        share = MathF.Round(share, 2);
        var known = shares.GetValueOrDefault(action);
        if (share <= known || known == 0 && shares.Count >= MaxEntries)
            return;
        shares[action] = Math.Min(share, MaxShare);
        _modified = true;
    }

    // the file can be edited, and others can send us their knowledge
    private static Content Clean(Content content)
    {
        return new()
        {
            Damage = Shares(content.Damage),
            TankDamage = Shares(content.TankDamage),
            Pushes = (content.Pushes ?? []).Where(p => p.Value.IsPlausible).Take(MaxEntries).ToDictionary(),
            Covers = (content.Covers ?? []).Where(c => c.Value != 0).Take(MaxEntries).ToDictionary(),
            Falloffs = (content.Falloffs ?? []).Where(f => f.Value is > 0 and <= MaxFalloff).Take(MaxEntries).ToDictionary(),
            Cures = (content.Cures ?? []).Where(c => c.Value != null).Take(MaxEntries).Select(c => (c.Key, Places: c.Value.Where(p => p.IsPlausible).Take(MaxPlaces).ToList())).Where(c => c.Places.Count > 0).ToDictionary(c => c.Key, c => c.Places)
        };

        static Dictionary<uint, float> Shares(Dictionary<uint, float>? shares) => (shares ?? []).Where(d => d.Value is > 0 and <= MaxShare).Take(MaxEntries).ToDictionary();
    }

    // null for effects that don't move anybody or can't be told in advance
    public static Push? Read(in ActionEffect effect)
    {
        switch (effect.Type)
        {
            case ActionEffectType.Knockback:
                if (Service.LuminaRow<Lumina.Excel.Sheets.Knockback>(effect.Value) is not { } data)
                    return null;
                PushKind? kind = (KnockbackDirection)data.Direction switch
                {
                    KnockbackDirection.AwayFromSource => PushKind.Away,
                    KnockbackDirection.SourceForward => PushKind.Forward,
                    KnockbackDirection.SourceLeft => PushKind.Left,
                    KnockbackDirection.SourceRight => PushKind.Right,
                    _ => null
                };
                return kind != null ? new(kind.Value, data.Distance + effect.Param0) : null;
            case ActionEffectType.Attract1:
            case ActionEffectType.Attract2:
                return Service.LuminaRow<Lumina.Excel.Sheets.Attract>(effect.Value) is { } pull ? new(PushKind.Towards, pull.MaxDistance, Math.Max(0, (int)pull.MinRemainingDistance)) : null;
            case ActionEffectType.AttractCustom1:
            case ActionEffectType.AttractCustom2:
            case ActionEffectType.AttractCustom3:
                return new(PushKind.Towards, effect.Value, effect.Param1);
            default:
                return null;
        }
    }

    // everywhere the push would lead from into one of the dangers; without a shape it reaches everybody
    public static Sdf BadStarts(Push push, AOEShape? shape, WPos origin, Angle rotation, Sdf[] dangers) => Sdf.Discrete(from =>
    {
        var to = Landing(push, from, origin, rotation);
        var bad = VBool.Zero;
        foreach (var danger in dangers)
            bad |= danger.Distance(to) < 0;
        return bad & (shape?.Check(from, origin, rotation) ?? VBool.AllBitsSet);
    });

    public static WVec Landing(Push push, WVec from, WPos origin, Angle rotation)
    {
        var away = from - origin;
        var distance = away.Length();
        return push.Kind switch
        {
            PushKind.Away => from + away.Normalized() * VV.Create(push.Distance),
            PushKind.Towards => from + away.Normalized() * -VV.Clamp(distance - VV.Create(push.Near), VFloat.Zero, VV.Create(push.Distance)),
            PushKind.Left => from + new WVec(push.Distance * rotation.ToDirection().OrthoL()),
            PushKind.Right => from + new WVec(push.Distance * rotation.ToDirection().OrthoR()),
            _ => from + new WVec(push.Distance * rotation.ToDirection()),
        };
    }
}

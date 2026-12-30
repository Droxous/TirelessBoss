using System.IO;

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

    public sealed class Content
    {
        // the largest share of the full health that it took, by action; tanks take a lot less, so they are kept apart
        public Dictionary<uint, float> Damage { get; init; } = [];
        public Dictionary<uint, float> TankDamage { get; init; } = [];
        public Dictionary<uint, Push> Pushes { get; init; } = [];
    }

    public const int MaxEntries = 5000;
    private const float MaxPush = 60;
    private const float MaxShare = 20;

    private bool _modified;

    public int Count => Known.Damage.Count + Known.TankDamage.Count + Known.Pushes.Count;
    public Content Known { get; } = Clean(Store.Load<Content>(store));

    // the share of the full health; null if it never hit anybody yet
    public float? ExpectedShare(uint action, bool tank)
        => (tank ? Known.TankDamage : Known.Damage).TryGetValue(action, out var share) ? share : null;

    public Push? PushOf(uint action) => Known.Pushes.TryGetValue(action, out var push) ? push : null;

    public void ObserveDamage(uint action, bool tank, int amount, uint maxHP)
    {
        if (amount > 0 && maxHP > 0)
            Raise(tank ? Known.TankDamage : Known.Damage, action, (float)amount / maxHP);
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
            Pushes = (content.Pushes ?? []).Where(p => p.Value.IsPlausible).Take(MaxEntries).ToDictionary()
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

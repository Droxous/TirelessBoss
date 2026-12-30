namespace BossMod.Survival;

// an attack that is being cast and takes more health than the player has left
public readonly record struct LethalHit(ulong Source, ActionID Action, DateTime At)
{
    public const float SameTime = 0.45f; // modules count the 0.3 seconds that enemies take longer than their cast bar

    public bool Everybody { get; init; } // too large to walk out of
    public bool AtPlayer { get; init; } // aimed at the player, no matter where they stand
    public bool Enrage { get; init; } // the enemy has to die before
    public bool Interruptible { get; init; }
}

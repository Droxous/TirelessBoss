namespace BossMod.Services;

public interface IMovementOverride
{
    bool IsMoving();
    bool IsMoveRequested();
    bool IsForceUnblocked();

    WDir UserMove { get; }

    // true while the player steers with keys that move the character relative to where it faces
    bool TurningChangesCourse { get; }
}

internal sealed class MockMovementOverride : IMovementOverride
{
    public bool IsMoving() => false;
    public bool IsMoveRequested() => false;
    public bool IsForceUnblocked() => false;

    public WDir UserMove => default;
    public bool TurningChangesCourse => false;
}

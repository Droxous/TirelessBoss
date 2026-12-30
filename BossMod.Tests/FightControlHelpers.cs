namespace BossMod.Autorotation.MiscAI;

// stand-ins with the names of the real helpers, which are in another assembly
internal sealed class Walker(RotationModuleManager manager, Actor player, List<string> ran) : RotationModule(manager, player)
{
    public override void Execute(StrategyValues strategy, ref Actor? primaryTarget, float estimatedAnimLockDelay, bool isMoving) => ran.Add($"Walker:{Hints.GoalZones.Count}");
}

internal sealed class AutoTarget(RotationModuleManager manager, Actor player, List<string> ran) : RotationModule(manager, player)
{
    public override void Execute(StrategyValues strategy, ref Actor? primaryTarget, float estimatedAnimLockDelay, bool isMoving) => ran.Add($"AutoTarget:{Hints.GoalZones.Count}");
}

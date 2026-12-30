using BossMod.Survival;

namespace BossMod.Autorotation;

// whoever fights from afar can't hit an enemy behind a corner, and nobody walks there because the distance is fine
// looks for the closest spot from which the target can be seen
public sealed class SightFinder(Func<Vector3, Vector3, bool> isBlocked)
{
    private const float Patience = 1; // the enemy may be walking around the corner itself
    private const float Interval = 2; // looking for walls takes time
    private const int MostSpots = 2500;
    private const int Step = 2; // cells of the map from one spot to the next
    private const float Eyes = 2;
    private const float Weight = 5; // more than any distance or side is worth

    private ulong _target;
    private DateTime _since;
    private DateTime _next;

    public WPos? Spot { get; private set; }

    public void AddGoal(AIHints hints, DateTime now, Actor player, Actor? target)
    {
        if (target is not { IsAlly: false, IsDead: false, Visibility: Visibility.Blocked } || !player.InCombat || SurvivalGuard.Reach(player) < 10)
        {
            (_target, Spot) = (0, null);
            return;
        }

        if (_target != target.InstanceID)
            (_target, _since, _next, Spot) = (target.InstanceID, now, default, null);
        if ((now - _since).TotalSeconds < Patience)
            return;
        if (now >= _next)
        {
            _next = now.AddSeconds(Interval);
            Spot = Find(hints, player, target);
        }
        if (Spot is { } spot)
            hints.GoalZones.Add(AIHints.GoalSingleTarget(spot, 1, Weight));
    }

    // goes over the ground in circles around the player, so the first spot is the closest one to walk to
    private WPos? Find(AIHints hints, Actor player, Actor target)
    {
        var (map, rect) = hints.PathfindMapObstacles;
        if (map == null)
            return null;
        var eyes = target.Position.ToVec3(target.PosRot.Y + Eyes);
        var range = SurvivalGuard.Reach(player) + target.HitboxRadius;
        var open = new Queue<(int X, int Z)>();
        var seen = new HashSet<(int X, int Z)> { (0, 0) };
        open.Enqueue((0, 0));
        for (var i = 0; i < MostSpots && open.TryDequeue(out var spot); ++i)
        {
            var at = player.Position + new WDir(spot.X, spot.Z) * (Step * map.PixelSize);
            if (i > 0 && (at - target.Position).LengthSq() <= range * range && !isBlocked(at.ToVec3(player.PosRot.Y + Eyes), eyes))
                return at;
            Visit(spot.X + 1, spot.Z);
            Visit(spot.X - 1, spot.Z);
            Visit(spot.X, spot.Z + 1);
            Visit(spot.X, spot.Z - 1);
        }
        return null;

        void Visit(int x, int z)
        {
            if (!seen.Add((x, z)))
                return;
            var at = player.Position + new WDir(x, z) * (Step * map.PixelSize);
            if (!hints.PathfindMapBounds.Contains(at - hints.PathfindMapCenter))
                return;
            var cell = (at - hints.PathfindMapCenter) / map.PixelSize;
            var cx = (int)MathF.Floor(cell.X) + (rect.Left + rect.Right) / 2;
            var cz = (int)MathF.Floor(cell.Z) + (rect.Top + rect.Bottom) / 2;
            if (cx >= 0 && cz >= 0 && cx < map.Width && cz < map.Height && !map[cx, cz])
                open.Enqueue((x, z));
        }
    }
}

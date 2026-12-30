namespace BossMod.Tests;

// small helpers to set up a fight
internal static class World
{
    public static readonly DateTime Now = new(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public static Actor Player(Class job, float x, float z, float facingDegrees = 0) => new(1, 0, 0, 0, "Player", 0, ActorType.Player, job, 100, new(x, 0, z, facingDegrees.Degrees().Rad), 0.5f, new(100000, 100000, 0, 10000, 10000), true, true);

    public static Actor Boss(float x = 0, float z = 0, float hitbox = 5) => new(2, 0, 2, 0, "Boss", 0, ActorType.Enemy, Class.None, 100, new(x, 0, z, 0), hitbox, new(1000000, 1000000, 0, 0, 0));

    public static AIHints Hints(float arena = 20) => new() { PathfindMapBounds = new ArenaBoundsCircle(arena), PathfindMapCenter = default };

    public static DateTime In(float seconds) => Now.AddSeconds(seconds);
}

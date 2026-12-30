using BossMod.Pathfinding;
using Dalamud.Game.ClientState;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Ipc.Exceptions;
using Dalamud.Plugin.Services;
using Microsoft.Extensions.Hosting;
using System.Threading;
using System.Threading.Tasks;

namespace BossMod.Services;

internal sealed class AutoBitmapService(
    IDalamudPluginInterface dalamud,
    ICondition condition,
    IClientState clientState,
    IFramework framework,
    WorldState world,
    ObstacleMapManager obstacles,
    IPluginLog logger
) : IHostedService
{
    private readonly DeveloperConfig config = Service.Config.Get<DeveloperConfig>();
    public bool Paused;
    private Exception? LastException;

    private readonly ICallGateSubscriber<bool> isReady = dalamud.GetIpcSubscriber<bool>("vnavmesh.Nav.IsReady");
    private readonly ICallGateSubscriber<Vector3, float, bool, bool> isPointOnMesh = dalamud.GetIpcSubscriber<Vector3, float, bool, bool>("vnavmesh.Query.Mesh.IsPointOnMesh");

    // Tireless Navigation doesn't tell beforehand whether its map is ready and whether we stand on it, so it isn't asked on every frame
    private static readonly TimeSpan RequestInterval = TimeSpan.FromSeconds(2);
    private DateTime nextRequest;

    // the plugin that makes the maps may be updated or reloaded right now
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(30);

    // a fight in the open world stays close to where it begins, and a small map is ready much sooner
    private const float FullRadius = 2048;
    private const float FightRadius = 80;
    private const float Nearby = 30;
    private const float Slope = 0.3f; // more than that in one frame is a fall

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        framework.Update += Update;
        clientState.ZoneInit += ZoneInit;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        framework.Update -= Update;
        clientState.ZoneInit -= ZoneInit;
    }

    void Update(IFramework framework)
    {
        if (Paused || world.Party.Player() is not { } player || !config.AutoBitmaps)
            return;

        unsafe
        {
            // vnav isn't reliable in housing zones and there's not really a reason to have bitmaps there anyway
            // TODO isn't there a oneliner for this?
            if (FFXIVClientStructs.FFXIV.Client.Game.GameMain.Instance()->CurrentTerritoryIntendedUseId is FFXIVClientStructs.FFXIV.Client.Enums.TerritoryIntendedUse.HousingIndoor or FFXIVClientStructs.FFXIV.Client.Enums.TerritoryIntendedUse.HousingOutdoor)
                return;
        }

        // scorched earth approach: if player is moving vertically, assume we can't trust their position
        // this covers jumping and clientpaths, as well as some annoying edge cases that don't show up anywhere else: walking off the boat in ihuykatumu (during which IsJumping() returns false), walking off of any wall-less arena (which puts you into condition 47, not Jumping), etc
        // Tireless Navigation checks itself whether there is ground at this height, so a slope is no problem there
        var tireless = obstacles.UsesTirelessNavigation;
        if (tireless ? Math.Abs(player.PosRot.Y - player.PrevPosRot.Y) > Slope : player.PosRot.Y != player.PrevPosRot.Y)
            return;

        // try to do nothing if player is in any state that isn't "standing on the ground"
        if (condition.Any(ConditionFlag.BetweenAreas, ConditionFlag.BetweenAreas51, ConditionFlag.OccupiedInCutSceneEvent, ConditionFlag.OccupiedInQuestEvent, ConditionFlag.InFlight, ConditionFlag.Diving, ConditionFlag.Jumping, (ConditionFlag)47, ConditionFlag.DutyRecorderPlayback))
            return;

        var insertAtFront = false;

        var (entry, data) = obstacles.Find(player.PosRot.XYZ());
        if (entry != null && data != null)
        {
            if (ObstacleMapManager.IsDeepInWall(entry, data, player.PosRot.XYZ()))
                // we are probably standing on an isolated landmass that is within the current map's bounding box
                // we should try to generate a new map from player's current position and make it higher priority (assumption is that this area has a smaller bounding box)
                insertAtFront = true;
            else
                // standing in normal part of map, everything is fine
                return;
        }

        // these maps are smaller, so in the open world there would be hundreds of them; there one for the running fight is enough
        var keep = world.CurrentCFCID != 0 || !tireless;
        if (DateTime.UtcNow < nextRequest)
            return;
        if (tireless)
        {
            if (obstacles.IsOffGround(player.PosRot.XYZ()) || !keep && !player.InCombat && !IsFightNear(player))
                return;
            nextRequest = DateTime.UtcNow + RequestInterval;
        }
        else if (!IsReadyForVnavmesh(player))
        {
            return;
        }

        try
        {
            obstacles.GenerateMap(player.PosRot.XYZ(), keep ? FullRadius : FightRadius, keep, insertAtFront);
        }
        catch (Exception ex) when (tireless)
        {
            if (LastException == null)
                logger.Warning(ex, "Unable to make an obstacle map, trying again soon");
            LastException = ex;
            nextRequest = DateTime.UtcNow + RetryInterval;
        }
        catch (Exception ex)
        {
            logger.Warning(ex, "Unable to generate an obstacle map, pausing");
            Paused = true;
            LastException = ex;
        }
    }

    // the map should be there when the first attack comes
    private bool IsFightNear(Actor player)
        => world.Actors.Find(player.TargetID) is { IsAlly: false, IsDead: false, IsTargetable: true, Type: ActorType.Enemy } target && (target.Position - player.Position).LengthSq() < Nearby * Nearby;

    private bool IsReadyForVnavmesh(Actor player)
    {
        try
        {
            if (!isReady.InvokeFunc())
                return false;
        }
        catch (IpcNotReadyError ex)
        {
            if (LastException == null)
                logger.Warning(ex, "vnav is not loaded, asking again now and then");
            LastException = ex;
            nextRequest = DateTime.UtcNow + RetryInterval;
            return false;
        }

        try
        {
            // if player is standing on a little rock or at the edge of accessible ground, we want to avoid generating a bitmap every frame which just overwrites an existing one
            return isPointOnMesh.InvokeFunc(player.PosRot.XYZ(), 2, true);
        }
        catch (IpcNotReadyError ex)
        {
            logger.Warning(ex, "vnav is too old, must be >=1.2.3.8 to support auto generation");
            Paused = true;
            LastException = ex;
            return false;
        }
    }

    private void ZoneInit(ZoneInitEventArgs obj)
    {
        Paused = false;
        LastException = null;
        nextRequest = default;
    }
}

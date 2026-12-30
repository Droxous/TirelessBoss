using Autofac.Features.AttributeFilters;
using BossMod.AI;
using BossMod.Autorotation;
using BossMod.Dev;
using BossMod.Interfaces;
using BossMod.Survival;
using BossMod.UI;
using DalaMock.Host.Mediator;
using DalaMock.Shared.Interfaces;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Interface;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace BossMod.Services;

internal sealed class TickService(
    ILogger<DisposableMediatorSubscriberBase> mLogger,
    MediatorService mediator,
    [KeyFilter(Keys.ReplayDirectory)] DirectoryInfo replayDir,
    IUiBuilder uiBuilder,
    ICondition condition,
    IPluginLog logger,
    IClientState clientState,
    IFileDialogManager fileDialogManager,
    ICamera camera,
    IGameGui gameGui,
    IAmex amex,
    IMovementOverride movementOverride,
    IWorldStateGameSync wsSync,
    IHintExecutor hintExecutor,
    ConfigRoot configRoot,
    BossModuleManager bossmod,
    RotationModuleManager rotation,
    ZoneModuleManager zonemod,
    ReplayManager replayManager,
    WorldState worldstateGlobal,
    AIHintsBuilder hintsBuilder,
    SurvivalGuard survival,
    FightControl fightControl,
    AIHints hintsGlobal,
    ConfigUI globalConfigUi,
    DeathRecap recap,
    ShapeLearner learner,
    AttackMemory memory,
    Tuning tuning,
    IDalamudPluginInterface dalamud,
    IEnumerable<MainDevWindow> devWindow,
    IEnumerable<MainDebugWindow> debugWindow
) : DisposableMediatorSubscriberBase(mLogger, mediator), IHostedService
{
#nullable disable
    private BossModuleMainWindow _wndBossmod;
    private BossModuleHintsWindow _wndBossmodHints;
    private ZoneModuleWindow _wndZone;
    private ReplayManagementWindow _wndReplay;
    private UIRotationWindow _wndRotation;
    private AIWindow _wndAI;
    private MainWindow _wndMain;
    private SurvivalHud _wndHud;
    private WarningWindow _wndWarning;
#nullable restore

    private readonly WarningSound _warningSound = new();
    private TimeSpan _prevUpdateTime;
    private readonly DtrConfig _uiConfig = configRoot.Get<DtrConfig>();

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        rotation.Control = fightControl;
        Theme.LoadFonts(uiBuilder.FontAtlas);
        _wndMain = new(globalConfigUi, rotation, bossmod, hintsGlobal, survival, recap, learner, memory, tuning, _warningSound, movementOverride, replayManager.Open, () => BossModCompat.RunningOriginal(dalamud));
        _wndHud = new(worldstateGlobal, hintsGlobal, survival, camera);
        _wndWarning = new(worldstateGlobal, hintsGlobal, survival, movementOverride, _warningSound);
        _wndBossmod = new BossModuleMainWindow(bossmod, zonemod, hintsGlobal);
        _wndBossmodHints = new BossModuleHintsWindow(bossmod, zonemod, hintsGlobal);
        _wndZone = new ZoneModuleWindow(zonemod, rotation);
        _wndReplay = new ReplayManagementWindow(worldstateGlobal, bossmod, replayDir, replayManager);
        _wndRotation = new UIRotationWindow(rotation, amex);
        _wndAI = new AIWindow(rotation, MediatorService);

        if (Service.IsMock)
            configRoot.Get<ReplayManagementConfig>().ShowUI = _wndReplay.IsOpen = true;

        devWindow.FirstOrDefault()?.IsOpen = true;

        if (configRoot.Get<DeveloperConfig>().DebugWindowOpen)
            debugWindow.FirstOrDefault()?.IsOpen = true;

        // TODO: this should be in worldstate, but how?
        clientState.Logout += OnLogout;

        uiBuilder.Draw += Update;
        uiBuilder.DisableAutomaticUiHide = true;
        uiBuilder.OpenConfigUi += OpenUi;
        uiBuilder.OpenMainUi += OpenUi;

        condition.ConditionChange += OnConditionChanged;

        MediatorService.Subscribe<OpenWindow>(this, o =>
        {
            Service.WindowSystem.Windows.FirstOrDefault(w => w.GetType() == o.WindowType)?.IsOpen = true;
        });
        MediatorService.Subscribe<ToggleWindow>(this, t =>
        {
            Service.WindowSystem.Windows.FirstOrDefault(w => w.GetType() == t.WindowType)?.IsOpen ^= true;
        });
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        clientState.Logout -= OnLogout;

        uiBuilder.Draw -= Update;
        uiBuilder.OpenConfigUi -= OpenUi;
        uiBuilder.OpenMainUi -= OpenUi;

        condition.ConditionChange -= OnConditionChanged;
    }

    void Update()
    {
        var tsStart = DateTime.Now;
        var moveImminent = movementOverride.IsMoveRequested() && (!amex.Config.PreventMovingWhileCasting || movementOverride.IsForceUnblocked());

        // an error here must not leave the character running in its last direction
        var worked = Try(() => Think(moveImminent));

        var uiHidden = _uiConfig.HideWithGameUi && (gameGui.GameUiHidden || condition.Any(ConditionFlag.OccupiedInCutSceneEvent, ConditionFlag.WatchingCutscene78, ConditionFlag.WatchingCutscene));
        if (!uiHidden)
        {
            using var style = Theme.Config.AllWindows ? Theme.Push() : default;
            Service.WindowSystem.Draw();
            fileDialogManager.Draw();
        }

        if (!worked)
            hintsGlobal.Clear();
        Try(hintExecutor.Execute);

        _prevUpdateTime = DateTime.Now - tsStart;
    }

    private DateTime _nextError;

    private bool Try(Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception ex)
        {
            if (DateTime.Now > _nextError)
                logger.Error(ex, "Something went wrong in this frame");
            _nextError = DateTime.Now.AddSeconds(10);
            return false;
        }
    }

    private void Think(bool moveImminent)
    {
        camera.Update();
        wsSync.Update(_prevUpdateTime);
        bossmod.Update();
        zonemod.ActiveModule?.Update();
        fightControl.Update(worldstateGlobal.Frame.Duration);
        hintsBuilder.Update(hintsGlobal, PartyState.PlayerSlot, moveImminent);
        amex.QueueManualActions();
        rotation.Update(amex.AnimationLockDelayEstimate, movementOverride.IsMoving(), condition[ConditionFlag.DutyRecorderPlayback]);
        survival.Update();
        fightControl.RemoveJobSkills(hintsGlobal, worldstateGlobal.Party.Player());
        amex.FinishActionGather();
        recap.Update();
        tuning.Update();
        _wndHud.Track();
        _wndWarning.Track();
        wsSync.UpdateReplayState(rotation, movementOverride, hintsGlobal);
    }

    void OnConditionChanged(ConditionFlag flag, bool value)
    {
        logger.Debug($"Condition change: {flag}={value}");
    }

    void OnLogout(int type, int code)
    {
        bossmod.ForceUnload($"logout type={type}, code={code}");
        wsSync.RefreshInventory();
    }

    void OpenConfigUI(string tab = "")
    {
        MediatorService.Publish(new OpenSettingsWindow(tab));
    }

    void OpenUi() => OpenConfigUI();

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (!disposing)
            return;

        _wndAI.Dispose();
        _wndRotation.Dispose();
        _wndReplay.Dispose();
        _wndZone.Dispose();
        _wndBossmodHints.Dispose();
        _wndBossmod.Dispose();
        _wndWarning.Dispose();
        _warningSound.Dispose();
        _wndHud.Dispose();
        _wndMain.Dispose();
        Theme.DisposeFonts();
    }
}

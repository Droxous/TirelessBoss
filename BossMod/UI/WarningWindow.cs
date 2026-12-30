using BossMod.Interfaces;
using BossMod.Services;
using BossMod.Survival;
using Dalamud.Bindings.ImGui;

namespace BossMod.UI;

// large letters in the middle of the screen, for players who walk themselves
public sealed class WarningWindow : UIWindow
{
    private const ImGuiWindowFlags BaseFlags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoDocking;

    private readonly WorldState _ws;
    private readonly AIHints _hints;
    private readonly SurvivalGuard _guard;
    private readonly IMovementOverride _movement;
    private readonly WarningSound _sound;
    private readonly SurvivalConfig _config = Service.Config.Get<SurvivalConfig>();
    private Warning? _warning;
    private DateTime _warnedAbout;
    private string _warnedText = "";
    private Theme.Scope _style;

    public WarningWindow(WorldState ws, AIHints hints, SurvivalGuard guard, IMovementOverride movement, WarningSound sound) : base("Tireless Boss warning", false, new(520, 84), BaseFlags)
    {
        _ws = ws;
        _hints = hints;
        _guard = guard;
        _movement = movement;
        _sound = sound;
        IsOpen = true;
        RespectCloseHotkey = false;
        SizeCondition = ImGuiCond.Always;
        PositionCondition = ImGuiCond.FirstUseEver;
    }

    // called every frame, no matter if the window is visible
    public void Track()
    {
        _warning = null;
        if (_ws.Party.Player() is not { InCombat: true } player)
            return;
        // whoever is being moved, by us or by the AI, doesn't have to do anything
        var moved = _guard.MovesPlayer || !_movement.IsMoveRequested() && (_hints.ForcedMovement != null || _guard.WillMove);
        if (moved || _guard.Danger is { IsCure: true } or not { InDanger: true })
        {
            WarnAboutDebuffs(player, moved);
            if (moved || _warning != null)
                return;
        }
        _warning = Warning.For(_config, _guard.Danger, _guard.ExpectedShare, player.Position, _ws.Client.CameraAzimuth);
        // once for each attack, and not if the player is on the way already
        if (_warning == null || _guard.Danger.Fleeing || Math.Abs((_guard.Danger.HitAt - _warnedAbout).TotalSeconds) < 1)
            return;
        _warnedAbout = _guard.Danger.HitAt;
        if (_config.WarnSound)
            _sound.Play(_config.WarnVolume);
    }

    // nobody else can take care of these, so they show up even if the plugin moves the character
    private void WarnAboutDebuffs(Actor player, bool moved)
    {
        var debuff = _hints.Affliction;
        _warning = Warning.For(debuff, player.Position, _ws.Client.CameraAzimuth, _ws.CurrentTime) ?? Warning.For(_hints.LethalHits, _ws.CurrentTime);
        if (moved && (debuff.Spot != null || debuff.What.Kind == AfflictionKind.KeepMoving))
            _warning = null; // on the way already
        if (_warning is not { Urgent: true } urgent)
        {
            _warnedText = "";
            return;
        }
        // once for each of them; the direction in the text may change along the way
        var about = urgent.Text.Split(':')[0];
        if (about == _warnedText)
            return;
        _warnedText = about;
        if (_config.WarnSound)
            _sound.Play(_config.WarnVolume);
    }

    public override bool DrawConditions() => _config.WarnText && (_warning != null || !_config.LockWarning);

    public override void PreDraw()
    {
        var center = ImGui.GetMainViewport().GetCenter();
        Position = new(center.X - Theme.Px(260), center.Y * 0.55f);
        Flags = BaseFlags | (_config.LockWarning ? ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoBackground : 0);
        _style = Theme.Push();
        ImGui.PushStyleColor(ImGuiCol.WindowBg, Theme.Fade(Theme.Page, 0.8f));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, default(Vector2));
    }

    public override void PostDraw()
    {
        ImGui.PopStyleVar();
        ImGui.PopStyleColor();
        _style.Dispose();
    }

    public override void Draw()
    {
        var warning = _warning ?? new("Move left", 1.5f, false);
        var text = warning.SecondsLeft > 0 ? $"{warning.Text}, {warning.SecondsLeft:f1} s" : warning.Text;
        using var font = Theme.LargeFont();
        var list = ImGui.GetWindowDrawList();
        var at = ImGui.GetWindowPos() + (ImGui.GetWindowSize() - ImGui.CalcTextSize(text)) * 0.5f;
        // readable on every background
        var outline = Theme.Px(2);
        foreach (var offset in (ReadOnlySpan<Vector2>)[new(-outline, 0), new(outline, 0), new(0, -outline), new(0, outline)])
            list.AddText(at + offset, 0xE0000000, text);
        list.AddText(at, warning.Urgent ? Theme.Danger : Theme.Warning, text);
        if (_config.LockWarning)
            return;
        using var small = Theme.TextFont();
        list.AddText(ImGui.GetWindowPos() + Theme.Px(12, 6), Theme.TextMuted, "Drag me where you like, then lock me");
    }
}

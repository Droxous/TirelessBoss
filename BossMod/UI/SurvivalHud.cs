using BossMod.Interfaces;
using BossMod.Survival;
using Dalamud.Bindings.ImGui;

namespace BossMod.UI;

// a small window for the fight: how much time is left, where to go, and what is on hold
public sealed class SurvivalHud : UIWindow
{
    private const float RecentHold = 1; // a hold often lasts only a few frames; keep it readable
    private const ImGuiWindowFlags BaseFlags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoDocking;

    private readonly WorldState _ws;
    private readonly AIHints _hints;
    private readonly SurvivalGuard _guard;
    private readonly ICamera _camera;
    private readonly SurvivalConfig _config = Service.Config.Get<SurvivalConfig>();
    private (ActionID Action, HoldReason Reason, DateTime At) _held;
    private Theme.Scope _style;

    public SurvivalHud(WorldState ws, AIHints hints, SurvivalGuard guard, ICamera camera) : base("Tireless Boss status", false, new(340, 76), BaseFlags)
    {
        _ws = ws;
        _hints = hints;
        _guard = guard;
        _camera = camera;
        IsOpen = true;
        RespectCloseHotkey = false;
        SizeCondition = ImGuiCond.Always;
    }

    // called every frame, no matter if the window is visible
    public void Track()
    {
        if (_hints.HeldAction.Reason != HoldReason.None)
            _held = (_hints.HeldAction.Action, _hints.HeldAction.Reason, _ws.CurrentTime);

        if (_config.ShowExit && _guard.Danger is { InDanger: true, Exit: { } exit } danger && _ws.Party.Player() is { InCombat: true } player)
        {
            var color = ColorOf(danger.Level);
            var to = exit.ToVec3(player.PosRot.Y);
            _camera.AddLine(player.PosRot.XYZ(), to, color, 3);
            _camera.AddCircle(to, 0.5f, color, 3);
        }
        if (_config.ShowExit && _hints.Affliction.Spot is { } cure && _ws.Party.Player() is { InCombat: true } carrier)
            _camera.AddCircle(cure.ToVec3(carrier.PosRot.Y), 1, _hints.Affliction.Guess ? Theme.Warning : Theme.Good, 4);
    }

    public override bool DrawConditions()
        => _config.ShowHud && _ws.Party.Player() is { } player && (!_config.LockHud || player.InCombat && (_guard.Danger.Level != DangerLevel.Safe || IsHolding || _hints.Affliction.IsSet || _hints.LethalHits.Count > 0));

    private bool IsHolding => _held.At.AddSeconds(RecentHold) > _ws.CurrentTime;

    public override void PreDraw()
    {
        Flags = BaseFlags | (_config.LockHud ? ImGuiWindowFlags.NoInputs : 0);
        _style = Theme.Push();
        ImGui.PushStyleColor(ImGuiCol.WindowBg, Theme.Fade(Theme.Page, 0.92f));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, default(Vector2));
    }

    public override void PostDraw()
    {
        ImGui.PopStyleVar();
        ImGui.PopStyleColor();
        _style.Dispose();
    }

    private static uint ColorOf(DangerLevel level) => level switch
    {
        DangerLevel.Watch => Theme.Goal,
        DangerLevel.Leave or DangerLevel.Unavoidable => Theme.Warning,
        DangerLevel.TooLate => Theme.Danger,
        _ => Theme.Good
    };

    public override void Draw()
    {
        using var font = Theme.TextFont();
        var danger = _guard.Danger;
        var list = ImGui.GetWindowDrawList();
        var origin = ImGui.GetWindowPos();
        var size = ImGui.GetWindowSize();
        var color = ColorOf(danger.Level);
        var center = origin + new Vector2(size.Y * 0.5f, size.Y * 0.5f);
        var radius = size.Y * 0.32f;

        // the ring empties as time runs out, the arrow points to the exit
        list.AddCircle(center, radius, Theme.LineStrong, 0, Theme.Px(4));
        var share = danger.InDanger ? Math.Clamp(danger.Slack / 5, 0, 1) : 1;
        if (share > 0)
        {
            list.PathArcTo(center, radius, -MathF.PI / 2, -MathF.PI / 2 + MathF.Tau * share);
            list.PathStroke(color, ImDrawFlags.None, Theme.Px(4));
        }
        if (danger.InDanger && danger.Exit is { } exit && _ws.Party.Player() is { } player && (exit - player.Position).LengthSq() > 0.01f)
        {
            var dir = SurvivalGuard.OnScreen(exit - player.Position, _ws.Client.CameraAzimuth);
            var side = new Vector2(-dir.Y, dir.X);
            var tip = radius * 0.62f;
            list.AddTriangleFilled(center + dir * tip, center - dir * tip * 0.5f + side * tip * 0.65f, center - dir * tip * 0.5f - side * tip * 0.65f, color);
        }
        else
        {
            list.AddCircleFilled(center, Theme.Px(4), color);
        }

        var debuff = _hints.Affliction;
        var title = danger is { InDanger: true, IsCure: true } ? debuff.Name : danger.Level switch
        {
            DangerLevel.Watch => $"{danger.Slack:f1} s left here",
            DangerLevel.Leave => _guard.MovesPlayer ? "Stepping out" : "Leave now",
            DangerLevel.TooLate => "Brace yourself",
            DangerLevel.Unavoidable => $"Hit in {Math.Max(0, (danger.HitAt - _ws.CurrentTime).TotalSeconds):f1} s",
            _ => _guard.StepOut.Current switch
            {
                StepOutPlanner.Phase.Waiting => "Waiting outside",
                StepOutPlanner.Phase.Returning => "Stepping back in",
                _ => _hints.LethalHits.Count > 0 ? "Deadly attack" : debuff.IsSet ? debuff.Name : "Safe"
            }
        };
        var detail = IsHolding ? $"{_held.Action.Name()} waits: {Explain(_held.Reason)}"
            : danger is { InDanger: true, IsCure: true } ? $"{danger.ExitDistance:f1} yalms to {(debuff.Guess ? "try something" : "get rid of it")}, {Left(debuff.EndsAt):f0} s"
            : danger is { InDanger: true, Deadly: true } ? $"Deadly, {danger.ExitDistance:f1} yalms to safety"
            : danger.InDanger ? $"{danger.ExitDistance:f1} yalms to safety"
            : _hints.LethalHits.Count > 0 ? Describe(_hints.LethalHits[0])
            : debuff.IsSet ? debuff.EndsAt == DateTime.MaxValue ? Capital(debuff.What.Todo) : $"{Capital(debuff.What.Todo)}, {Left(debuff.EndsAt):f0} s"
            : !_config.LockHud ? "Drag me where you like, then lock me" : "";

        var x = origin.X + size.Y + Theme.Px(2);
        var line = ImGui.GetTextLineHeight();
        var y = origin.Y + (detail.Length > 0 ? size.Y * 0.5f - line - Theme.Px(1) : (size.Y - line) * 0.5f);
        using (Theme.StrongFont())
            list.AddText(new(x, y), Theme.Text, title);
        if (detail.Length > 0)
            list.AddText(new(x, y + line + Theme.Px(2)), IsHolding ? Theme.Current.Main : Theme.TextMuted, detail);
    }

    private double Left(DateTime at) => Math.Max(0, (at - _ws.CurrentTime).TotalSeconds);

    private static string Capital(string text) => char.ToUpperInvariant(text[0]) + text[1..];

    private string Describe(in LethalHit hit) => $"{hit.Action.Name()} in {Left(hit.At):f1} s{(hit.Interruptible ? ", interrupt it" : hit.Enrage ? ", kill it first" : hit.AtPlayer ? ", aimed at you" : "")}";

    private static string Explain(HoldReason reason) => reason switch
    {
        HoldReason.RootsYou => "roots you",
        HoldReason.CastTooLong => "cast too long",
        HoldReason.BackSoon => "back in reach soon",
        _ => "turns you back"
    };
}

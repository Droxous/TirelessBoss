using BossMod.Autorotation;
using BossMod.Survival;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace BossMod.UI;

internal sealed class HomePage(RotationModuleManager rotation, BossModuleManager bossmods, SurvivalGuard guard, Func<string?> runningOriginal, Action<string> show)
{
    private readonly BossModuleConfig _radar = Service.Config.Get<BossModuleConfig>();
    private readonly SurvivalConfig _survival = Service.Config.Get<SurvivalConfig>();
    private readonly AutorotationConfig _autorotation = Service.Config.Get<AutorotationConfig>();
    private string? _original;
    private DateTime _nextCheck;

    public void Draw()
    {
        if (DateTime.Now >= _nextCheck)
        {
            _original = runningOriginal();
            _nextCheck = DateTime.Now.AddSeconds(5);
        }

        Widgets.Heading("Home", "What the plugin does for you right now.");
        if (_original != null)
            Widgets.Notice(FontAwesomeIcon.ExclamationTriangle, Theme.Warning, $"{_original} is running too",
                "Both plugins press your buttons and move your character, and they get in each other's way. Turn one of them off in the plugin installer. Your settings were copied when Tireless Boss started for the first time.");

        DrawState();
        DrawRotation();
        DrawSwitches();
    }

    private void DrawState()
    {
        var danger = guard.Danger;
        var player = rotation.Player;
        var (color, title) = danger.Level switch
        {
            DangerLevel.Watch => (Theme.Goal, danger.TimeToHit > 0 ? $"You have {danger.Slack:f1} seconds left here" : "Leave this area"),
            DangerLevel.Leave => (Theme.Warning, "Leave now"),
            DangerLevel.TooLate => (Theme.Danger, "This will hit you"),
            DangerLevel.Unavoidable => (Theme.Warning, "A hit is coming that can't be avoided"),
            _ => (Theme.Good, player == null ? "Not logged in" : player.InCombat ? "You are safe where you stand" : "Nothing to worry about"),
        };
        using var card = Widgets.Card(color);
        using (Theme.StrongFont())
            Widgets.CardText(title, Theme.Text);

        var module = bossmods.ActiveModule;
        var fight = module != null ? $"{module.PrimaryActor.Name} is supported, the radar shows its mechanics."
            : player?.InCombat == true ? "There is no module for this fight. Attacks are recognised by their indicator, their shape and what was learned before."
            : "As soon as a supported boss is close, its module loads by itself.";
        Widgets.CardText(fight, Theme.TextMuted);
    }

    private void DrawRotation()
    {
        Widgets.Section("Rotation");
        using var card = Widgets.Card();
        if (rotation.IsForceDisabled)
            Widgets.CardText("Everything is stopped. Press Resume at the top to go on.", Theme.Warning);
        else if (rotation.Control?.Owner is { } owner)
            Widgets.CardText($"{owner} attacks, heals and uses defensive skills. Tireless Boss moves you and keeps you out of danger.", Theme.Good);
        else if (rotation.Presets.Count == 0)
            Widgets.CardText("You press all buttons yourself. Pick a preset to have it done for you.", Theme.TextMuted);
        else
            Widgets.CardText($"Active: {rotation.PresetNames}", Theme.TextMuted);

        var right = ImGui.GetCursorScreenPos().X + Widgets.CardWidth;
        var first = true;
        foreach (var preset in rotation.Database.Presets.AllPresets)
        {
            var width = ImGui.CalcTextSize(preset.Name).X + Theme.Px(24);
            if (!first && ImGui.GetItemRectMax().X + Theme.Px(8) + width <= right)
                ImGui.SameLine();
            first = false;
            if (Widgets.Chip(preset.Name, rotation.Presets.Contains(preset)))
                rotation.Toggle(preset, exclusive: true);
        }
        ImGui.Dummy(Theme.Px(0, 2));
        if (Widgets.Button("Edit presets", icon: FontAwesomeIcon.Pen))
            show("Rotations");
    }

    private void DrawSwitches()
    {
        Widgets.Section("Help in the fight");
        using var card = Widgets.Card();
        Widgets.SwitchRow(_survival, ref _survival.GuardActions, "Hold attacks that would get you killed", "While you run from a mechanic nothing turns you back to the boss. Works on every job.");
        Widgets.SwitchRow(_survival, ref _survival.StepOut, "Step out when time runs out", "Walks you just outside of the circle and back in when it is over. Only if you don't move yourself.");
        Widgets.SwitchRow(_radar, ref _radar.Enable, "Radar", "A small map of the arena with everything that is about to hit.");
        Widgets.SwitchRow(_autorotation, ref _autorotation.ShowUI, "Rotation window", "A small window with the active presets and the next actions.");
        if (Widgets.Button("More about survival", icon: FontAwesomeIcon.ShieldAlt))
            show("Survival");
    }
}

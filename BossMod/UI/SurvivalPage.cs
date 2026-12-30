using BossMod.Services;
using BossMod.Survival;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace BossMod.UI;

internal sealed class SurvivalPage(SurvivalGuard guard, ShapeLearner learner, IMovementOverride movement)
{
    private static readonly string[] _modes = ["Strict", "Balanced", "Relaxed"];
    private readonly SurvivalConfig _config = Service.Config.Get<SurvivalConfig>();
    private readonly ActionTweaksConfig _tweaks = Service.Config.Get<ActionTweaksConfig>();

    public void Draw()
    {
        Widgets.Heading("Survival", "Keeps you alive on every job, whether you play yourself or let a rotation do it.");

        var c = _config;
        Widgets.Section("Attacks");
        using (Widgets.Card())
        {
            Widgets.SwitchRow(c, ref c.GuardActions, "Hold attacks that would get you killed", "While you leave a mechanic, attacks that turn you back to the enemy, root you or take too long to cast wait until you are safe. Buffs and defensive skills still go off.");
            using (Theme.StrongFont())
                Widgets.CardText("How careful", c.GuardActions ? Theme.Text : Theme.TextFaint);
            var mode = (int)c.Mode;
            if (Widgets.Segmented("mode", _modes, ref mode, c.GuardActions))
            {
                c.Mode = (SurvivalConfig.GuardMode)mode;
                c.Modified.Fire();
            }
            Widgets.CardText(c.Mode switch
            {
                SurvivalConfig.GuardMode.Strict => "No attack at an enemy behind you until you are out.",
                SurvivalConfig.GuardMode.Relaxed => "Attacks go on until the very last moment. For players who know the fight.",
                _ => "Attacks go on as long as there is time to spare. Weak ranged attacks of tanks and melee jobs, like Piercing Talon, always wait, and so does everything that would change the direction you run in."
            }, c.GuardActions ? Theme.TextMuted : Theme.TextFaint);
            ImGui.Dummy(Theme.Px(0, 4));
            Widgets.SwitchRow(c, ref c.HoldTarget, "Keep your target", "Rotations don't select another enemy while you leave.", c.GuardActions);
            Widgets.SwitchRow(c, ref c.InterruptCasts, "Interrupt casts", "Stops a cast that would keep you in the area for too long.", c.GuardActions);
            Widgets.SwitchRow(c, ref c.GuardManual, "Hold your own button presses too", _tweaks.UseManualQueue ? "Pressing a button twice always lets it through." : "Needs custom queueing for manually pressed actions, which is off in Settings, Action tweaks.", c.GuardActions && _tweaks.UseManualQueue);
        }

        Widgets.Section("Movement");
        using (Widgets.Card())
        {
            Widgets.SwitchRow(c, ref c.StepOut, "Step out when time runs out", "Walks you to the closest safe spot, right outside of the area and as close to your target as possible. It never moves you while you hold a movement key, outside of combat or in PvP.");
            Widgets.SliderRow(c, ref c.StepOutMargin, 0, 2, "%.2f s", "Time to spare", "Less means more attacks, more means more safety. Your ping is already counted.", c.StepOut);
            Widgets.SwitchRow(c, ref c.StepBackIn, "Step back in", "Returns to your target when it is over, but only if the plugin moved you out.", c.StepOut);
            if (movement.TurningChangesCourse)
                Widgets.CardText("You are moving relative to where your character faces. The guard takes care that attacks don't turn you while you run.", Theme.TextFaint);
        }

        Widgets.Section("When walking isn't enough");
        using (Widgets.Card())
        {
            Widgets.SwitchRow(c, ref c.UseSprint, "Sprint", "As soon as it gets tight.");
            Widgets.SwitchRow(c, ref c.UseDashes, "Movement skills", "Like Elusive Jump, En Avant or Shukuchi, if they land you in a safe spot.");
            Widgets.SwitchRow(c, ref c.UseMitigation, "Defensive skills", "A short one, if the hit can't be avoided any more. Invulnerabilities are left to you.");
        }

        Widgets.Section("Detection");
        using (Widgets.Card())
        {
            Widgets.SwitchRow(c, ref c.AvoidUnknownCasts, "Attacks a module doesn't know", "Avoids attacks with an indicator on the ground that the module of the fight has never heard of.");
            Widgets.SwitchRow(c, ref c.LearnShapes, "Learn unknown shapes", $"Watches who gets hit to find out how wide a cone is or how large the safe middle of a ring is. {(learner.Count == 0 ? "Nothing learned yet." : $"{learner.Count} attacks so far.")}");
            Widgets.SwitchRow(c, ref c.PredictSteps, "Attacks that move in steps", "Avoids where a row of explosions goes next. In fights without a module.");
            Widgets.SwitchRow(c, ref c.ReadMarkers, "Head markers", "Spread, stack and tankbuster markers. In fights without a module.");
            if (learner.Count > 0 && Widgets.Button("Forget learned shapes", icon: FontAwesomeIcon.Trash))
                learner.Forget();
        }

        Widgets.Section("Display");
        using (Widgets.Card())
        {
            Widgets.SwitchRow(c, ref c.ShowHud, "Status window", "Shows how much time you have, where to go and which attack is on hold.");
            Widgets.SwitchRow(c, ref c.LockHud, "Lock the status window", "While it is unlocked it is always visible, so that you can move it.", c.ShowHud);
            Widgets.SwitchRow(c, ref c.ShowExit, "Way out in the game world", "A line to the closest safe spot.");
            Widgets.SwitchRow(c, ref c.DeathMessage, "Say what killed you", "One line in chat after a death.");
        }

        if (guard.LastRescueAt != default)
            Widgets.Text($"Last rescue: {guard.LastRescue}", Theme.TextFaint);
    }
}

using BossMod.Services;
using BossMod.Survival;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace BossMod.UI;

internal sealed class SurvivalPage(SurvivalGuard guard, ShapeLearner learner, AttackMemory memory, Tuning tuning, WarningSound sound, IMovementOverride movement)
{
    private static readonly string[] _modes = ["Strict", "Balanced", "Relaxed"];
    private static readonly string[] _modesFor = ["As above", "Strict", "Balanced", "Relaxed"];
    private readonly SurvivalConfig _config = Service.Config.Get<SurvivalConfig>();
    private readonly ActionTweaksConfig _tweaks = Service.Config.Get<ActionTweaksConfig>();
    private string _shared = "";

    public void Draw()
    {
        Widgets.Heading("Survival", "Keeps you alive on every job, whether you play yourself or let a rotation do it.");
        DrawAttacks();
        DrawContent();
        DrawDeadly();
        DrawMovement();
        DrawTuning();
        DrawTools();
        DrawWarnings();
        DrawDetection();
        DrawSharing();
        DrawDisplay();
        if (guard.LastRescueAt != default)
            Widgets.Text($"Last rescue: {guard.LastRescue}", Theme.TextFaint);
    }

    private void DrawAttacks()
    {
        var c = _config;
        Widgets.Section("Attacks");
        using var card = Widgets.Card();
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
            _ => "Attacks go on as long as there is time to spare. Weak ranged attacks of tanks and melee jobs, like Piercing Talon, wait until you are out, and so does everything that would change the direction you run in."
        }, c.GuardActions ? Theme.TextMuted : Theme.TextFaint);
        ImGui.Dummy(Theme.Px(0, 4));
        Widgets.SwitchRow(c, ref c.HoldFillers, "No weak ranged attack right before you are back", "Piercing Talon and the like cost more than they give if the plugin has you back in reach within about a second. If it takes longer, they are used.", c.GuardActions);
        Widgets.SwitchRow(c, ref c.HoldTarget, "Keep your target", "Rotations don't select another enemy while you leave.", c.GuardActions);
        Widgets.SwitchRow(c, ref c.InterruptCasts, "Interrupt casts", "Stops a cast that would keep you in the area for too long.", c.GuardActions);
        Widgets.SwitchRow(c, ref c.GuardManual, "Hold your own button presses too", _tweaks.UseManualQueue ? "Pressing a button twice always lets it through." : "Needs custom queueing for manually pressed actions, which is off in Settings, Action tweaks.", c.GuardActions && _tweaks.UseManualQueue);
    }

    private void DrawContent()
    {
        var c = _config;
        Widgets.Section("By content");
        using var card = Widgets.Card();
        Widgets.CardText("Switches by itself when you enter a duty. Strict also leaves 0.2 seconds earlier than set below, Relaxed 0.1 seconds later.", Theme.TextMuted);
        row("Savage, extreme and ultimate", ref c.ModeHard, ContentRules.Kind.Hard);
        row("Trials and raids", ref c.ModeRaid, ContentRules.Kind.Raid);
        row("Dungeons", ref c.ModeDungeon, ContentRules.Kind.Dungeon);
        row("Old duties without level sync", ref c.ModeOld, ContentRules.Kind.Old);
        row("Open world and everything else", ref c.ModeOther, ContentRules.Kind.Other);

        void row(string name, ref SurvivalConfig.ModeFor value, ContentRules.Kind kind)
        {
            using (Theme.StrongFont())
                Widgets.CardText(guard.Content == kind && guard.Margin > 0 ? $"{name} (you are here)" : name, guard.Content == kind ? Theme.Text : Theme.TextSoft);
            var selected = (int)value;
            if (!Widgets.Segmented(name, _modesFor, ref selected, c.GuardActions || c.StepOut))
                return;
            value = (SurvivalConfig.ModeFor)selected;
            c.Modified.Fire();
        }
    }

    private void DrawDeadly()
    {
        var c = _config;
        Widgets.Section("Deadly debuffs and instant kills");
        using var card = Widgets.Card();
        Widgets.SwitchRow(c, ref c.WatchDebuffs, "Watch for dangerous debuffs", "Doom, Throttle, curses, stacks that kill, Pyretic, Acceleration Bomb, freezing and more. The game itself says what a debuff does, so this works in every fight.");
        Widgets.SwitchRow(c, ref c.GoToCure, "Go where a debuff comes off", $"A few seconds before time runs out, the spot that takes it off counts as the only safe one. The plugin learns these spots by watching you and your group. {(memory.CureCount == 0 ? "None known yet." : $"{memory.CureCount} known so far.")}", c.WatchDebuffs);
        Widgets.SwitchRow(c, ref c.GuessCure, "Try something that lit up if no spot is known", "Only for debuffs that kill, and only if nobody in your group can cleanse it.", c.WatchDebuffs && c.GoToCure);
        Widgets.SwitchRow(c, ref c.CureMyself, "Take it off with your own skill", "Esuna, The Warden's Paean, or a big heal right before the end if full health is what it takes. Not while another plugin fights for you.", c.WatchDebuffs);
        Widgets.SwitchRow(c, ref c.KeepMoving, "Keep moving when standing still would freeze you", "A few steps back and forth in a safe place while you don't steer.", c.WatchDebuffs && c.StepOut);
        Widgets.SwitchRow(c, ref c.RespectLethal, "Take attacks that kill more seriously", "Leaves earlier and holds every attack that could keep you there. If no spot is safe from everything, it picks one that is at least safe from the deadly attack.");
        Widgets.SwitchRow(c, ref c.InterruptLethal, "Interrupt casts that would kill you", "With Interject or Head Graze, if the game allows it. Not while another plugin fights for you.", c.RespectLethal);
        if (guard.Debuff is { IsSet: true } debuff)
            Widgets.CardText($"Right now: {debuff.Name}, {debuff.What.Todo}.", Theme.Current.Main);
    }

    private void DrawMovement()
    {
        var c = _config;
        Widgets.Section("Movement");
        using var card = Widgets.Card();
        Widgets.SwitchRow(c, ref c.StepOut, "Step out when time runs out", "Walks you to the closest safe spot, right outside of the area and as close to your target as possible. If more mechanics follow, it picks a spot that you can leave in time for those as well. It never moves you while you hold a movement key, outside of combat or in PvP.");
        Widgets.SliderRow(c, ref c.StepOutMargin, 0, 2, "%.2f s", "Time to spare", "Less means more attacks, more means more safety. Your ping is already counted.", c.StepOut);
        Widgets.SwitchRow(c, ref c.StepBackIn, "Step back in", "Returns to your target when it is over, but only if the plugin moved you out.", c.StepOut);
        Widgets.SwitchRow(c, ref c.ReturnToSide, "Return to the flank or rear", "If the rotation says that the next attack needs it, and the way there is at most a second longer.", c.StepOut && c.StepBackIn);
        if (movement.TurningChangesCourse)
            Widgets.CardText("You are moving relative to where your character faces. The guard takes care that attacks don't turn you while you run.", Theme.TextFaint);
    }

    private void DrawTuning()
    {
        var c = _config;
        Widgets.Section("Timing from your fights");
        using var card = Widgets.Card();
        var close = tuning.Outcomes.Count;
        Widgets.CardText(close == 0
            ? "Whenever you leave an area shortly before it hits, the plugin checks whether that was early enough. Nothing seen yet."
            : $"The last {close} times you left shortly before the hit: {tuning.Escapes} times you got away, {tuning.Hits} times it hit you anyway.", Theme.TextSoft);
        if (tuning.Delay is { } delay)
            Widgets.CardText(Math.Abs(delay) < 0.05f ? "Attacks land right when they are expected." : $"Attacks usually land {Math.Abs(delay):f2} seconds {(delay > 0 ? "later" : "earlier")} than expected.", Theme.TextMuted);
        if (tuning.Suggestion is { } margin)
        {
            Widgets.CardText($"For your connection, {margin:f2} seconds to spare would fit better than {c.StepOutMargin:f2}.", Theme.Current.Main);
            if (Widgets.Button("Use it", true, FontAwesomeIcon.Check))
            {
                c.StepOutMargin = margin;
                c.Modified.Fire();
            }
        }
        else if (close > 0)
        {
            Widgets.CardText(close < Tuning.Needed ? $"A suggestion needs at least {Tuning.Needed} of them." : "Your setting fits, or there is too little to tell otherwise.", Theme.TextMuted);
        }
        Widgets.SwitchRow(c, ref c.TuneMargin, "Adjust it by itself", "Changes the time to spare without asking as soon as there is enough to go by.", c.StepOut);
        if (close > 0 && Widgets.Button("Start over", icon: FontAwesomeIcon.Trash))
            tuning.Forget();
    }

    private void DrawTools()
    {
        var c = _config;
        Widgets.Section("When walking isn't enough");
        using var card = Widgets.Card();
        Widgets.SwitchRow(c, ref c.UseSprint, "Sprint", "As soon as it gets tight.");
        Widgets.SwitchRow(c, ref c.UseDashes, "Movement skills", "Like Elusive Jump, En Avant or Shukuchi, if they land you in a safe spot.");
        Widgets.SwitchRow(c, ref c.UseMitigation, "Defensive skills", "If the hit can't be avoided any more. Small ones for small hits, big ones only if you would die otherwise. Invulnerabilities are left to you.");
        Widgets.SwitchRow(c, ref c.UseAntiKnockback, "Arm's Length and Surecast", "Right before a knockback that would push you into danger from where you stand.");
    }

    private void DrawWarnings()
    {
        var c = _config;
        Widgets.Section("Warnings for when you walk yourself");
        using var card = Widgets.Card();
        Widgets.SwitchRow(c, ref c.WarnText, "Large text", "Which way to go and how long you have, for example \"Move left, 1.5 s\". Not while the plugin moves you.");
        Widgets.SwitchRow(c, ref c.LockWarning, "Lock its place", "While it is unlocked it is always visible, so that you can move it.", c.WarnText);
        Widgets.SwitchRow(c, ref c.WarnSound, "Sound", "Has a volume of its own, no matter how loud the game is.");
        Widgets.SliderRow(c, ref c.WarnVolume, 0, 100, "%.0f %%", "Volume", "", c.WarnSound);
        if (c.WarnSound && Widgets.Button("Try it", icon: FontAwesomeIcon.VolumeUp))
            sound.Play(c.WarnVolume);
        Widgets.SliderRow(c, ref c.WarnSeconds, 0.5f, 5, "%.1f s", "How early", "Counted to the moment you have to start walking.", c.WarnText || c.WarnSound);
        Widgets.SliderRow(c, ref c.WarnShare, 0, 100, "%.0f %%", "Only for hits that hurt", "No warning below this share of your health. An attack that never hit anybody yet always counts.", c.WarnText || c.WarnSound);
    }

    private void DrawDetection()
    {
        var c = _config;
        Widgets.Section("Detection");
        using var card = Widgets.Card();
        Widgets.SwitchRow(c, ref c.AvoidUnknownCasts, "Attacks a module doesn't know", "Avoids attacks with an indicator on the ground that the module of the fight has never heard of.");
        Widgets.SwitchRow(c, ref c.LearnShapes, "Learn unknown shapes", $"Watches who gets hit to find out how wide a cone is or how large the safe middle of a ring is. {(learner.Count == 0 ? "Nothing learned yet." : $"{learner.Count} attacks so far.")}");
        Widgets.SwitchRow(c, ref c.LearnAttacks, "Remember how hard attacks hit", $"And how far they push, to plan for knockbacks in fights without a module. {(memory.Count == 0 ? "Nothing remembered yet." : $"{memory.Count} entries so far.")}");
        Widgets.SwitchRow(c, ref c.PredictSteps, "Attacks that move in steps", "Avoids where a row of explosions goes next. In fights without a module.");
        Widgets.SwitchRow(c, ref c.ReadMarkers, "Head markers", "Spread, stack and tankbuster markers. In fights without a module.");
        Widgets.SwitchRow(c, ref c.AvoidPuddles, "Puddles", "Fire, poison and the like on the ground that is known from supported fights.");
        Widgets.SwitchRow(c, ref c.StudyRaidwides, "Ways out of attacks that hit everybody", "Remembers whether people survived behind an obstacle or far away from the centre, and goes there the next time.");
    }

    private void DrawSharing()
    {
        Widgets.Section("Share what was learned");
        using var card = Widgets.Card();
        Widgets.CardText("Copies the learned shapes, damage, knockbacks and spots that take debuffs off as text that you can send to a friend. It only has numbers of the game in it, nothing about you or other players. Nothing is ever sent by itself.", Theme.TextMuted);
        if (Widgets.Button("Copy mine", icon: FontAwesomeIcon.Copy))
        {
            ImGui.SetClipboardText(SharedKnowledge.Export(learner, memory));
            _shared = "Copied to the clipboard.";
        }
        ImGui.SameLine();
        if (Widgets.Button("Add from clipboard", icon: FontAwesomeIcon.Paste))
            _shared = SharedKnowledge.Import(ImGui.GetClipboardText(), learner, memory);
        if (learner.Count + memory.Count > 0)
        {
            ImGui.SameLine();
            if (Widgets.Button("Forget everything", icon: FontAwesomeIcon.Trash))
            {
                learner.Forget();
                memory.Forget();
                _shared = "Forgotten.";
            }
        }
        if (_shared.Length > 0)
            Widgets.CardText(_shared, Theme.TextSoft);
    }

    private void DrawDisplay()
    {
        var c = _config;
        Widgets.Section("Display");
        using var card = Widgets.Card();
        Widgets.SwitchRow(c, ref c.ShowHud, "Status window", "Shows how much time you have, where to go and which attack is on hold.");
        Widgets.SwitchRow(c, ref c.LockHud, "Lock the status window", "While it is unlocked it is always visible, so that you can move it.", c.ShowHud);
        Widgets.SwitchRow(c, ref c.ShowExit, "Way out in the game world", "A line to the closest safe spot.");
        Widgets.SwitchRow(c, ref c.DeathMessage, "Say what killed you", "One line in chat after a death.");
        Widgets.SwitchRow(c, ref c.RecordDeaths, "Keep the fight for the death recap", "So that you can watch a death again on the radar. The last 20 are saved on this computer.");
    }
}

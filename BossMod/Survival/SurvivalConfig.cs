namespace BossMod.Survival;

[ConfigDisplay(Name = "Survival", Order = 3, Group = "Survival")]
public sealed class SurvivalConfig : ConfigNode
{
    public enum GuardMode
    {
        [PropertyDisplay("Strict: never attack while leaving a mechanic")]
        Strict,
        [PropertyDisplay("Balanced: keep attacking as long as that can't cost you your life")]
        Balanced,
        [PropertyDisplay("Relaxed: only step in at the last moment")]
        Relaxed
    }

    public enum ModeFor
    {
        [PropertyDisplay("As set above")]
        Same,
        [PropertyDisplay("Strict")]
        Strict,
        [PropertyDisplay("Balanced")]
        Balanced,
        [PropertyDisplay("Relaxed")]
        Relaxed
    }

    [PageStart("Attacks")]
    [PropertyDisplay("Hold attacks that would get you killed", tooltip: "While you leave a mechanic, attacks that turn you back to the enemy, root you or take too long to cast wait until you are safe. Works on every job, with and without automatic movement.")]
    public bool GuardActions = true;

    [PropertyDisplay("How careful", depends: nameof(GuardActions))]
    public GuardMode Mode = GuardMode.Balanced;

    [PropertyDisplay("Savage, extreme and ultimate", tooltip: "Strict also leaves 0.2 seconds earlier, Relaxed 0.1 seconds later.", depends: nameof(GuardActions))]
    public ModeFor ModeHard = ModeFor.Strict;

    [PropertyDisplay("Trials and raids", depends: nameof(GuardActions))]
    public ModeFor ModeRaid = ModeFor.Same;

    [PropertyDisplay("Dungeons", depends: nameof(GuardActions))]
    public ModeFor ModeDungeon = ModeFor.Same;

    [PropertyDisplay("Old duties without level sync", tooltip: "At least ten levels above the duty.", depends: nameof(GuardActions))]
    public ModeFor ModeOld = ModeFor.Relaxed;

    [PropertyDisplay("Open world and everything else", depends: nameof(GuardActions))]
    public ModeFor ModeOther = ModeFor.Same;

    [PropertyDisplay("Hold weak ranged attacks if you are back in reach soon", tooltip: "Attacks like Piercing Talon cost more than they give if the plugin walks you back to the boss within the next second.", depends: nameof(GuardActions))]
    public bool HoldFillers = true;

    [PropertyDisplay("Hold your own button presses too", tooltip: "Needs \"Use custom queueing for manually pressed actions\" in the action tweaks. Pressing the button twice always lets the action through.", depends: nameof(GuardActions))]
    public bool GuardManual;

    [PropertyDisplay("Don't change target while you leave a mechanic", depends: nameof(GuardActions))]
    public bool HoldTarget = true;

    [PropertyDisplay("Interrupt a cast that would get you hit", depends: nameof(GuardActions))]
    public bool InterruptCasts = true;

    [PageStart("Deadly debuffs and instant kills")]
    [PropertyDisplay("Watch for dangerous debuffs", tooltip: "Doom, Throttle, curses, stacks that kill, Pyretic, Acceleration Bomb, freezing and more. The game itself says what a debuff does, so this works in every fight.")]
    public bool WatchDebuffs = true;

    [PropertyDisplay("Go where a debuff comes off", tooltip: "If the plugin knows a spot that takes a dangerous debuff off, for example a glowing platform, it treats that spot as the only safe one a few seconds before time runs out. It learns these spots from you and your group.", depends: nameof(WatchDebuffs))]
    public bool GoToCure = true;

    [PropertyDisplay("Try something that lit up if no spot is known", tooltip: "Only for debuffs that kill, and only if nobody in the group can cleanse it.", depends: nameof(GoToCure))]
    public bool GuessCure = true;

    [PropertyDisplay("Take it off with your own skill", tooltip: "Esuna, The Warden's Paean, or a big heal right before the end if full health is what it takes. Only for debuffs that kill.", depends: nameof(WatchDebuffs))]
    public bool CureMyself = true;

    [PropertyDisplay("Keep moving when standing still would freeze you", tooltip: "Walks a few steps back and forth in a safe place while you don't steer.", depends: nameof(StepOut))]
    public bool KeepMoving = true;

    [PropertyDisplay("Take attacks that kill more seriously", tooltip: "Leaves earlier, holds every attack that could keep you there, and if there is no spot that is safe from everything, picks one that is at least safe from the deadly attack.")]
    public bool RespectLethal = true;

    [PropertyDisplay("Interrupt casts that would kill you", tooltip: "With Interject or Head Graze.", depends: nameof(RespectLethal))]
    public bool InterruptLethal = true;

    [PageStart("Movement")]
    [PropertyDisplay("Step out of the mechanic when time runs out", tooltip: "Walks you to the nearest safe spot, as close to your target as possible, if you haven't left by yourself. Does nothing while you hold a movement key, outside of combat, in PvP, or while a preset moves you anyway.")]
    public bool StepOut = true;

    [PropertyDisplay("Time to spare when stepping out (seconds)", tooltip: "Smaller means more attacks, larger means more safety. Your ping and the delay of the server are already counted.", depends: nameof(StepOut))]
    [PropertySlider(0, 2)]
    public float StepOutMargin = 0.3f;

    [PropertyDisplay("Adjust the time to spare by itself", tooltip: "Compares what was expected with what happened, and changes the setting above when there is enough to go by.", depends: nameof(StepOut))]
    public bool TuneMargin;

    [PropertyDisplay("Return to the flank or rear if the next attack needs it", tooltip: "Only if a rotation says which side it needs next, and the detour is short.", depends: nameof(StepBackIn))]
    public bool ReturnToSide = true;

    [PropertyDisplay("Step back in when it is over", tooltip: "Returns to attack range of your target, but only after the plugin moved you out.", depends: nameof(StepOut))]
    public bool StepBackIn = true;

    [PageStart("When walking isn't enough")]
    [PropertyDisplay("Use Sprint")]
    public bool UseSprint = true;

    [PropertyDisplay("Use movement skills", tooltip: "For example Elusive Jump, En Avant, Shukuchi or Aetherial Shift. Only when they land you in a safe spot.")]
    public bool UseDashes = true;

    [PropertyDisplay("Use a defensive skill if the hit can't be avoided")]
    public bool UseMitigation = true;

    [PropertyDisplay("Use Arm's Length or Surecast", tooltip: "Right before a knockback that would push you into danger from where you stand.")]
    public bool UseAntiKnockback = true;

    [PageStart("Warnings")]
    [PropertyDisplay("Show a warning when you have to move", tooltip: "Large letters with the direction and the time left. Not while the plugin steps out for you.")]
    public bool WarnText = true;

    [PropertyDisplay("Play a sound when you have to move")]
    public bool WarnSound;

    [PropertyDisplay("Volume", depends: nameof(WarnSound))]
    [PropertySlider(0, 100)]
    public float WarnVolume = 50;

    [PropertyDisplay("Warn this many seconds before you have to go")]
    [PropertySlider(0.5f, 5)]
    public float WarnSeconds = 2;

    [PropertyDisplay("Only for hits that hurt", tooltip: "No warning for attacks that are known to take less than this share of your health, in percent. Attacks that never hit anybody yet always count.")]
    [PropertySlider(0, 100)]
    public float WarnShare = 15;

    [PropertyDisplay("Keep the warning where it is")]
    public bool LockWarning = true;

    [PageStart("Display")]
    [PropertyDisplay("Show the status window in combat")]
    public bool ShowHud = true;

    [PropertyDisplay("Lock the status window")]
    public bool LockHud;

    [PropertyDisplay("Show the way out in the game world")]
    public bool ShowExit = true;

    [PropertyDisplay("Say in chat what killed you")]
    public bool DeathMessage = true;

    [PropertyDisplay("Keep the fight for the death recap", tooltip: "So that you can watch a death again. The last 20 are saved on this computer. The names of players are left out unless you changed that for replays.")]
    public bool RecordDeaths = true;

    [PageStart("Detection")]
    [PropertyDisplay("Avoid attacks a boss module doesn't know", tooltip: "If an enemy in a supported fight uses an attack with a visible telegraph that its module has never heard of, avoid it like in fights without a module.")]
    public bool AvoidUnknownCasts = true;

    [PropertyDisplay("Learn the shapes of unknown attacks", tooltip: "The game doesn't say how wide some cones are or how large the safe middle of some rings is. The plugin watches who is hit and remembers it on this computer.")]
    public bool LearnShapes = true;

    [PropertyDisplay("Remember how hard attacks hit and how far they push", tooltip: "Helps to pick the right defensive skill, to leave out needless warnings and to plan for knockbacks. Remembered on this computer.")]
    public bool LearnAttacks = true;

    [PropertyDisplay("Predict attacks that move in steps", tooltip: "Recognises a row of attacks that advances by the same distance each time and avoids where it goes next. Only in fights without a module.")]
    public bool PredictSteps = true;

    [PropertyDisplay("Understand head markers in fights without a module", tooltip: "Spread, stack and tankbuster markers that are known from supported fights.")]
    public bool ReadMarkers = true;

    [PropertyDisplay("Stay out of puddles in fights without a module", tooltip: "Fire, poison and the like on the ground that is known from supported fights.")]
    public bool AvoidPuddles = true;

    [PropertyDisplay("Find the way out of attacks that hit everybody", tooltip: "Hides behind an obstacle or keeps away from the centre if that is what saved people before.")]
    public bool StudyRaidwides = true;
}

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

    [PageStart("Attacks")]
    [PropertyDisplay("Hold attacks that would get you killed", tooltip: "While you leave a mechanic, attacks that turn you back to the enemy, root you or take too long to cast wait until you are safe. Works on every job, with and without automatic movement.")]
    public bool GuardActions = true;

    [PropertyDisplay("How careful", depends: nameof(GuardActions))]
    public GuardMode Mode = GuardMode.Balanced;

    [PropertyDisplay("Hold your own button presses too", tooltip: "Needs \"Use custom queueing for manually pressed actions\" in the action tweaks. Pressing the button twice always lets the action through.", depends: nameof(GuardActions))]
    public bool GuardManual;

    [PropertyDisplay("Don't change target while you leave a mechanic", depends: nameof(GuardActions))]
    public bool HoldTarget = true;

    [PropertyDisplay("Interrupt a cast that would get you hit", depends: nameof(GuardActions))]
    public bool InterruptCasts = true;

    [PageStart("Movement")]
    [PropertyDisplay("Step out of the mechanic when time runs out", tooltip: "Walks you to the nearest safe spot, as close to your target as possible, if you haven't left by yourself. Does nothing while you hold a movement key, outside of combat, in PvP, or while a preset moves you anyway.")]
    public bool StepOut = true;

    [PropertyDisplay("Time to spare when stepping out (seconds)", tooltip: "Smaller means more attacks, larger means more safety. Your ping and the delay of the server are already counted.", depends: nameof(StepOut))]
    [PropertySlider(0, 2)]
    public float StepOutMargin = 0.3f;

    [PropertyDisplay("Step back in when it is over", tooltip: "Returns to attack range of your target, but only after the plugin moved you out.", depends: nameof(StepOut))]
    public bool StepBackIn = true;

    [PageStart("When walking isn't enough")]
    [PropertyDisplay("Use Sprint")]
    public bool UseSprint = true;

    [PropertyDisplay("Use movement skills", tooltip: "For example Elusive Jump, En Avant, Shukuchi or Aetherial Shift. Only when they land you in a safe spot.")]
    public bool UseDashes = true;

    [PropertyDisplay("Use a defensive skill if the hit can't be avoided")]
    public bool UseMitigation = true;

    [PageStart("Display")]
    [PropertyDisplay("Show the status window in combat")]
    public bool ShowHud = true;

    [PropertyDisplay("Lock the status window")]
    public bool LockHud;

    [PropertyDisplay("Show the way out in the game world")]
    public bool ShowExit = true;

    [PropertyDisplay("Say in chat what killed you")]
    public bool DeathMessage = true;

    [PageStart("Detection")]
    [PropertyDisplay("Avoid attacks a boss module doesn't know", tooltip: "If an enemy in a supported fight uses an attack with a visible telegraph that its module has never heard of, avoid it like in fights without a module.")]
    public bool AvoidUnknownCasts = true;

    [PropertyDisplay("Learn the shapes of unknown attacks", tooltip: "The game doesn't say how wide some cones are or how large the safe middle of some rings is. The plugin watches who is hit and remembers it on this computer.")]
    public bool LearnShapes = true;

    [PropertyDisplay("Predict attacks that move in steps", tooltip: "Recognises a row of attacks that advances by the same distance each time and avoids where it goes next. Only in fights without a module.")]
    public bool PredictSteps = true;

    [PropertyDisplay("Understand head markers in fights without a module", tooltip: "Spread, stack and tankbuster markers that are known from supported fights.")]
    public bool ReadMarkers = true;
}

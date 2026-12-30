<p align="center">
  <img src="icon.png" alt="Tireless Boss icon" width="160">
</p>

# Tireless Boss

Tireless Boss is a [Dalamud](https://github.com/goatcorp/Dalamud) plugin for Final Fantasy XIV. It is based on [Boss Mod](https://github.com/awgil/ffxiv_bossmod) 7.5.8.30 by veyn, xan and contributors and has everything that Boss Mod has: the boss modules, the radar, the rotations, the cooldown planner and automatic movement. What it adds is about staying alive while you keep attacking.

Please report problems here, not to the makers of Boss Mod.

**Not tested in the game yet.** The logic is covered by automated tests, but how it feels in a real fight has to be tried. Start with something harmless.

## What it adds

All of this works on every job, whether you play yourself or let a rotation do it.

- **It never turns you back into a mechanic.** While you leave one, everything that would turn you to the boss, root you or take too long to cast waits. Weak ranged attacks of melee jobs and tanks, like Piercing Talon, wait until you are out, and also if you are back in reach within about a second. Buffs, defensive skills and heals go on.
- **It goes just outside the circle.** It attacks until the last moment that is still safe, walks to the nearest safe spot that is close to your target, and goes back in when it is over, to the flank or rear if your next attack needs it. If more mechanics follow, it picks a spot that you can leave in time for those as well. It never moves you while you steer yourself.
- **It gets you out when walking is too slow.** Sprint and the movement skills of your job, but only if they land in a safe spot. If the hit can't be avoided, it uses a defensive skill that fits how hard the attack hit before. Right before a knockback into danger it uses Arm's Length or Surecast.
- **It gets rid of debuffs that kill.** The game's own texts say what a debuff does, so Doom, curses, deadly stacks, Pyretic or freezing are recognised in every fight. A few seconds before time runs out, it walks you to the spot that takes the debuff off. It learns these spots by watching you and your group, so the first time somebody has to find it, unless something in the arena lights up.
- **It knows which attacks kill.** It remembers what killed somebody before and compares it with the health you have left. Deadly attacks are left earlier, interrupted if possible, and go before everything else if no spot is safe from all of them.
- **It detects more in fights without a module.** It knows the real width of over 2,000 cones and the safe middle of over 700 rings, collected from supported fights, and learns the rest by watching who gets hit. It predicts attacks that advance in steps and reads spread, stack and tankbuster markers.
- **It avoids what a module doesn't know.** New attacks with a visible indicator are avoided in supported fights too.
- **It tells you what killed you.** The death recap shows the last hits, how long the area had been marked, how far safety was and what would have helped. Every death can be watched again on the radar, with the safe spot marked.
- **It learns your timing.** It compares when attacks were expected with when they really hit you, and suggests how early to leave with your connection.
- **It warns you if you walk yourself.** Large text like "Move left, 1.5 s" and a sound with its own volume, only for hits that hurt.
- **It adapts to the content.** Strict in savage, extreme and ultimate, relaxed in old duties without level sync. You can change that for each kind.
- **What it learned can be shared.** One button copies it as text, another adds the text of a friend. Nothing is sent by itself.
- **It knows where walls are.** For places without a ready-made map it makes one from what Tireless Navigation knows about the ground, or vnavmesh if that is installed.
- **It has its own window.** The coming mechanics are on a line at the top, next to a button that stops everything. A small status window shows how much time is left, which way to go and which attack is on hold.

## Installation

1. Type `/xlsettings` in the game and open the **Experimental** tab.
2. Under **Custom Plugin Repositories**, add this address, click **+**, then save:
   `https://github.com/Droxous/TirelessBoss/releases/latest/download/repo.json`
   If you already use the address of Aethervault, you don't need this one.
3. Type `/xlplugins`, disable **Boss Mod**, then search for **Tireless Boss** and install it.

Don't run it together with Boss Mod or BossModReborn: both would press buttons and move the character. If one of them is running, Tireless Boss says so in its window. On the first start it copies your settings, presets and plans from Boss Mod. The settings of Boss Mod stay as they are.

## Commands

- `/tboss` opens the window.
- `/tboss help` lists everything else, for example `/tboss ar set <preset>`.
- `/vbm` and `/vbmai` work as well, unless Boss Mod is using them.

Other plugins find it under the same names as Boss Mod (`BossMod.*`).

## Calls for a plugin that fights

These are new compared to Boss Mod, and their names start with `BossMod.` too. Times are in seconds, and the largest `float` means that nothing is known. All of them have to be called from the main thread.

| Call | What it does |
|---|---|
| `Rotation.TakeOver(string owner) → bool` | The caller presses the buttons from now on. Has to be repeated within three seconds, once a second is fine. False if somebody else has the fight |
| `Rotation.GiveBack(string owner) → bool` | The rotations here may go on |
| `Rotation.TakenOverBy() → string?` | Who has the fight |
| `Rotation.SetPositional(string owner, int side, bool now) → bool` | Which side of the target the next attack wants: 0 any, 1 flank, 2 rear, 3 front |
| `Survival.GetDanger() → (int level, float timeToHit, float slack, bool leaving, bool movesPlayer, float expectedShare)` | Levels: 0 safe, 1 can't be avoided, 2 time to spare, 3 leave now, 4 too late. The share is how much of the full health the hit takes, -1 if unknown |
| `Survival.ShouldHold(uint skill, ulong target, float castTime) → int` | 0 go, 1 roots you, 2 cast too long, 3 turns you back, 4 back in reach soon, 5 no actions allowed, 6 forbidden target |
| `Hints.NextDamageIn`, `NextRaidwideDamageIn`, `NextTankbusterDamageIn`, `NextSharedDamageIn → float` | The next big hits |
| `Hints.NextDamageType → int` | 0 unknown, 1 tankbuster, 2 raidwide, 3 shared |
| `Hints.GetPredictedDamage`, `GetTargets`, `GetDebuffs → string` | Lists as JSON |
| `Hints.GetCleanseTargets → List<ulong>` | Who has to be cleansed |
| `Hints.GetTargetPriority(ulong target) → int?` | Below 0: -1 pointless, -2 invincible, -3 better not, -4 forbidden |
| `Hints.ForcedTargetID → ulong` | The target that the fight asks for, or 0 |
| `Hints.MaxCastTime`, `SpecialModeIn → float`, `SpecialModeType → int` | Limits of the fight, such as Pyretic |
| `Hints.PositionSafeFor(Vector3 position) → float` | How long a spot stays safe, for example before a jump |
| `Hints.IsRotationSafe(float radians, float seconds) → bool` | Whether looking there is safe for that long |
| `Timeline.NextRaidwideIn`, `NextTankbusterIn`, `NextDowntimeIn`, `NextDowntimeEndIn`, `NextVulnerableIn`, `NextVulnerableEndIn → float` | From the timeline of the boss, if it has one |
| `Timeline.IsDowntime`, `IsVulnerable → bool` | The same for now |

## What was taken out

- The upload of replays to the makers of Boss Mod. Replays stay on your computer.

## Building

Needs the .NET 10 SDK and the files of Dalamud, which `tools/get-dalamud.sh` downloads.

```sh
export DALAMUD_HOME=/tmp/dalamud
tools/get-dalamud.sh "$DALAMUD_HOME"
dotnet test BossMod.Tests -c Release -p:EnableWindowsTargeting=true
tools/build.sh
```

This makes `out/latest.zip`. A new version in `Common.targets` with a section in `CHANGELOG.md` is released as soon as it is on `main`.

`tools/collect-knowledge.py` collects the shapes, markers, puddles and enrages in `BossMod/Data` again. `tools/check-upstream.sh` lists what is new in Boss Mod.

## License

BSD-3-Clause like Boss Mod, see [LICENSE](LICENSE) and [CREDITS.md](CREDITS.md).

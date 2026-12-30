# Changelog

The release takes its text from the section of its version.

## 1.3.0.0

Not tested in the game yet.

- Obstacle maps: For places without a ready-made map, one is now made with Tireless Navigation too. Before, that needed vnavmesh. If vnavmesh is installed, nothing changes.

## 1.2.0.0

Works together with Tireless Combat. Not tested in the game yet.

- Rotations: Another plugin can take over the fight. Until it gives it back, rotations, target choice and defensive skills stay off here, while moving and dodging go on. If that plugin crashes or is switched off, everything comes back after three seconds.
- Rotations: While another plugin fights, the character still walks up to the target, and to its flank or rear if the next attack needs it.
- Fights: Scripts of single fights leave the skills of your job to the plugin that fights. Skills of the duty, items and everything that gets you out of danger stay. When you play somebody else in a story fight, nothing changes.
- For other plugins: New calls for danger, coming hits, targets, debuffs, downtime, and whether an attack should wait. They are listed in the README.

## 1.1.1.0

- Other plugins: Tells Tireless Duty when you stand in danger and what killed you, so that it waits with walking on and learns from defeats.

## 1.1.0.0

Ten additions, most of them about staying alive. Not tested in the game yet.

- Survival: Learns from your fights how early you have to leave with your connection, and suggests a better time to spare. It can adjust it by itself, if you switch that on.
- Survival: Looks at up to three mechanics that come next, and doesn't dodge into a spot that is hard to leave again.
- Survival: Goes back to the flank or rear if the next attack needs it.
- Survival: Uses Arm's Length or Surecast right before a knockback that would push you into danger. In fights without a module it learns how far attacks push and stands accordingly.
- Survival: Defensive skills for every job, chosen by how hard the hit is. They are also used if there is no safe spot at all, which didn't work before.
- Survival: Weak ranged attacks like Piercing Talon wait if you are back in reach within about a second.
- Survival: How careful it is can be set by content. Savage, extreme and ultimate are strict, old duties without level sync relaxed.
- Warnings: Large text and a sound with its own volume for when you walk yourself, only for hits that hurt.
- Death recap: Every death can be watched again on the radar, with the safe spot marked.
- Detection: What was learned can be shared with friends as text.

## 1.0.0.0

The first version, based on Boss Mod 7.5.8.30. Not tested in the game yet.

- Survival: While you leave a mechanic, attacks that would turn you back, root you or take too long to cast wait, on every job.
- Survival: Steps just outside of the area when time runs out and goes back in when it is over. Uses Sprint, movement skills or a defensive skill if walking isn't enough.
- Detection: Knows and learns the shapes of attacks in fights without a module, predicts attacks that move in steps, reads head markers, and avoids attacks that a module doesn't know.
- Death recap: Shows what killed you and what would have helped.
- Window: A new one in the look of the other Tireless plugins, and a small status window in combat.
- Commands: `/tboss`. `/vbm` and `/vbmai` work too, unless Boss Mod is using them.
- Settings: Copied from Boss Mod on the first start.
- Replays are no longer uploaded.

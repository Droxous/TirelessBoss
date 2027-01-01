# Changelog

The release takes its text from the section of its version.

## 1.6.3.0

Not tested in the game yet.

- Other plugins: Dungeon and quest plugins get answers as soon as the original Boss Mod is switched off. Before, that was only checked at the start, so they got none until a reload.
- Story battles: The way is asked for again after a failure, for example when the map was just being rebuilt. Before, the character could stand still for the rest of the battle.

## 1.6.2.0

Not tested in the game yet.

- Movement: Gets the walls of a place from Tireless Navigation again. Since Tireless Navigation 2.12 it got none, so in places without a map of its own it didn't know about walls.

## 1.6.1.0

Takes over what is new in Boss Mod 7.5.8.31. Not tested in the game yet.

- Replays: With "Anonymize" on, the names of chocobos and retainers are left out too, and so is raw data from the server with names of other players.

## 1.6.0.0

Better ground maps, a clear view of the enemy, and no more standing still after an error. Not tested in the game yet.

- Movement: Whoever fights from afar walks to the closest spot from which the enemy can be seen, instead of standing behind a corner where every spell fails.
- Movement: An error in one fight or in one story duty no longer stops everything else, and the character no longer keeps running in its last direction.
- Story duties: If no way is found, for example because a door just opened, it asks again up to five times instead of giving up. With Tireless Navigation the last point of a way is no longer left out.
- Obstacle maps: In the open world the map is made as soon as you target an enemy close by. It only covers the place of the fight, so it is ready sooner. It works on slopes too.
- Obstacle maps: Ground that nobody can walk on also counts as blocked where the map ends, so attacks are not dodged over the edge of a platform.
- Obstacle maps: Where the maps of two rooms overlap, it uses the one that knows the ground below you.
- Obstacle maps: If a map can't be made because the navigation plugin is just being updated, it tries again every 30 seconds instead of never.
- Obstacle maps: A crash while saving can't destroy the list of maps, and a broken list no longer takes the built-in maps along.
- Attacks: Forgets that distance helps against an attack once it hurts just as much close by, and that an attack was strong once it has been much weaker twelve times in a row.

## 1.5.0.0

Less work for your computer. Not tested in the game yet.

- Obstacle maps: Maps made with Tireless Navigation are only saved inside duties. In the open world there is one for the running fight, instead of a new saved one every few steps.
- Obstacle maps: A new map no longer makes the plugin read all the others of the zone again, which could make the game stutter.
- Attacks: Hits on somebody with a vulnerability debuff no longer make an attack look stronger than it is, and what was learned comes down again with better gear.
- Warnings: While another plugin walks the character, warnings are shown, because nothing is dodged then. Before, it looked as if the plugin took care of it.
- Death recap: In the open world only fights against big enemies are recorded.
- Performance: Looks for walls only between you and what matters: enemies, whoever is fighting, your party and your target.
- Knowledge: A crash while saving can't destroy what was learned any more.

## 1.4.0.0

Debuffs you have to get rid of, and attacks that kill at once. Not tested in the game yet.

- Debuffs: Reads in the game's own texts what a debuff does, so Doom, Throttle, curses, deadly stacks, Pyretic, Acceleration Bomb, freezing and many more are recognised in every fight.
- Debuffs: Walks you to the spot that takes a dangerous debuff off a few seconds before time runs out, and holds attacks that would keep you away. It learns these spots by watching you and your group. If a debuff would kill you and no spot is known, it tries something in the arena that just lit up.
- Debuffs: Uses Esuna, The Warden's Paean or a big heal on you if that takes off a debuff that would kill you.
- Debuffs: Keeps you moving while standing still would freeze you, and knows when you have to stand still.
- Instant kills: Remembers which attacks killed somebody and compares hits with the health you have left. For deadly ones it leaves earlier and holds everything that could keep you there. If no spot is safe from everything, it picks one that is at least safe from the deadly attack.
- Instant kills: Interrupts deadly casts with Interject or Head Graze if that is possible, and uses the strongest defensive skill if you can't get away.
- Detection: Remembers whether people survived a big attack behind an obstacle or far away from the centre, and goes there the next time.
- Detection: Avoids puddles and gazes that the module of the fight doesn't know, and recognises about 90 enrages.
- Warnings: Say what to do about a debuff, for example "Doom: move left, 5 s", "Stand still" or "Interrupt it". The spot where a debuff comes off is marked in the world.
- Death recap: Names the debuff that killed you and how to get rid of it.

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

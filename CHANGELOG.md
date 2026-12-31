# Changelog

## 1.0.2

Everyone needs to be on 1.0.2, the mod only connects players on the same version.

### Fixed

* The game no longer freezes for everyone with `PauseSync` on when you level up and have nothing left to upgrade.

## 1.0.1

Everyone needs to be on 1.0.1, the mod only connects players on the same version.

### New

* **Endless.** The host can turn it on with the **Endless** button in the lobby, and everyone sees whether it's on. Beating a final boss takes you to the next map instead of ending the run, and you keep your items. Forest and Desert take turns, always with all three stages. From the second map on, every stage counts as a third stage, and each map adds 50% enemy health and 20% enemy damage on top. The run ends when everyone is dead. You need to start on Forest or Desert.
* **Team quests.** There are 20 quests for playing with at least one other player, like clearing 3 stages in a row with nobody dying. You can see them and your progress with the **Challenges & Quests** button in the lobby, and in the **Mod** page of the settings. The silver is added by itself once you leave the lobby.
* **Co-op challenges.** The host can pick an extra rule for the run in the lobby with the **Challenge** button, or by clicking it in the **Challenges & Quests** list. You win by beating the last boss of the tier you picked with at least 2 players, and each challenge gives silver the first time.
  * **One Fall:** the run ends as soon as one player dies.
  * **No Revives:** dead players only come back on the next stage.
  * **Stay Close:** you slowly lose health while you're more than 80 units from your team. It can't kill you by itself.
  * **Glass Team:** enemies deal 3x damage.
  * **Thick Skin:** enemies have 3x health.
* **Shared unlocks.** Items, weapons and tomes that one player has unlocked can now show up for everyone during the run. Your save doesn't change, and things you switched off stay off for you. The host can turn this off with `SharedUnlocks`.
* **Team stats on the end screen.** The bottom of the end screen shows everyone's damage, kills and revives, including players who left early.
* **Pick timer.** With `PauseSync` on, you have 30 seconds to pick a reward so one player can't hold everyone up. After that you get the first upgrade, the chest item or the first charge shrine reward. The timer never spends your gold at the shady guy, never uses the microwave and turns down the other shrines. If you're away, your next rewards only wait 5 seconds until you press or move something.
* **Content check.** When you join a lobby, the mod compares your items, weapons, tomes, characters, enemies and maps with the host's. If something is missing or has different stats, you and the host both get a message that names it and the mods that could be the reason. You can still play. Mods that don't change content, like UI mods, don't cause a warning. The full list is in the log.

### Changed

* The mod now needs BepInEx 6.0.794 or newer. Mod managers install it for you. The first launch after the update takes longer.
* **Team ping** can now mark enemies and objects too, not only a spot. They get an outline you can see through walls, with their name and distance, and the mark follows them. Bosses and elites are easier to hit.

### Fixed

* Enemies and bosses no longer fail to spawn in very big swarms. The spawn multiplier allowed more enemies than the game could create, which was 700.

## 1.0.0

Everyone needs to be on 1.0.0, the mod only connects players on the same version.

### New

* **Shared chests.** When someone opens a chest, every other living player gets a reward from it too, with their own item roll. Only the player who opened it pays. To balance that, bought chests cost 25% more for each extra player (+25% with two players, +75% with four). Free chests stay free. The host can change both under **Multiplayer balance** (`SharedChests`, `ChestPricePerExtraPlayer`), and changes apply from the next match.
* **Boss rally.** If a living teammate is more than 400 units away when someone summons a stage boss, the boss waits 5 seconds and far players can teleport to it with **T** (**Y / Triangle** on a controller). If you teleport, you're invulnerable until the boss spawns and for 3 seconds after. If everyone is close, the boss spawns right away like before. The host can change the distance, countdown and invulnerability under **Boss rally**, and you can change your own teleport key (`BossRallyTeleportKey`).
* **Team ping.** Press the middle mouse button to mark the spot you're looking at. Everyone sees a beam in your color and an arrow on the minimap for 6 seconds. You can change or turn off the key with **Ping key** (`PingKey`).

### Changed

* The BepInEx console window is now off, because every line written to it slows the game down a little. This starts the next time you launch the game and affects your other mods too. Turn on **BepInEx console** (`BepInExConsole`) if you want it back.
* Quickplay lobbies stay listed for 5 minutes instead of 2.
* When a teammate hits the same enemy several times quickly, you now see one number with the total damage. Before, you only saw the last hit. Enemy health was always correct.

### Fixed

* Fixed a crash in solo when you had the ghost item and used a shady guy or a chest you couldn't afford.
* The invulnerability around level-up, chest and shrine rewards now works every time. You get 8 seconds when the window opens and 1 second after it closes. The shady guy still doesn't give any. These were the problems:
  * Getting two different rewards in a row, like a level-up and then a chest, cut the second one short.
  * Chests only protected you once the item was shown.
  * Level-ups and chests you earned right after a boss rally teleport didn't open until the next floor.
  * The invulnerability could get stuck on if the countdown text broke.
* Your own on-attack items no longer trigger from teammates' hits.
* Fixed memory slowly filling up on long floors, from teammates' projectiles and from the host's records of enemy targets and hits.
* Players should no longer get disconnected in very big fights, when more was sent than the connection allowed. If a connection does break, you now leave the lobby instead of playing on alone without noticing.
* Quest eggs work for everyone again, and charge shrines no longer stop syncing on some floors.
* Challenge shrines no longer cause errors when one of their enemies can't spawn.
* A revived teammate is now revived on your screen too, even if their revive shrine is missing there.
* Leaving a lobby no longer causes constant errors from XP orbs that were flying to a teammate.
* The **Mod** page in the settings no longer goes missing during a run.

### Performance

* Big swarms run better, especially for the host and in solo. Patches that are only needed as a host or client are no longer active the rest of the time.
* Enemy movement uses a lot less bandwidth. Updates are about 40% smaller, and enemies far from everyone are sent less often. Bosses always get full detail.
* Hits, deaths and pickups cost less in big fights, and pickups are now sent together instead of one by one.
* The mod creates a lot less garbage from network messages, the spectator camera, the lobby and the party panel.
* Map generation is a bit faster for the host.
* The allocation numbers in the diagnostics log are more accurate.

## 0.5.5

All players must use the same build: the mod only connects players on the exact same version.

* **Smoother big fights.** Large enemy swarms cost the mod less every frame, on the host and on other players:
  * Enemy movement updates no longer create new lists for every network packet, on either the sending or the receiving side. Each update also skips a few redundant lookups per enemy.
  * Spawning an enemy is cheaper. Its body meshes are found once and remembered while the game reuses that enemy, instead of being searched for again on every spawn. Grave-ghost detection and boss-spawner checks no longer build text for every enemy and object the game creates.
  * Enemy spawn and death events reuse their network buffer instead of making a new one every frame.
  * The camera used to decide which enemies are far away is looked up once a second instead of several times per frame.
  * When a player dies, finding the enemies that were chasing them is cheaper.
* **Distant enemies can no longer stay invisible.** In very long floors the cache that hides far-away enemies could be cleared while some of them were hidden, and those enemies then stayed invisible for good. The cache now unhides enemies before dropping them, and drops the least recently seen enemies first.
* **New performance diagnostics.** Two settings under Diagnostics in the mod config, both off by default: **LogFrameTiming** logs average FPS, the 1% and 0.1% lows, hitch counts and how much of each frame the mod itself used. **LogAllocationRate** logs how much memory the mod allocates, broken down by system. **IntervalSeconds** sets how often they report. Turn them on when reporting a performance problem.

## 0.5.4

All players must use the same build: this release adds multiplayer messages.

* **Tornadoes lift non-host players again, and exploder blasts hit them.** Both looked for the player's movement in the wrong place, so on clients tornadoes did nothing and blasts did no damage or knockback.
* **Graveyard coffins and the crypt work in co-op.**
  * A non-host player opening a coffin was trapped in its zone with nothing to fight, because the coffin never reached the host. Coffins now open for everyone, and the host's ghosts fight whoever is there.
  * When the ghosts die, the key appears for every player. Taking it ends that coffin's fight for everyone, and **every player gets the key**, so the whole party collects the four keys together.
  * Opening the crypt takes everyone in with you. Previously only the player who opened it went in.
  * In the Ghost King's room, non-host players can light the lamps, and the exit gate opens for them when the Ghost King dies. Before, their lamps did nothing for the fight, and the gate stayed shut on their screen, locking them in the room.
  * A coffin someone else opens only pushes you back and darkens your fog if you are standing in its zone.
* **Shared XP no longer drops XP when several players pick it up at once.** Each player sent their XP total and everyone copied the latest one, so when two players gained XP at the same moment, only one of those gains was kept. In big fights the party fell behind on levels. Now each gain is added for everyone, and a player who missed some XP is brought up to the party's total.
* **A level-up or chest no longer locks you out behind the Escape menu.** In multiplayer the Escape menu doesn't always pause the game, so a reward could open behind it. Neither window could then be clicked, and Escape wouldn't close the menu. The Escape menu now closes when a reward window opens.
* **Refreshing your level-up choices restarts the invulnerability timer.** Each successful Refresh gives you the full 8 seconds again, so rerolling no longer eats into your safe time. A Refresh you can't use (none left, or not enough gold) doesn't reset it.
* **Your health bar always shows your own health.** Each time a teammate's character was set up (every floor, and whenever someone joined), the game's health bar could switch to that teammate's health and max health, and stay wrong until you next healed or got hit. After a revive or a floor change, only one of the game's health bars was refreshed. Both are now always yours and up to date.
* **Non-host players no longer get a black screen after being revived.** 0.5.3's revive reset every death screen effect and forced the camera mode, even though a multiplayer death never turns them on. Revive now only undoes what the death actually changed, so your own first- or third-person view is kept. Each step of the revive also runs on its own, so one failing step can no longer leave you stuck dead.
* **Your on-hit and on-kill effects only trigger on your own hits and kills.** Every hit is applied on more than one machine, so lifesteal, Demon Blade, Kevin, Joe's Dagger, Demonic Soul and Blood, Borgor, Blood Magic and the Bullseye, Zooma and Plague passives all reacted to the whole party's damage. Each player lifestealed and stacked off everyone's hits, and Kevin and Joe's Dagger triggered far more often than they should.
* **Elite damage uses the attacker's own Elite Damage stat.** The host applies a non-host player's hits, and the game scaled hits on elites by the host's Elite Damage, so the attacker's own never counted. Damage numbers on elites now show the right value too.
* **Enemies follow the party's average Difficulty.** Enemy health, speed, knockback resistance and spawn rates used only the host's Difficulty, so a non-host player's curses made nothing harder while the host's affected everyone. Damage enemies deal to you still uses your own Difficulty.
* **Teammates' attacks spread like theirs do.** A teammate's arrows, axes and bananas used your Projectiles stat for their spread and movement on your screen. They now use the owner's projectile count.
* **Teammates' character passives no longer affect you.** Each teammate's passive also ran on your game. A teammate playing Dice gave you an extra random stat roll, which can be negative, every time you levelled up. Other passives that react to kills, damage, dodges or Aegis could fire for you as well, and a teammate's Blood Magic gave you its kill bonus too. Only your own character and weapon passives run on your game now.

## 0.5.3

* **Reviving clears a lingering death blackout.** Healthy post-processing settings are captured before death, including inactive effects, and restored after revive. Missing snapshots no longer leave a black vignette behind, and revive explicitly closes the native death camera and restores player camera mode.
* **Teammate animations follow the game's actual animator.** Moving, grounded, idle, grinding and jumping are now copied directly, preserving native animation timing and portal walking overrides. Periodic refreshes recover missed animation updates. Use the updated build on all players for the new animation format.
* **Golden charge shrines match their rewards.** Clients could roll a gold-looking shrine independently while the host treated it as normal. Shrine appearance and gold status now use the host's roll, so gold shrines give legendary stat choices consistently.
* **New party panel.** A panel at the edge of the screen shows every other player: Steam name, character portrait, level, health with a trailing damage indicator, shield, weapons and tomes with their levels, distance with a direction arrow, connection quality, and a glow while they talk. Downed players are greyed out and the arrow points to their revive shrine. It can be turned off, resized or moved to the right edge under Party panel in the mod settings.
* **The co-op enemy spawn bonus no longer snowballs.** Player Count Balance is meant to give the host's summoners a few percent more wave credits (with two players, about +2%, +12% and +22% on stages 1-3). It multiplied the whole credit timer every physics tick, so the bonus compounded: two players got about 1.4x the credits on stage 1 and 3-4x on stages 2-3, keeping the map at the enemy cap. The bonus is now added to each credit payout instead.
* **Reviving uses the game's Interact button.** Revive shrines previously only listened for the E key. They now use the same Interact action as chests and shrines, so rebinding and controllers work, and the prompt shows the bound button.
* **Teammates' Aegis shows their real shield count.** A teammate's Aegis stayed at its starting shield count on your screen. The owner now sends their maximum shield count, and your copy shows it. Shields a teammate has just spent still show as full, because shield use isn't synced.
* **Teammates' projectiles are the right size.** The projectile size sent to other players used only the weapon's own Size upgrades and left out the owner's global Size stat and the weapon's size cap. It now sends the full size the owner's game calculated.
* **Co-op levelling keeps closer to solo pace.** Without shared progress, each player only gets XP from their own kills, while the number of enemies stays close to solo. So each player got about 1/N of the XP and fell well behind (a solo level 35 was about level 26 with two players and 19 with four). Kill XP is now worth 0.8 × the number of players, which brings everyone to about 80% of solo pace. This is part of Player-count balancing and does nothing when shared progress (LevelSync) is on.
* **Charge shrines charge faster with more players in them.** Each extra player standing in a charge shrine adds 25% charge speed: two players charge it 1.25x as fast, four players 1.75x. Previously extra players made no difference.
* **Players who die in the air can be revived.** A player who died mid-air stayed frozen where they died, and their revive shrine could end up in the air too, out of reach. The body now drops to the ground directly below, or back to the last spot they stood on if there is no ground below, and the shrine spawns there.
* **The lobby list scrolls.** With four or more players the list ran out of room, hiding the extra players and the Invite button. It now scrolls, and follows the selection when using a controller or keyboard.
* **Teammate names are readable from further away.** Nameplates shrank with distance until they were unreadable. Beyond about 25 metres they now keep their on-screen size, up to 8x their normal size.
* **Run counters include your teammates.** The chest, pot, shrine and other interactable counters only counted what you used yourself, so in co-op they could never reach the map total. A teammate's use now counts on everyone's screen.
* **The end-of-run damage panel shows only your own damage.** Each player's panel also listed their teammates' weapons, at level 0 with nearly their full damage. It now only counts your own hits.
* **Voice chat fixes.**
  * With three or more players, a client heard every other client as if the host were talking: from the host's position, garbled when both spoke at once, and with the speaking glow on the host. Each voice now comes from the right player.
  * While you're dead, voices fade based on the spectator camera, not your body, so you can hear the player you're watching.
  * Dead players can be heard everywhere at full volume, so a downed player can still call out.
  * Push-to-talk works on controllers. Pick a button under "Push-to-talk controller button" in the mod settings (default: right stick click). It works on any gamepad Rewired supports and alongside the keyboard key.
* **Dead players stay dead to everyone else.** A dead player's health could regenerate above zero, and their game then told everyone they were alive again. Enemies went after the hidden body, the party panel showed them as alive, and the run couldn't end while they were "alive". Health no longer decides it: a dead player stays dead until revived.
* **XP and gold can be picked up straight away for non-host players.** Every pickup the host sent to a client waited an extra 2 seconds before it could be collected, including the XP from the client's own kills. The game spawns kill XP ready to pick up, and now clients get it that way too.
* **A teammate's aura disappears while the final boss holds it.** When the final boss stole a teammate's aura or Aegis, it stayed visible around them on everyone else's screen. It now hides when stolen and comes back when returned.

## 0.5.2

All players must use the same build. Players on different versions can no longer join each other.

* **Non-host players deal damage again.** The host failed to recognise its own replay of a client's hit and discarded it, so client attacks did no damage and showed no damage numbers. The same fault stopped clients replaying host damage, which left boss health bars full on clients until the boss died. Both are fixed.
* **Mismatched mod versions are rejected when joining.** The handshake previously accepted any matching major and minor version, so 0.5.0 and 0.5.1 players could connect and then lose each other's combat traffic. The full version must now match, and the joining player is shown both versions.
* **Quickplay only finds lobbies on your version.** Lobbies now publish their mod version, and Quickplay skips lobbies from other versions (including all lobbies from builds before 0.5.2) instead of joining and being rejected. If none match, it creates a new lobby.

## 0.5.1

All players must use the same updated build. This release changes multiplayer messages and synchronization behavior.

### Performance and networking

* **Enemy spawning is spread across frames.** Ordinary host and swarm spawns default to eight attempts or 2 ms per frame; ordinary client spawns default to four creations or 2 ms. Deferred spawns retain their state, and enemies that die while waiting are removed from the queue. Bosses and immediate attack dependencies keep their required timing. Host budgets are available in Mod settings; a single native spawn can exceed the time budget.
* **Distant enemies receive fewer interpolation updates.** Nearby enemies and bosses update every frame; ordinary distant enemies rotate through updates every 2, 4 or 8 frames. Cached transforms, shared smoothing calculations and skipped unchanged poses reduce Unity calls. Teleports force a position update, stationary poses are reapplied periodically, and disabling grounding also skips its raycasts.
* **Enemy movement snapshots do less work.** Host sampling is spread across frames at roughly 10 samples per second per enemy. Updates are sent when movement diverges from the predicted pose, with a 0.5-second heartbeat. Clients retain spawn velocity and extrapolate for up to 0.6 seconds between snapshots.
* **Distant enemy visuals can be throttled.** `Performance/EnemyVisualThrottling` defaults on. Distance checks are spread across frames, distant body renderers can be hidden, and ordinary client native updates run less often. Nearby enemies, bosses, special attacks and host simulation retain their normal cadence. Visibility is restored when objects return to the pool or the setting is disabled.
* **Distant teammate projectile particles can be hidden.** `Performance/RemoteProjectileVisualThrottling` defaults on, hiding particles beyond 150 units and restoring them within 140. Distance checks use a rotating, bounded pass. Projectile movement, collisions and lifetime continue normally.
* **Crowded targeting and projectile cleanup avoid large scans.** The nearest targeting tier is capped at 35 enemies, bucket removals use indexed lookups, and projectile release removes only that object's registered IDs.
* **Combat traffic is batched.** Client hit batches preserve every hit for host damage and proc processing. Host notifications combine the latest health and cosmetic hit per enemy over 50 ms; deaths remain authoritative. Rejected remote hits and redundant lethal-hit notifications no longer add combat traffic. Hit batches use a compact encoding (shared session stamp, per-batch weapon and attacker tables, variable-length integers), cutting a full 16-hit batch from about 1.2 KB to about 0.5 KB.
* **Enemy spawns, deaths and despawns are batched.** The host combines each frame's enemy lifecycle events into ordered reliable batches instead of sending one packet per enemy, so swarm spawns and area-of-effect wipes no longer flood the connection. A swarm enemy's adjusted maximum health travels inside its spawn entry. Any other message that may refer to an enemy flushes the batch first, so it cannot arrive before that enemy's spawn.
* **Broadcasts serialize once for all recipients.** Queued clients share the completed payload, failed serialization cannot send a partial message, and cleanup disposes pending messages.
* **Messages share packets.** Each send tick hands Steam its whole burst with packet coalescing enabled, then flushes every connection once. Previously each message forced its own UDP packet, so a busy frame paid per-packet and relay overhead dozens of times. Latency is unchanged: everything still leaves at the end of the tick.
* **High-volume messages are smaller.** Enemy snapshots carry one base timestamp per batch with per-enemy deltas and variable-length ids, flags and sequence numbers (about 28 → 21 bytes per enemy; 48 enemies per packet instead of 40). Enemy spawn, death and retarget batches name players through a per-batch table instead of repeating 8-byte Steam ids. Weapon attacks, projectile spawns and player movement send rotations as 7-byte compressed quaternions (under 0.004° error) instead of 16 bytes, and their small integers as variable-length values.
* **Network congestion preserves reliable message ordering.** Receive and send work is budgeted across frames. Reliable messages wait for retry, while movement queues replace outdated snapshots. Connections close with a diagnostic after five seconds of continuous send congestion or when the reliable queue exceeds 4 MiB or 4096 messages.

### Combat, pickups and shared progression

* **Client kill totals follow host-confirmed deaths.** The killer receives total kill credit even if the enemy dies before its client replica is created or after that replica is released. Duplicate death notices and native replay cannot count the same kill twice. Specialized kill statistics still depend on the existing native replay path.
* **Aura ownership is checked against the actual inventory.** Pickup callbacks validate the exact weapon instance, local pickups override ambient remote-player context, and remote controllers ignore local pickup callbacks. Aura replicas cannot announce themselves as local weapons. New diagnostics identify the source and owner of remote aura registrations.
* **Bullseye, Dexecutioner and Soul Harvester respect combat ownership.** Remote Bullseye inventories ignore global enemy events. Dexecutioner replicas follow their owner without applying duplicate executions or hits. Soul Harvester retains local kill attribution until the delayed enemy-release callback.
* **Players stop attacking when dead.** Weapons, active bursts and auras stop dealing damage after death, and remote attacks use their owner's context.
* **Enemies chase a player's current position.** The host still re-chooses each enemy's nearest player on its distance-based schedule (up to every 0.33 s nearby and 3 s far away), but the position it walks toward is now refreshed every frame instead of being frozen until the next re-choice, so close enemies no longer trail behind moving players. The re-choice now always compares every alive player, so an enemy can no longer lock onto a farther player than the nearest one.
* **Enemy state stays consistent across peers.** Spawn messages include the initial target, retargeting avoids redundant sends, and client damage replay preserves host health and hit effects. The first host enemy receives a valid synchronized ID instead of the reserved ID zero.
* **Pickup spawning and collection are more reliable.** Client pools can hold every mirrored pickup ID, early messages wait for pool readiness, and collection acknowledgements and final despawns prevent pickups from lingering or reappearing.
* **Teammates share map exploration.** Nearby fog is revealed around live teammates, respecting the blind challenge.
* **Earned gold can be shared alongside experience.** With the host's Shared progress (level / gold) option enabled, positive gold gains are shared in batches. Spending remains personal, received gains do not apply multipliers again, and duplicate or stale gains are rejected.

* **The enemy spawn multiplier can reduce the enemy cap.** Values below 1.0 previously had no effect; the host now applies the full slider range, with a minimum cap of one enemy. The default is now 1.5 instead of 2.0; existing configs still on the old 2.0 default are moved to 1.5 once, while other custom values are kept.

### Bosses, portals and world events

* **Boss activation portals can spawn correctly on clients.** Host world replay creates the portal at the host's position, with its position and rotation available during initialization.
* **Accepted stage portals recover from cancelled transitions.** If vanilla has not advanced the stage after three seconds of game time, the host retries through the authoritative stage-load path. Duplicate loads are blocked, and failures before advancement rearm the portal.
* **Clients receive the post-boss timer, objective and final ghost swarm.** Host boss-death state selects the correct portal or survival objective and applies the adjusted stage timer. Final-swarm state updates client ghost timers and HUD without creating a separate local ghost summoner.
* **Boss lamps and shrine charging visuals follow the host.** Clients apply host lamp changes and accepted shrine charging state.
* **Final-boss weapon steal and return icons follow the affected player.** Cosmetic events place the icons above their owner and animate them toward the boss. Duplicate and stale events are rejected, and pending animations expire if the scene never becomes ready.
* **Exploder warnings and blasts are synchronized by the host.** Clients replay the host's warning and explosion position, radius and damage without starting duplicate local explosions. Damage checks use the local player's body, and replay works even when the enemy replica is missing or already released.
* **Tornado spawning and movement are synchronized by the host.** Clients receive tornado motion and lifecycle updates, interpolate the visuals, and apply lift to their own player. Random client creation and respawns are suppressed.

### Rewards and pause synchronization

* **Challenge shrines reward every player.** Clearing a challenge shrine's enemies previously spawned the reward chest only on the host. The host now announces the completion and each client spawns its own chest at the same spot, marks its shrine as used and counts the completion for its shrine stats and quests.
* **Your health bar shows your own health.** Each teammate's avatar carried a hidden copy of the game's player health that reacted to your stat changes, pickups, landings, lifesteal and level-ups. That copy was never damaged, and the HUD redrew from whichever health raised the event, so your bar could jump to full or show a stale maximum until you next took damage or healed. Teammate avatars no longer listen to those events.
* **Teammate health bars recover from missed updates.** Player state is resent every two seconds even when unchanged, so a state that arrived before a teammate's avatar existed (for example at the start of each floor) no longer leaves their bar hidden or stale until their health next changes.
* **Eggs reward every player.** When the host's escaped frogs are all killed, each client now resolves the egg reward against its own save: the first clear unlocks the egg achievement, later clears spawn a chest. Previously only the host was rewarded.
* **Host enemies keep their special movement.** The host's nearest-player targeting no longer overrides enemies being pulled toward a point, enemies following a scripted target (egg frogs fleeing to their roaming marker) or enemies keeping their distance from a player. They previously walked straight at the closest player.

* **Reward choices pause the whole party when host pause sync is enabled.** Level-ups, chests, shrines, Moai and other encounter rewards share pause ownership. Queued choices keep the pause active until the last window closes, and reward opening cannot resume the host prematurely.
* **Closing a client popup cancels pending pause requests.** A late host confirmation can no longer leave the game paused after the requesting window has closed.
* **Shrine rewards queue reliably behind other popups.** Charge shrine completion grants one reward per shrine to each player. Normal and golden reward context stays with its queued reward, duplicate grants are blocked, and live encounters are no longer incorrectly deferred to the next map.
* **Reward input grace defaults to 1.0 second.** The duration is available in Mod settings and filters popup submit/cancel input so gameplay actions such as double jump do not accidentally select a reward. Chest opening and reward-window handling also prevent stuck encounters.

### Stability and diagnostics

* **Remote combat components register correctly with IL2CPP.** Managed combat caches are hidden from native registration, wrapper constructors are supplied, and registration errors identify the failing component.
* **Destroyed objects and startup state are handled more safely.** Aura attachment uses cached combat controllers, invalid minimap arrows are removed before their targets are read, pickup readiness uses the correct property, and chat inherits its parent's persistent lifetime. Queued messages check that their connection is still current.
* **Logs explain failures and synchronization state.** Warnings and errors retain useful context and exception stacks. Repeated messages report suppressed counts, and pause, connection and unmapped enemy-hit diagnostics identify the relevant state or object.
* **Verbose logging has a bounded cost.** Output is capped at 100 entries per second, disabled or over-budget messages skip argument formatting, and skipped counts are summarized.
* **The F3 network profiler is cheaper and more informative.** It samples traffic while hidden without formatting or sorting the display, caches message names and GUI objects, and avoids a Unity clock read per packet. The overlay shows send/receive message rates and session byte totals, distinguishes all 16-bit message types, and excludes transport overhead from its payload figures.

## 0.5.0

### Enemies and pickups

* **Old packets stay in the old round.** Enemy and pickup messages now identify their match and round, preventing delayed updates from affecting a later floor.
* **Enemies keep the right identity on every machine.** The mod maps host enemy IDs to each client's local IDs without changing the IDs the game uses for removal and pooling.
* **Enemy health and kill credit stay consistent.** Damage is attributed to the authenticated sender, and late movement updates can no longer restore lost health.
* **Enemy spawns land on valid ground.** The host checks multiplayer spawn positions and falls back to the game's placement when needed.
* **Pickups follow the host's state.** Values and collection status stay in sync for merged pickups and private XP orbs.

### Bosses, portals, and world events

* **Boss spawners wait for a real boss.** Clients complete the interaction only after the host creates the boss, including when the interactable is nested inside the spawner prefab.
* **The final boss and pylons synchronize after the arena intro.** Clients receive a retryable boss snapshot and activate the same pylons as the host.
* **Teammates appear in the final boss arena.** Multiplayer player setup now runs in that scene, so the party remains visible and available as boss targets.
* **The final boss portal takes the whole party.** The host announces the transition, and portal matching no longer depends on an ID that may be missing.
* **Hidden portals open when used.** Portals concealed until earned are revealed and activated correctly during the party transition.
* **Client-cracked eggs hatch for everyone.** The host runs the frog event and removes the egg on every screen.
* **Nested interactions stay synchronized.** Replaying shrines and final boss triggers no longer sends duplicate network events.

### Combat, rewards, and survival

* **Weapons keep firing throughout a floor.** Remote attacks return their pooled objects, preventing fast-firing weapons from exhausting the shared pool.
* **Kills reward the right player.** Clients no longer gain gold or kill statistics from a teammate's kill.
* **Kill XP belongs to the killer when level sync is off.** Only the killer sees and collects those XP orbs; XP from chests, shrines, and pots remains shared.
* **Dead players stop moving and dealing aura damage.** Death freezes the player until revival and suppresses aura attacks while dead.
* **Runs end when the last player dies.** Zero health counts as death, the game-over sequence completes, and the end of the run reaches the whole lobby.
* **Revive orbs are easier to see.** Their visual size has been increased.

## 0.4.3

### Enemies and combat

* **Enemy deaths are now decided by the host alone.** Clients report hits instead of killing enemies locally, so an enemy can no longer die on one screen while still chasing someone on another, or be killed twice.  
* **Ghosts and bosses now aim at the same player on every machine.** Their target rotation was running only on the host and was never sent out, so clients could see a boss chasing someone it had already stopped chasing.  
* **Fixed enemies dropping out of sync late in long runs.** Past a few thousand spawns, newly spawned enemies were silently untracked.
* **Better host performance with a lot on screen**, from removing per-enemy work that accumulated over the course of a run.

### Other fixes
* **Fixed runs that could get stuck after the last player died.** Ending the run replayed a copy of the game's death sequence taken back when the lobby was created, which by then pointed at objects that no longer existed. It failed part-way through, so the game-over never happened and the host was left alive in a run everyone else had already lost. The death sequence now runs from the game's own live state.
* **Challenge shrines no longer break the rest of the run for clients.** Activating one threw an error on every single enemy death from then on, and other players were handed a free chest the moment any enemy died. The challenge and its reward are now decided by the host alone.
* **The main-menu message popup stays up for 20 seconds** instead of 8, so there's time to read it.

## 0.4.2

### New and improved

* **Bonk With Friends now has its own in-game settings tab.** Change lobby size, multiplayer balance, voice chat, save protection, and other mod options without editing a config file. The page supports controller navigation and scrolling just like the game's other settings.  
* **Proximity voice chat.** Talk to your teammates in game — voices fade with distance, so someone across the map is quiet and someone next
to you is clear. Choose open mic or push-to-talk, rebind the talk and mute keys, and set playback volume and the full-volume/silence distances
from the mod settings tab. A speaking indicator shows on teammates' nameplates, and there's a loopback test to check your mic before a run.  
* **Multiplayer stays more responsive on slow or unstable connections.** New movement, animation, enemy, boss-orb, and tumbleweed updates replace older queued ones instead of making the game catch up through stale information. Important events such as deaths, damage, spawns, portals, and progression still arrive in order.  
* **Joining and creating lobbies is more reliable.** Duplicate requests and late Steam callbacks no longer leave the lobby screen stuck or put you in the wrong lobby. Invitations received during another lobby operation are handled once that operation finishes, and the screen now shows when it is connecting, searching, or leaving.  
* **Multiplayer balance can scale with the lobby.** Optional player-count balancing adjusts summoner waves, free chest frequency, and graveyard boss lamps as more players join. Optional per-enemy health scaling is also available and remains off by default.

### Bosses, portals, and progression

* **Boss portals stay locked until the boss is actually dead.** A client can no longer unlock a portal early by reporting a premature enemy death.  
* **Portals can only be used once.** When several players interact at the same time, the host accepts one request and moves the lobby together instead of starting overlapping transitions.  
* **Fixed two stage bosses spawning when players activated the boss spawner together.** The spawner now fires once, and defeating that boss correctly opens the exit.  
* **Clients start on the host's exact map, tier, seed, and challenge.** Match settings travel inside the start signal itself, so they can no longer arrive after it or be missed entirely.  
* **The "waiting for players" screen no longer locks up.** Readiness is re-handshaked every second, players who disconnect mid-wait are dropped from the wait instead of blocking it, and the wait times out and proceeds rather than stalling — with time and input always restored on exit.  
* **Challenges now apply and reset correctly in multiplayer.** The selected challenge is shared with everyone at match start and no longer sticks around after the host clears it.

### Combat and player fixes

* **Kills now credit the right player.** Money and run statistics go to the teammate who landed the killing blow.  
* **Hats now show on teammates**, including hat changes made while everyone is still in the lobby.  
* **Revives now restore the minimap properly.** It follows you again instead of remaining at the place where you died.  
* **Fixed the large white box that could appear under a revived player's health bar.**

### World synchronization

* **Challenge shrines no longer spend summoner credits or spawn waves twice.** The host handles the activation and shares the result.  
* **Shady Guys and Microwaves now have the same rarity and glow for everyone.**  
* **Desert storms now begin and end at the same time for the whole lobby.**  
* **Tumbleweeds are shared.** Everyone sees them in the same place, and any player can pop them.  
* **Character-fight bosses now spawn when a client starts the fight.**  
* **Crypt pots, free chests, and the crypt exit now work for everyone.** Triggering the exit also starts the escape timer for the whole lobby.  
* **Desert graves and the Skeleton King statue no longer remain behind for the player who used them.**  
* **Enemies no longer freeze at an invisible boundary in crypts and distant boss rooms.**  
* **Mine-cart loot rails now spawn for everyone.**  

### Saves and stability

* **Failed ghost-item interactions no longer risk crashing the game.**  
* **Reduced unnecessary reliable network traffic** by removing unused messages and sending time-sensitive updates through the faster snapshot path.

## 0.4.1
* **Fixed revives leaving you half-dead.** Getting revived (shrine or portal) now properly brings you back: the health bar refills, your character animates again instead of freezing in place, the gray death tint on the screen fades, and the music comes back on.
* **Bigger, easier-to-use revive shrines.** The revive interaction sphere is larger and more forgiving to walk into, so bringing a downed teammate back feels less finicky.
* **Health bars on remote teammates.** Each remote player's nameplate now shows a health bar with their current/max HP, so you can tell who's in trouble at a glance. It hides while they're dead and scales/color-shifts from green to red as they take damage.
* **Fixed player health not syncing during normal play.** Health, max health, and shields were only being broadcast on death, revive, or level-up — so remote health bars (and any health-based UI) never reflected live damage and healing. They now update in real time.
* **Health bars now appear immediately on spawn** with correct values. The owning player pushes their real current state to everyone when the spawn completes, instead of the bar waiting for the first hit or assuming a default value.
* **Fixed enemies getting stuck glowing white after being hit.** On clients, an enemy's hit-flash (the white material that briefly appears when it takes damage) wasn't always getting restored when its synced HP reached 0, leaving it permanently white. The flash is now tracked per enemy and the base material is restored reliably when it ends.
* **The Back button is now how you leave a lobby.** Pressing ESC no longer kicks you out of the multiplayer screen by accident — you have to explicitly hit Back, which leaves the Steam lobby and returns you to the main menu.
* **The message-of-the-day popup only appears when there's actually something new.** It used to pop up every time you opened the main menu; now it only shows when the message has changed since you last saw it.

## 0.4.0
* **New: Quickplay!** Want to play with strangers? Hit the Quickplay button and you'll automatically join an open public lobby — or if none are available, one is created for you and other Quickplay players can join. Lobbies close to new joiners once the match starts.
* **The portal now takes everyone to the next stage together.** Any player can use it — the whole lobby moves as one. No more ending up on different stages than your friends.
* **Going through the portal revives dead teammates**, so nobody starts the next stage as a spectator.
* **Smoother enemy movement**, especially when the screen is full of them.
* **Fixed several bugs where a second run in the same lobby would behave strangely**, and made loading more reliable when players' machines load at different speeds.

## 0.3.4
* Remote weapon attacks should now show up properly for other players.

## 0.3.3
* Fixed players starting a level before it finished loading for everyone — the game now waits until all players have the full world (chests, shrines, quests) before starting.
* Fixed remote players showing up in the wrong position or sliding away from where they actually are.
* Fixed pickups and gold sometimes getting stuck and refusing to be collected.
* Reduced log spam.

## 0.3.2
* **Version Sync:** Updated the internal plugin version number to ensure everyone playing together is on the correct build.

## 0.3.1

* **Performance & Garbage Collection (GC) Overhaul:** 
  * Reworked some core network types under the hood — the game was doing way more memory cleanup than it needed to mid-match.
  * The targeting and enemy systems now recycle objects instead of constantly creating new ones (implemented zero-allocation object pooling for networking and spatial grids).
  * Converted high-frequency network payload data (like `EnemyState`, `PlayerInfo`, and `BossInfo`) from classes to structs to completely bypass heap allocations.
  * Replaced `Tuple` with `ValueTuple` in transform synchronization to eliminate continuous reference allocations.
  * Ripped out LINQ in a few critical spots (like boss orb targeting and enemy special attacks) and replaced it with manual loops and static pre-allocated buffers.
* **State Management & Stability:**
  * Match cleanup was kind of scattered before — it now all happens in one place when a match ends (`MatchContext.EndMatch`). No more weird leftover state bleeding into the next round.
* **Build & Logging Improvements:**
  * Debug logs are now completely gone from release builds, not just silenced. This saves CPU cycles by stripping out string formatting entirely when compiling for Release.
  * Fixed Visual Studio/Rider solution mapping so `Debug` and `Release` configurations display correctly in the editor UI.

## 0.3.0

* **Framework Migration:** We’ve officially moved the mod off MelonLoader and over to BepInEx 6 IL2CPP. This makes installation through r2modman way smoother and gives us better stability overall.
* **Massive Under-the-Hood Rewrite:** Completely gutted and rebuilt how the mod handles multiplayer sessions (`MatchContext`). This fixes quite a few issues.
* **Combat & Synced Interactables:** Enemies now sync their attacks and physics properly. Chests, shrines, and other interactables are also fully synced. 
* **New Features: Spectator Mode & Revives:** If you die, you aren't just stuck staring at a wall anymore. You'll enter Spectator Mode to watch your friends, and they can bring you back via the new Revive Feature.
* **Forest and Desert Playable:** We've ironed out the majority of the desyncs for the first two biomes. Forest and Desert are now running really well in co-op.
* **Bug Fixes:** 
  * Fixed the annoying "ghost pickup" bug where XP orbs would get stuck floating in the air.
  * Fixed the soft-lock where players would get stuck forever at the spawn portal if they loaded into the map a few seconds behind the host.

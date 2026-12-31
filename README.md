# BonkWithFriends

Play Megabonk in co-op with your friends over Steam. No port forwarding needed.

## Features

* **Synced runs:** maps, enemies, bosses, weapons, chests, shrines and pickups are shared by the whole party.
* **Revives:** when you die you spectate your teammates, and they can bring you back at your revive shrine. The run ends when everyone is dead.
* **Shared chests:** when someone opens a chest, every other living player gets a reward too.
* **Boss rally:** if you're far away when a stage boss is summoned, you can teleport to the fight.
* **Party panel:** see your teammates' health, level, weapons, distance and ping.
* **Voice and text chat:** voice gets quieter with distance during a run.
* **Team ping:** mark a spot, enemy or object for everyone with a beam and a minimap arrow.
* **Team stats:** the end screen shows everyone's damage, kills and revives.
* **Endless:** keep going to the next map after the final boss. The host turns it on in the lobby.
* **Team quests:** 20 co-op quests that give silver.
* **Co-op challenges:** pick an extra rule for the run in the lobby and win silver.
* **Shared unlocks:** what one player has unlocked can show up for everyone during the run.
* **Content check:** warns you and the host when you join with different game content.
* **Quickplay:** join a public lobby, or open one if there are none.

Lobbies hold 4 players by default.

## Installation

**With a mod manager:** install BonkWithFriends from Thunderstore and start the game from the mod manager.

**Manually:**

1. Download [BepInExPack IL2CPP](https://thunderstore.io/package/BepInEx/BepInExPack_IL2CPP/) 6.0.794 or newer and put the contents of its `BepInExPack` folder into your Megabonk folder.
2. Download the latest release zip and extract it into its own folder inside `BepInEx/plugins/`.
3. Start the game with Steam running.

Everyone in the lobby needs the same version of the mod.

## How to play

1. Click **Multiplayer** in the main menu.
2. Click **Create multiplayer game** to host, or **Quickplay** to find a public lobby.
3. To join a friend, accept their Steam invite, or right-click them in your Steam friends list and choose **Join Game**.
4. Pick a character and click **Ready**. The host also picks the map. The run starts once everyone is ready.

## Controls

| Action | Keyboard / mouse | Controller |
|---|---|---|
| Open chat, send message | Enter | |
| Team ping | Middle mouse button | |
| Teleport to the boss | T | Y / Triangle |
| Push to talk (when turned on) | V | Right stick click |
| Mute your microphone | F8 | |
| Revive a teammate | Interact | Interact |

The microphone is open by default. You can switch to push to talk or turn it off in the settings.

## Settings

The mod adds a **Mod** tab to the game's settings window. Every option is also in `BepInEx/config/com.BWFTeam.BonkWithFriends.cfg`.

These are the ones hosts change most often:

| Setting | Default | What it does |
|---|---|---|
| `MaxPlayers` | 4 | Player limit |
| `EnemySpawnRate` | 1.5 | How fast enemies spawn |
| `EnemyHpModifer` | 1.5 | Enemy health |
| `LevelSync` | off | Share XP, levels and earned gold |
| `PauseSync` | off | Pause for everyone while someone is in a menu or picking a reward. Rewards are picked automatically after 30 seconds |
| `SharedChests` | on | Everyone gets a reward from opened chests |
| `SharedUnlocks` | on | Everyone can find what one player has unlocked |
| `ChestPricePerExtraPlayer` | 0.25 | Extra chest cost per additional player |

## Bugs and feedback

Report bugs and desyncs on our [Discord](https://discord.gg/wqw3yBb6Wd). Please attach `BepInEx/LogOutput.log` and say whether you were the host. The log is overwritten every time the game starts, so copy it first.

## Building

You need the .NET SDK (6.0 or newer).

```
dotnet restore src/Megabonk.BonkWithFriends/Megabonk.BonkWithFriends.csproj
dotnet build src/Megabonk.BonkWithFriends/Megabonk.BonkWithFriends.csproj -c Release --no-restore
```

The DLL ends up in `build/Release/net6.0/`.

The build uses these files from `libs/`:

* `libs/BepInEx/core` and `libs/BepInEx/interop`: from a Megabonk install with BepInEx 6 IL2CPP. BepInEx creates `interop` the first time the game starts.
* `libs/Steamworks.NET/Steamworks.NET.dll`

The UI is made in the Unity project in `src/Unity.BonkWithFriends`.

See the [changelog](src/Megabonk.BonkWithFriends/CHANGELOG.md) for what's new.

## Support

The mod is free. If you enjoy it, you can support development on [Patreon](https://www.patreon.com/cw/syncstudios).

## License

Copyright (c) 2026 SyncStudios. Released under the [MIT License](LICENSE). Third-party files in `libs/` and `dll/` keep their own licenses.

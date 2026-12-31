using System;
using BepInEx.Configuration;
using UnityEngine;

namespace Megabonk.BonkWithFriends
{
    public enum VoiceChatMode
    {
        OpenMic,
        PushToTalk,
        Disabled
    }

    // Push-to-talk button, read through Rewired's gamepad template.
    public enum VoiceGamepadButton
    {
        None,
        LeftStickClick,
        RightStickClick,
        DPadUp,
        DPadDown,
        DPadLeft,
        DPadRight,
        LeftBumper,
        RightBumper,
        Back
    }

    public enum PartyHudSide
    {
        Left,
        Right
    }

    public static class Preferences
    {
        public static ConfigEntry<int> MaxPlayers;
        public static ConfigEntry<float> EnemySpawnRate;
        public static ConfigEntry<float> EnemyHpModifer;
        public static ConfigEntry<float> EnemyDmgModifer;
        public static ConfigEntry<float> EnemySpeedModifer;
        public static ConfigEntry<float> EnemyRetargetInterval;
        public static ConfigEntry<bool> LevelSync;
        public static ConfigEntry<bool> EnemyVisualThrottling;
        public static ConfigEntry<bool> RemoteProjectileVisualThrottling;
        public static ConfigEntry<bool> HostEnemySpawnBudgeting;
        public static ConfigEntry<int> HostEnemySpawnsPerFrame;
        public static ConfigEntry<float> HostEnemySpawnBudgetMs;
        public static ConfigEntry<int> ClientEnemySpawnsPerFrame;
        public static ConfigEntry<float> ClientEnemySpawnBudgetMs;
        public static ConfigEntry<bool> PauseSync;
        public static ConfigEntry<bool> PlayerCountBalance;
        public static ConfigEntry<bool> EnemyHpPlayerScaling;
        public static ConfigEntry<bool> VerboseLogging;
        public static ConfigEntry<bool> BepInExConsole;
        public static ConfigEntry<float> RewardInputGraceSeconds;
        public static ConfigEntry<KeyCode> PingKey;
        public static ConfigEntry<bool> SharedChests;
        public static ConfigEntry<float> ChestPricePerExtraPlayer;
        public static ConfigEntry<bool> EndlessRun;
        public static ConfigEntry<bool> SharedUnlocks;

        public static ConfigEntry<bool> BossRally;
        public static ConfigEntry<float> BossRallyDistance;
        public static ConfigEntry<float> BossRallyCountdownSeconds;
        public static ConfigEntry<float> BossRallyInvincibilitySeconds;
        public static ConfigEntry<KeyCode> BossRallyTeleportKey;

        public static ConfigEntry<bool> DiagnosticsAllocation;
        public static ConfigEntry<bool> DiagnosticsFrameTiming;
        public static ConfigEntry<float> DiagnosticsIntervalSeconds;

        public static ConfigEntry<bool> VoiceChatEnabled;
        public static ConfigEntry<VoiceChatMode> VoiceMode;
        public static ConfigEntry<KeyCode> VoicePushToTalkKey;
        public static ConfigEntry<VoiceGamepadButton> VoicePushToTalkButton;
        public static ConfigEntry<KeyCode> VoiceMuteSelfKey;
        public static ConfigEntry<bool> VoiceSelfMuted;
        public static ConfigEntry<float> VoiceVolume;
        public static ConfigEntry<float> VoiceProximityMinDistance;
        public static ConfigEntry<float> VoiceProximityMaxDistance;

        public static ConfigEntry<bool> PartyHud;
        public static ConfigEntry<float> PartyHudScale;
        public static ConfigEntry<PartyHudSide> PartyHudPosition;

        internal static void Init(ConfigFile config)
        {
            MaxPlayers = config.Bind("General", "MaxPlayers", 4, "Max number of players in a match");

            EnemySpawnRate = config.Bind("General", "EnemySpawnRate", 1.5f, "Enemy Spawn Multiplier");

            EnemyHpModifer = config.Bind("General", "EnemyHpModifer", 1.5f, "Increases Enemy HP - 2.0f is double");
            EnemyDmgModifer = config.Bind("General", "EnemyDmgModifer", 1.0f, "Increases Enemy Damage - 2.0f is double");
            EnemySpeedModifer = config.Bind("General", "EnemySpeedModifer", 1.0f, "Increases Enemy Speed - 2.0f is double");

            EnemyRetargetInterval = config.Bind("General", "EnemyRetargetInterval", 10.0f, "Seconds between server-side enemy special-attack target rotations. 0 disables periodic rotation (on-death and on-spawn retarget still apply).");

            LevelSync = config.Bind("General", "LevelSync", false, "Shared progress (level / gold): share levels, XP and positive earned gold when enabled on the host. Spending remains personal.");
            EnemyVisualThrottling = config.Bind("Performance", "EnemyVisualThrottling", true, "Reduce distant ordinary enemy updates on clients and hide enemy renderers beyond 150 units from the viewing camera. Host simulation, bosses and nearby enemies keep their normal update cadence.");
            RemoteProjectileVisualThrottling = config.Bind("Performance", "RemoteProjectileVisualThrottling", true, "Hide distant teammate projectile particles beyond 150 units, showing them again within 140 units. Projectile movement, collisions and lifetime continue normally.");
            HostEnemySpawnBudgeting = config.Bind("Performance", "HostEnemySpawnBudgeting", true, "Spread ordinary host summoner spawn bursts across rendered frames. Unspent credits are retained. Bosses, challenges and scripted spawns keep native timing.");
            HostEnemySpawnsPerFrame = config.Bind("Performance", "HostEnemySpawnsPerFrame", 8, "Maximum ordinary host summoner card/spawn attempts per rendered frame (1-64), shared across summoners and physics ticks.");
            HostEnemySpawnBudgetMs = config.Bind("Performance", "HostEnemySpawnBudgetMs", 2f, "Ordinary host spawning time budget in milliseconds (0.1-10). Checked between cards; one native spawn cannot be interrupted. At least one attempt is allowed per frame.");
            ClientEnemySpawnsPerFrame = config.Bind("Performance", "ClientEnemySpawnsPerFrame", 4, "Maximum ordinary enemy creations per client frame (1-64). Bosses and enemies required by a special attack bypass the queue.");
            ClientEnemySpawnBudgetMs = config.Bind("Performance", "ClientEnemySpawnBudgetMs", 2f, "Client enemy creation time budget in milliseconds (0.1-10). At least one queued spawn is processed; a single native spawn cannot be interrupted.");
            PauseSync = config.Bind("General", "PauseSync", false, "When enabled on the host, pause gameplay for everyone while any player has a pause menu, level-up, chest, shrine or other reward choice open. Rewards are then picked automatically after 30 seconds.");

            PauseSync.SettingChanged += OnPauseSyncSettingChanged;


            PlayerCountBalance = config.Bind("General", "PlayerCountBalance", true, "Scale summoner wave credits, free-chest spawn chance, boss-lamp charge time and (with LevelSync off) kill XP with the number of players in the match.");
            EnemyHpPlayerScaling = config.Bind("General", "EnemyHpPlayerScaling", false, "Additional per-type enemy HP scaling (bosses/elites tougher) that grows with player count and stage. Stacks with EnemyHpModifer.");

            VerboseLogging = config.Bind("Logging", "VerboseLogging", false, "Enable detailed gameplay logs. Warnings, errors, and key lifecycle diagnostics are always logged; repeated warnings/errors are summarized.");
            VerboseLogging.SettingChanged += OnVerboseLoggingChanged;
            BepInExConsole = config.Bind("Logging", "BepInExConsole", false, "Show the BepInEx console window. Off by default: every line written to the console blocks the game's main thread. The mod writes this choice to BepInEx's own [Logging.Console] Enabled setting, so it applies to every mod and takes effect from the next launch.");
            RewardInputGraceSeconds = config.Bind("General", "RewardInputGraceSeconds", 1.0f, "Seconds to ignore UI submit/cancel presses when a reward, chest, or level-up window opens in multiplayer. 0 disables the grace period.");

            SharedChests = config.Bind("General", "SharedChests", true, "Host setting, fixed when a match starts. A chest opened by one player also gives every other living player its reward for free; only the player who opened it pays.");
            ChestPricePerExtraPlayer = config.Bind("General", "ChestPricePerExtraPlayer", 0.25f, "Host setting, fixed when a match starts. With SharedChests on, a bought chest costs this much more for each player beyond the first (0.25 = +25% per extra player; 0 = no increase; at most 10). Free chests stay free.");
            EndlessRun = config.Bind("General", "EndlessRun", false, "Host setting, also a button in the lobby. Beating a map's final boss takes you to the next map instead of ending the run. Needs Forest or Desert.");
            SharedUnlocks = config.Bind("General", "SharedUnlocks", true, "Host setting, fixed when a match starts. Items, weapons and tomes that one player has unlocked can show up for everyone during the run. Nobody's save changes.");
            PingKey = config.Bind("General", "PingKey", KeyCode.Mouse2, "Key that marks the spot, enemy or object you are looking at for the whole team: a beam of your colour and an arrow on the minimap, for 6 seconds. Mouse2 is the middle mouse button. None disables it.");

            BossRally = config.Bind("Boss Rally", "BossRally", true, "Host setting. When a stage boss is summoned and a living teammate is farther than BossRallyDistance, delay the spawn by BossRallyCountdownSeconds and offer far teammates a teleport to the boss.");
            BossRallyDistance = config.Bind("Boss Rally", "BossRallyDistance", 400f, "Host setting. Teammates farther than this from the boss spawner (world units) are offered the teleport.");
            BossRallyCountdownSeconds = config.Bind("Boss Rally", "BossRallyCountdownSeconds", 5f, "Host setting. Seconds between summoning the boss and the boss spawning while the teleport is offered (1-15).");
            BossRallyInvincibilitySeconds = config.Bind("Boss Rally", "BossRallyInvincibilitySeconds", 3f, "Host setting. Seconds a teleported player stays invulnerable after the boss spawns (0-10). They are also invulnerable from the teleport until the spawn.");
            BossRallyTeleportKey = config.Bind("Boss Rally", "BossRallyTeleportKey", KeyCode.T, "Key that accepts the boss teleport offer. The controller Y / Triangle button also accepts.");

            DiagnosticsAllocation = config.Bind("Diagnostics", "LogAllocationRate", false,
                "Log CoreCLR allocations every reporting window: total KB/s and KB/frame, GC generation counts, heap size, and a " +
                "per-site breakdown of instrumented mod paths (enemy spawn, movement batch, interpolation, network send/receive). " +
                "The total is process-wide and can include other managed plugins; metered regions are mod-specific, and game-side " +
                "IL2CPP allocations are never counted. Off by default. Compare a window with no enemies against one during a swarm: " +
                "a rate that does not move with the enemy count is not the enemy stream.");
            DiagnosticsFrameTiming = config.Bind("Diagnostics", "LogFrameTiming", false,
                "Log frame timing every reporting window: average FPS, the 1% and 0.1% lows, the worst frame, how many frames took " +
                "over 33 ms, 100 ms and 250 ms, the mod's own per-frame cost (average, p99, max) and the GC gen-2 count, plus the " +
                "enemy and player count the window was measured in. Off by default. Averages hide stutter - the lows and the hitch " +
                "counts are what show it. The mod cost separates 'the frame was slow' from 'the mod made the frame slow'.");
            DiagnosticsIntervalSeconds = config.Bind("Diagnostics", "IntervalSeconds", 10f,
                "How long each diagnostics report window covers, in seconds (1-300). The default of 10 seconds gives a stable rate; " +
                "shorten it to catch a spike as it happens, lengthen it to average out noise.");

            MigrateConfig(config);

            VoiceChatEnabled = config.Bind("Voice", "VoiceChatEnabled", true, "Legacy global voice-capture toggle. When false, it disables microphone capture regardless of VoiceMode.");
            VoiceMode = config.Bind("Voice", "VoiceMode", VoiceChatMode.OpenMic, "Microphone mode: OpenMic, PushToTalk, or Disabled. Push-to-talk keeps Steam recording warm and gates only transmission.");
            VoicePushToTalkKey = config.Bind("Voice", "VoicePushToTalkKey", KeyCode.V, "Key held to transmit while VoiceMode is PushToTalk. Set to None to leave push-to-talk unbound.");
            VoicePushToTalkButton = config.Bind("Voice", "VoicePushToTalkButton", VoiceGamepadButton.RightStickClick, "Controller button held to transmit while VoiceMode is PushToTalk (works alongside the key). None disables it.");
            VoiceMuteSelfKey = config.Bind("Voice", "VoiceMuteSelfKey", KeyCode.F8, "Key that toggles your outgoing voice mute. Set to None to leave the hotkey unbound.");
            VoiceSelfMuted = config.Bind("Voice", "VoiceSelfMuted", false, "Whether your outgoing voice is currently muted. This can also be toggled with VoiceMuteSelfKey.");
            VoiceVolume = config.Bind("Voice", "VoiceVolume", 1.5f, "Playback volume multiplier for other players' voices (0.0 - 4.0). 1.0 is baseline; higher is louder.");
            VoiceProximityMinDistance = config.Bind("Voice", "VoiceProximityMinDistance", 5.0f, "In-game proximity chat: distance (world units) within which a teammate's voice is at full volume.");
            VoiceProximityMaxDistance = config.Bind("Voice", "VoiceProximityMaxDistance", 45.0f, "In-game proximity chat: distance (world units) beyond which a teammate's voice fades to silence.");

            PartyHud = config.Bind("Interface", "PartyHud", true, "Show the party panel with each player's health, shield, level, loadout, distance and ping.");
            PartyHudScale = config.Bind("Interface", "PartyHudScale", 1.0f, "Size of the party panel (0.6 - 1.6).");
            PartyHudPosition = config.Bind("Interface", "PartyHudPosition", PartyHudSide.Left, "Screen edge for the party panel: Left or Right.");
        }

        // Updates old default values once per config file. Only if the value is still the old
        // default, and never again, so the player can set it back.
        private static void MigrateConfig(ConfigFile config)
        {
            var configVersion = config.Bind("Internal", "ConfigVersion", 0, "Settings migration marker. Do not edit.");

            if (configVersion.Value < 1)
            {
                // 0.5.1: enemy spawn multiplier went from 2.0 to 1.5.
                if (Math.Abs(EnemySpawnRate.Value - 2.0f) < 0.0001f)
                    EnemySpawnRate.Value = 1.5f;
                // 0.5.1: reward grace went up to 1.0 seconds (was 0.3, then 0.8).
                float grace = RewardInputGraceSeconds.Value;
                if (Math.Abs(grace - 0.3f) < 0.0001f || Math.Abs(grace - 0.8f) < 0.0001f)
                    RewardInputGraceSeconds.Value = 1.0f;
                configVersion.Value = 1;
            }
        }

        private static void OnVerboseLoggingChanged(object sender, EventArgs args) =>
            ModLogger.RefreshVerboseLogging();

        private static void OnPauseSyncSettingChanged(object sender, EventArgs args) =>
            Networking.Handlers.PauseSyncSystem.OnHostOptionChanged(PauseSync.Value);
    }
}

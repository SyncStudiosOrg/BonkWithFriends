using Megabonk.BonkWithFriends.Steam;
using System;
using Megabonk.BonkWithFriends.Networking.Steam;
using Steamworks;

namespace Megabonk.BonkWithFriends.Managers
{
    // Everything for one match. Created at match start, disposed when going back to the lobby or
    // menu.
    public class MatchContext : IDisposable
    {
        public static MatchContext Current { get; private set; }

        public GameStateManager GameState { get; private set; }
        public Items.PickupSpawnManager Pickups { get; private set; }
        public SpawnSyncManager SpawnSync { get; private set; }
        public World.SpawnedObjectManager SpawnedObjects { get; private set; }
        public Enemies.EnemySpawnManager EnemySpawn { get; private set; }
        public Enemies.HostEnemyManager HostEnemies { get; private set; }
        public Enemies.RemoteEnemyManager RemoteEnemies { get; private set; }
        public Enemies.EnemyRetargetManager EnemyRetarget { get; private set; }
        public Enemies.SmartSpatialTargeting SmartSpatial { get; private set; }
        public Enemies.FinalBossOrbManager FinalBossOrbs { get; private set; }
        public Enemies.FinalBossSyncManager FinalBossSync { get; private set; }
        public Revive.ReviveShrineManager ReviveShrines { get; private set; }
        public Player.LocalPlayerManager LocalPlayer { get; private set; }
        public Player.RemotePlayerManager RemotePlayers { get; private set; }
        public Server.NetworkTimeSync TimeSync { get; private set; }
        private SteamNetworkLobby _subscribedLobby;

        private MatchContext()
        {
            GameState = new GameStateManager();
            Pickups = new Items.PickupSpawnManager();
            SpawnSync = new SpawnSyncManager();
            SpawnedObjects = new World.SpawnedObjectManager();
            EnemySpawn = new Enemies.EnemySpawnManager();
            HostEnemies = new Enemies.HostEnemyManager();
            RemoteEnemies = new Enemies.RemoteEnemyManager();
            SmartSpatial = new Enemies.SmartSpatialTargeting();
            FinalBossOrbs = new Enemies.FinalBossOrbManager();
            FinalBossSync = new Enemies.FinalBossSyncManager();
            ReviveShrines = new Revive.ReviveShrineManager();
            LocalPlayer = new Player.LocalPlayerManager();
            RemotePlayers = new Player.RemotePlayerManager();
            EnemyRetarget = new Enemies.EnemyRetargetManager();
            TimeSync = new Server.NetworkTimeSync();

            SubscribeToLobbyEvents();
        }

        private void SubscribeToLobbyEvents()
        {
            UnsubscribeFromLobbyEvents();
            _subscribedLobby = SteamNetworkLobby.Instance;
            if (_subscribedLobby != null)
                _subscribedLobby.OnMemberRemoved += OnLobbyMemberRemoved;
        }

        private void UnsubscribeFromLobbyEvents()
        {
            if (_subscribedLobby == null)
                return;
            _subscribedLobby.OnMemberRemoved -= OnLobbyMemberRemoved;
            _subscribedLobby = null;
        }

        private void OnLobbyMemberRemoved(SteamNetworkLobby lobby, SteamNetworkLobbyMember member)
        {
            if (member == null || member.UserId == CSteamID.Nil)
                return;

            var departedUserId = member.UserId;
            if (departedUserId == LocalSteamIdentity.UserId)
                return;

            Pickups?.ReleasePickupsFollowing(departedUserId.m_SteamID);

            bool removedRemoteAvatar = false;
            if (RemotePlayers?.GetPlayer(departedUserId) != null)
            {
                RemotePlayers.OnPlayerLeft(departedUserId);
                removedRemoteAvatar = true;
            }

            Combat.WeaponOwnerRegistry.RemoveOwner(departedUserId.m_SteamID);
            HarmonyPatches.Combat.AuraSyncPatches.RemoveRemoteAurasFor(departedUserId.m_SteamID);
            ReviveShrines?.RemoveForPlayer(departedUserId.m_SteamID);
            Voice.VoiceChatManager.Instance?.RemoveSpeaker(departedUserId.m_SteamID);
            Party.PartyStatus.RemovePlayer(departedUserId.m_SteamID);
            Networking.Handlers.PauseSyncSystem.OnPlayerDisconnected(departedUserId.m_SteamID);

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                Networking.Handlers.ChargeShrineSystem.OnPlayerDisconnected(departedUserId.m_SteamID);
                SteamNetworkServer.Instance?.DisconnectClient(departedUserId, "Left lobby");
            }

            ModLogger.Msg(
                $"[MatchContext] Cleaned up departed player {departedUserId}; " +
                $"RemoteAvatarRemoved: {removedRemoteAvatar}");
        }

        public void ClearFloorState()
        {
            ModLogger.Msg("[MatchContext] ClearFloorState (floor transition — match context preserved)");
            HarmonyPatches.Combat.KillAttributionPatches.ClearState();
            HarmonyPatches.Player.SharedGoldPatches.ClearState();
            HarmonyPatches.Game.SharedMapExplorationPatches.ClearState();
            HarmonyPatches.Enemies.EnemyVisualThrottlingPatches.ClearState();
            HarmonyPatches.Items.ExploderSyncPatches.ClearState();
            HarmonyPatches.Items.TornadoSyncPatches.ClearState();
            HarmonyPatches.UI.BossObjectiveSyncPatches.ClearState();
            HarmonyPatches.FinalBoss.BossWeaponVisualPatches.ClearState();

            HarmonyPatches.Items.ChargeShrineRewardPatches.ClearState();
            HarmonyPatches.Items.ShrineChallengePatches.ClearState();
            HarmonyPatches.Items.GraveyardCryptPatches.ClearState();
            HarmonyPatches.Items.EggRewardPatches.ClearState();

            // Pauses belong to a floor, don't carry them over.
            Networking.Handlers.PauseSyncSystem.Reset(restoreTime: true);

            Diagnostics.PerformanceDiagnostics.Reset();

            // These are static, so drop their coroutines and references.
            HarmonyPatches.UI.LevelUpScreenPatches.ClearState();
            HarmonyPatches.UI.EncounterUiPatches.ClearState();
            HarmonyPatches.UI.ChestWindowUiPatches.ClearState();
            HarmonyPatches.UI.RewardInputGracePatches.ClearState();
            HarmonyPatches.UI.RewardGrace.ClearState();
            HarmonyPatches.UI.PickTimer.ClearState();
            BossRally.BossRallyManager.ClearState();
            Player.PlayerInvulnerability.Clear();
            Ping.TeamPingManager.ClearState();
            HarmonyPatches.Player.PlayerHealthPatches.ClearDeathSnapshot();

            // LocalPlayer.Clear below resets the death state. The spectator survives scene loads,
            // so if we leave it on it blocks the camera on the next floor.
            HarmonyPatches.Player.PlayerCameraPatches.DeactivateSpectatorMode();

            Pickups?.Dispose();
            Networking.Handlers.EnemyDamageReplication.Clear();
            Systems.EnemySystem.ClearReplayContainer();
            Networking.Handlers.EnemyLifecycleReplication.Clear();
            Networking.Handlers.PickupReplication.Clear();
            Enemies.EnemyReplayAuthority.Reset();
            SpawnSync?.Dispose();
            SpawnedObjects?.Dispose();
            EnemySpawn?.Dispose();
            HostEnemies?.Dispose();
            RemoteEnemies?.Dispose();
            SmartSpatial?.Dispose();
            FinalBossOrbs?.Dispose();
            FinalBossSync?.Dispose();
            ReviveShrines?.Dispose();
            LocalPlayer?.Clear();

            EnemyRetarget?.Reset();

            // Enemy ids restart each floor.
            Enemies.EnemyTargetTracker.Reset();

            Player.RemotePlayerContext.Clear();
            Managers.Combat.WeaponOwnerRegistry.Clear();
            Managers.Combat.RemoteAttackQuantities.Clear();

            HarmonyPatches.Items.NetworkRarityState.Clear();
            HarmonyPatches.Items.TumbleWeedSyncPatches.ClearState();
            HarmonyPatches.MapGeneration.RsgControllerPatches.Reset();
            HarmonyPatches.Game.DungeonSyncPatches.SetDungeonTimerSynced(false);
            HarmonyPatches.Game.DesertStormPatches.SetApplyingNetworkStorm(false);
            HarmonyPatches.Spawning.HostSpawnBudgetPatches.ClearState();
            HarmonyPatches.Spawning.SummonerPatches.ResetTimelineBroadcastState();

            // Only safe on scene unload, when the old portal and its coroutine are gone.
            HarmonyPatches.Game.MapControllerPatches.ResetFinalStageLatch();

            Pickups = new Items.PickupSpawnManager();
            SpawnSync = new SpawnSyncManager();
            SpawnedObjects = new World.SpawnedObjectManager();
            EnemySpawn = new Enemies.EnemySpawnManager();
            HostEnemies = new Enemies.HostEnemyManager();
            RemoteEnemies = new Enemies.RemoteEnemyManager();
            SmartSpatial = new Enemies.SmartSpatialTargeting();
            FinalBossOrbs = new Enemies.FinalBossOrbManager();
            FinalBossSync = new Enemies.FinalBossSyncManager();
            ReviveShrines = new Revive.ReviveShrineManager();
        }

        public void Dispose()
        {
            HarmonyPatches.Combat.KillAttributionPatches.ClearState();
            HarmonyPatches.Player.SharedGoldPatches.ClearState();
            HarmonyPatches.Game.SharedMapExplorationPatches.ClearState();
            HarmonyPatches.Enemies.EnemyVisualThrottlingPatches.ClearState();
            HarmonyPatches.Items.ExploderSyncPatches.ClearState();
            HarmonyPatches.Items.TornadoSyncPatches.ClearState();
            HarmonyPatches.UI.BossObjectiveSyncPatches.ClearState();
            HarmonyPatches.FinalBoss.BossWeaponVisualPatches.ClearState();
            HarmonyPatches.Items.ChargeShrineRewardPatches.ClearState();
            HarmonyPatches.Items.ShrineChallengePatches.ClearState();
            HarmonyPatches.Items.GraveyardCryptPatches.ClearState();
            HarmonyPatches.Items.EggRewardPatches.ClearState();
            Diagnostics.PerformanceDiagnostics.Reset();
            UnsubscribeFromLobbyEvents();

            Pickups?.Dispose();
            SpawnSync?.Dispose();
            SpawnedObjects?.Dispose();
            EnemySpawn?.Dispose();
            HostEnemies?.Dispose();
            RemoteEnemies?.Dispose();
            SmartSpatial?.Dispose();
            FinalBossOrbs?.Dispose();
            FinalBossSync?.Dispose();
            ReviveShrines?.Dispose();
            LocalPlayer?.Dispose();
            RemotePlayers?.Dispose();
            EnemyRetarget?.Dispose();
            TimeSync?.Dispose();
        }

        public static void StartNewMatch()
        {
            if (Current != null)
            {
                ModLogger.Warning("[MatchContext] Starting a new match but an old context existed. Disposing it.");

                SteamNetworkLobbyManager.OnLobbyEntered -= Current.LocalPlayer.OnLobbyEntered;
                SteamNetworkLobbyManager.OnLobbyLeft -= Current.LocalPlayer.OnLobbyLeft;

                Current.Dispose();
            }

            SpawnSyncManager.ResetProtocolSession();
            Networking.Handlers.PauseSyncSystem.Reset(restoreTime: true);
            HarmonyPatches.Player.PlayerPatches.ResetXpSyncBatch();
            HarmonyPatches.Game.MapControllerPatches.ResetFinalStageLatch();
            Party.TeamStats.ClearState();
            Party.TeamQuests.OnRunStarted();
            Current = new MatchContext();

            // EndMatch removes this again. Otherwise it fires twice after hosting a second time.
            SteamNetworkLobbyManager.OnLobbyEntered += Current.LocalPlayer.OnLobbyEntered;
            SteamNetworkLobbyManager.OnLobbyLeft += Current.LocalPlayer.OnLobbyLeft;

            // No vanilla death visuals while a teammate can still revive.
            HarmonyPatches.Player.DeathSequenceOverride.PreventDeath();

            ModLogger.Msg("[MatchContext] New match context created.");
        }

        public static void EndMatch()
        {
            // Do this first so no waiting screen or old scene load is left.
            PlayerSceneManager.Reset();

            if (Current != null)
            {
                SteamNetworkLobbyManager.OnLobbyEntered -= Current.LocalPlayer.OnLobbyEntered;
                SteamNetworkLobbyManager.OnLobbyLeft -= Current.LocalPlayer.OnLobbyLeft;

                Current.GameState?.TransitionTo(GameLifecycleState.None);
                Current.Dispose();
                Current = null;
                ModLogger.Msg("[MatchContext] Match context destroyed.");
            }

            // Never touch the game's singletons or destroy the player here. The scene is still
            // running, and doing that broke the second run.
            ModLogger.Msg("[EndMatch] Leaving game singletons untouched (game owns their lifecycle)");

            SpawnSyncManager.ResetProtocolSession();
            Networking.Handlers.PauseSyncSystem.Reset(restoreTime: true);
            HarmonyPatches.Player.PlayerPatches.ResetXpSyncBatch();

            HarmonyPatches.Combat.WeaponSyncPatches.OnLeaveLobby();
            Player.RemotePlayerContext.Clear();
            Managers.Combat.WeaponOwnerRegistry.Clear();
            Managers.Combat.RemoteAttackQuantities.Clear();
            HarmonyPatches.Enemies.EnemyPatches.SpawnPositions_Patch.ClearCache();

            HarmonyPatches.Enemies.EnemyPatches.SetSpawningFromNetwork(false);
            Networking.Handlers.EnemyDamageReplication.Clear();
            Systems.EnemySystem.ClearReplayContainer();
            Networking.Handlers.EnemyLifecycleReplication.Clear();
            Networking.Handlers.PickupReplication.Clear();
            Enemies.EnemyReplayAuthority.Reset();
            HarmonyPatches.Combat.KillAttributionPatches.ClearState();
            HarmonyPatches.Enemies.SpecialAttacks.EnemySpecialAttackPatches.SetAllowFromNetwork(false);
            HarmonyPatches.Player.SharedGoldPatches.ClearState();
            HarmonyPatches.Game.SharedMapExplorationPatches.ClearState();
            HarmonyPatches.Enemies.EnemyVisualThrottlingPatches.ClearState();
            HarmonyPatches.Items.ExploderSyncPatches.ClearState();
            HarmonyPatches.Items.TornadoSyncPatches.ClearState();
            HarmonyPatches.UI.BossObjectiveSyncPatches.ClearState();
            HarmonyPatches.FinalBoss.BossWeaponVisualPatches.ClearState();
            HarmonyPatches.Items.ChargeShrineRewardPatches.ClearState();
            HarmonyPatches.Items.ShrineChallengePatches.ClearState();
            HarmonyPatches.Items.GraveyardCryptPatches.ClearState();
            HarmonyPatches.Items.EggRewardPatches.ClearState();
            Enemies.EnemyTargetTracker.Reset();
            HarmonyPatches.Player.PlayerPatches.SetAddingXpFromNetwork(false);
            HarmonyPatches.Game.MapControllerPatches.SetNetworkLoading(false);
            Diagnostics.PerformanceDiagnostics.Reset();

            World.ChargeShrineState.ClearState();

            HarmonyPatches.Player.PlayerCameraPatches.DeactivateSpectatorMode();

            // So the next solo run gets its death screen.
            HarmonyPatches.Player.DeathSequenceOverride.RestoreDeath(invokeVanilla: false);

            // End reward pauses and all invulnerability.
            HarmonyPatches.UI.LevelUpScreenPatches.ClearState();
            HarmonyPatches.UI.EncounterUiPatches.ClearState();
            HarmonyPatches.UI.ChestWindowUiPatches.ClearState();
            HarmonyPatches.UI.RewardGrace.ClearState();
            HarmonyPatches.UI.PickTimer.ClearState();
            BossRally.BossRallyManager.ClearState();
            Player.PlayerInvulnerability.Clear();
            Ping.TeamPingManager.ClearState();

            HarmonyPatches.Player.PlayerHealthPatches.ClearDeathSnapshot();

            HarmonyPatches.Combat.AuraSyncPatches.ClearState();

            Party.PartyStatus.ClearState();
            Party.TeamQuests.OnRunEnded();
            Party.TeamStats.ClearState();
            EndlessRun.ClearState();
            CoopChallenges.ClearState();
            SharedUnlocks.ClearMatch();
            UI.Party.PartyHud.ClearState();

            HarmonyPatches.Items.NetworkRarityState.Clear();
            HarmonyPatches.Items.TumbleWeedSyncPatches.ClearState();
            HarmonyPatches.MapGeneration.RsgControllerPatches.Reset();
            HarmonyPatches.Game.DungeonSyncPatches.SetDungeonTimerSynced(false);
            HarmonyPatches.Game.DesertStormPatches.SetApplyingNetworkStorm(false);
            HarmonyPatches.Spawning.HostSpawnBudgetPatches.ClearState();
            HarmonyPatches.Spawning.SummonerPatches.ResetTimelineBroadcastState();

            // GameStartedMessage brings a new seed for the next match.
            HarmonyPatches.Game.GameStatePatches.ClearAuthoritativeSeed();
            HarmonyPatches.Game.GameStatePatches.ResetNetworkGameOverState();

            // Belongs to the scene. The next MinimapCamera.Start saves a new one.
            HarmonyPatches.Game.GameStatePatches.ClearMinimapFollowState();

            Debug.UI.NetProfiler.ResetStats();

            UI.Chat.ChatWindowUi.Instance?.ClearMessages();

            // These sit on avatars that are about to go. They come back with the next packet.
            Voice.VoiceChatManager.Instance?.OnMatchEnd();

            ModLogger.Diag("[MatchContext] Match cleanup completed; multiplayer state and pause ownership were cleared.");
            ModLogger.FlushSuppressed();
        }

    }
}

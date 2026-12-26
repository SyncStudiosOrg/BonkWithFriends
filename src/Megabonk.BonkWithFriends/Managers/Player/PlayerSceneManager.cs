
using Assets.Scripts.Managers;
using Assets.Scripts.Actors.Player;
using Megabonk.BonkWithFriends.HarmonyPatches.Combat;
using Megabonk.BonkWithFriends.HarmonyPatches.Enemies;
using Megabonk.BonkWithFriends.Managers.Enemies;
using Megabonk.BonkWithFriends.Managers.Items;
using Megabonk.BonkWithFriends.Net;
using Megabonk.BonkWithFriends.Managers.Player;
using Megabonk.BonkWithFriends.Managers.Server;
using Megabonk.BonkWithFriends.Managers.World;
using Megabonk.BonkWithFriends.Networking.Steam;
using Megabonk.BonkWithFriends.Steam;
using Steamworks;
using UnityEngine.SceneManagement;
using System.Collections;
using Assets.Scripts.Utility;
using Megabonk.BonkWithFriends.UI.SpawnSync;
using Megabonk.BonkWithFriends.Networking.Messages.Client;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Managers
{
    public static class PlayerSceneManager
    {
        public static string _pendingSceneToLoad = null;
        private static object _spawnWaitCoroutine = null;
        private static object _localPlayerInitCoroutine = null;
        private static int _spawnWaitGeneration = 0;
        private static bool _localPlayerInitialized = false;
        private static bool _localPlayerInventoryInitialized = false;
        private static bool _spawnWaitOwnsPause = false;

        static PlayerSceneManager()
        {
        }

        public static bool HasPendingSceneLoad(out string sceneName)
        {
            sceneName = _pendingSceneToLoad;
            return !string.IsNullOrEmpty(sceneName);
        }

        public static void ClearPendingSceneLoad()
        {
            _pendingSceneToLoad = null;
        }

        public static void OnSceneLoaded(string scene)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return;

            ModLogger.Msg($"[MP] OnSceneLoaded: '{scene}'");

            ModLogger.Msg($"[MP] OnSceneLoaded: SteamNetworkLobby Seed = {SteamNetworkLobby.Instance.Seed}");

            ModLogger.Msg($"[MP] OnSceneLoaded: SteamNetworkManager.Mode = {SteamNetworkManager.Mode}");

            // Normally the lobby callback creates this and it lives through all floors. Create one
            // if a scene loads without a lobby.
            if (MatchContext.Current == null)
                MatchContext.StartNewMatch();

            MatchContext.Current?.GameState.TransitionTo(GameLifecycleState.LoadingMap);

            if (SteamNetworkManager.Mode != SteamNetworkMode.None)
            {
                CancelSpawnWait();
                _spawnWaitGeneration++;
                int generation = _spawnWaitGeneration;

                // Start waiting before any player setup.
                bool isFinalArena = scene == "FinalBossMap";
                if (isFinalArena)
                    MatchContext.Current.FinalBossSync.BeginScene();
                _spawnWaitCoroutine = CoroutineRunner.Start(WaitForAllPlayersReady(generation, isFinalArena));
            }
        }

        private static IEnumerator WaitForAllPlayersReady(int generation, bool isFinalArena)
        {
            if (!IsSpawnWaitCurrent(generation))
                yield break;

            ModLogger.Msg($"[SpawnSync] Starting portal wait (gen {generation})...");

            _localPlayerInitialized = false;
            _localPlayerInventoryInitialized = false;
            BeginWaitingForLocalPlayerInventory();

            MatchContext.Current?.GameState.TransitionTo(GameLifecycleState.WaitingAtPortal);

            // Pause while waiting. The finally makes sure we always unpause, or the game would stay
            // frozen at the portal after an error or an early exit.
            ModLogger.Msg($"[SpawnSync] Starting {(isFinalArena ? "unpaused arena" : "paused portal")} wait (gen {generation}, MyTime.paused was {MyTime.paused})");
            // The final intro waits in scaled time before creating the player, so pausing would
            // block it. FinalBossSync holds the fight back instead.
            _spawnWaitOwnsPause = !isFinalArena && !MyTime.paused;
            if (_spawnWaitOwnsPause)
                MyTime.Pause();
            else if (isFinalArena && MyTime.paused)
            {
                ModLogger.Warning("[FinalBossSync] Clearing inherited pause so the final intro can finish.");
                MyTime.Unpause();
            }

            try
            {
                SpawnSyncUI.Show();

                var spawnSync = Managers.MatchContext.Current?.SpawnSync;
                if (spawnSync == null)
                {
                    ModLogger.Warning("[SpawnSync] No spawn sync manager available; aborting portal wait.");
                    ClearSpawnWaitCoroutineIfCurrent(generation);
                    yield break;
                }

                spawnSync.StartWaiting();

                if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
                {
                    spawnSync.BroadcastSyncStart();
                }

                _localPlayerInitCoroutine = CoroutineRunner.Start(InitializeLocalPlayerAndSendReady(generation, isFinalArena));

                // Normal floors have a timeout. The final fight waits for everyone.
                float startTime = UnityEngine.Time.realtimeSinceStartup;
                float nextHandshakeRetryTime = startTime + 1f;
                float nextArenaWaitDiagnostic = startTime + 15f;
                bool portalWaitTimedOut = false;
                const float MAX_WAIT_TIME = 60f;

                while (IsSpawnWaitCurrent(generation)
                       && (Managers.MatchContext.Current?.SpawnSync?.AreAllPlayersReady() != true
                       || !_localPlayerInitialized))
                {
                    float now = UnityEngine.Time.realtimeSinceStartup;

                    SpawnSyncUI.UpdateAnimation(UnityEngine.Time.unscaledDeltaTime);

                    var localPlayer = GameManager.Instance?.player;
                    if (localPlayer != null && localPlayer.playerInput != null && localPlayer.playerInput.enabled)
                    {
                        localPlayer.playerInput.enabled = false;
                    }

                    // A message can arrive before the other side has started waiting for this
                    // round, and then it's ignored. So both sides keep repeating it until they
                    // agree.
                    if (now >= nextHandshakeRetryTime)
                    {
                        nextHandshakeRetryTime = now + 1f;

                        if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
                        {
                            spawnSync.BroadcastSyncStart(isRetry: true);
                        }
                        else if (SteamNetworkManager.Mode == SteamNetworkMode.Client && _localPlayerInitialized)
                        {
                            TrySendClientReady(generation, isRetry: true);
                        }
                    }

                    if (isFinalArena && now >= nextArenaWaitDiagnostic)
                    {
                        nextArenaWaitDiagnostic = now + 10f;
                        ModLogger.Warning($"[FinalBossSync] Arena readiness stalled; LocalInit={_localPlayerInitialized}, IntroReady={MatchContext.Current.FinalBossSync.CinematicReady}, Inventory={HasLocalPlayerInventory()}, Paused={MyTime.paused}; {spawnSync.DescribeReadiness()}");
                    }
                    if (!isFinalArena && now - startTime >= MAX_WAIT_TIME)
                    {
                        portalWaitTimedOut = true;
                        ModLogger.Diag(
                            $"[SpawnSync] 60s portal-wait TIMEOUT (gen {generation}) — proceeding anyway. " +
                            $"AllReady={Managers.MatchContext.Current?.SpawnSync?.AreAllPlayersReady()}, " +
                            $"LocalInit={_localPlayerInitialized}, LocalInv={_localPlayerInventoryInitialized}");
                        break;
                    }

                    yield return new WaitForSecondsRealtime(0.17f);
                }

                if (portalWaitTimedOut && _localPlayerInitCoroutine != null)
                {
                    CoroutineRunner.Stop(_localPlayerInitCoroutine);
                    _localPlayerInitCoroutine = null;
                }

                if (!IsSpawnWaitCurrent(generation))
                    yield break;

                if (portalWaitTimedOut)
                    ModLogger.Warning($"[SpawnSync] Portal wait timed out (gen {generation}); continuing with degraded synchronization");
                else
                    ModLogger.Msg($"[SpawnSync] All players ready (gen {generation})! Continuing...");

                SpawnSyncUI.Hide();

                yield return WaitForLocalPlayerInventoryInitialized(generation);

                if (!IsSpawnWaitCurrent(generation))
                    yield break;

                if (!isFinalArena)
                    InitializeRemotePlayers();

                // Send our real HP now, so health bars above our avatar are right from the start
                // and not only after the first hit.
                Managers.MatchContext.Current?.LocalPlayer.BroadcastPlayerStateChange(forceImmediate: true);

                var finalPlayer = GameManager.Instance?.player;
                if (finalPlayer != null && finalPlayer.playerInput != null)
                {
                    finalPlayer.playerInput.enabled = true;
                }

                if (!isFinalArena && SteamNetworkManager.Mode == SteamNetworkMode.Client)
                {
                    Managers.MatchContext.Current?.TimeSync.Initialize();
                }

                ClearSpawnWaitCoroutineIfCurrent(generation);
            }
            finally
            {
                bool isCurrent = generation == _spawnWaitGeneration;
                ModLogger.Msg($"[SpawnSync] Portal wait finally (gen {generation}, current={isCurrent}) — MyTime.paused was {MyTime.paused}");

                // An old coroutine can finish after the next scene started waiting. It must not
                // touch that scene's UI, player or pause.
                if (isCurrent)
                {
                    SpawnSyncUI.Hide();

                    var localPlayer = GameManager.Instance?.player;
                    if (localPlayer != null && localPlayer.playerInput != null)
                        localPlayer.playerInput.enabled = true;

                    if (_spawnWaitOwnsPause)
                    {
                        MyTime.Unpause();
                        _spawnWaitOwnsPause = false;
                    }

                    ClearSpawnWaitCoroutineIfCurrent(generation);
                }
            }
        }

        private static IEnumerator InitializeLocalPlayerAndSendReady(int generation, bool isFinalArena)
        {
            if (!IsSpawnWaitCurrent(generation))
            {
                ClearLocalPlayerInitCoroutineIfCurrent(generation);
                yield break;
            }

            if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
            {
                ModLogger.Msg($"[SpawnSync] Client waiting for server sync start (gen {generation})...");

                float nextSyncStartDiagnosticTime = UnityEngine.Time.realtimeSinceStartup + 10f;

                while (IsSpawnWaitCurrent(generation)
                       && Managers.MatchContext.Current?.SpawnSync?.HasServerStartedSync() != true)
                {
                    float now = UnityEngine.Time.realtimeSinceStartup;
                    if (now >= nextSyncStartDiagnosticTime)
                    {
                        nextSyncStartDiagnosticTime = now + 10f;
                        ModLogger.Diag("[SpawnSync] Still waiting for server sync start (broadcast not received or client disconnected)");
                    }
                    yield return new WaitForSecondsRealtime(0.1f);
                }

                if (!IsSpawnWaitCurrent(generation))
                {
                    ClearLocalPlayerInitCoroutineIfCurrent(generation);
                    yield break;
                }

                ModLogger.Msg("[SpawnSync] Client received sync start from server");

                if (!isFinalArena)
                {
                    ModLogger.Msg("[SpawnSync] Client waiting for prefab registration...");

                    float prefabStartTime = UnityEngine.Time.realtimeSinceStartup;
                    const float MAX_PREFAB_WAIT = 10f;

                    while (IsSpawnWaitCurrent(generation)
                           && Managers.MatchContext.Current?.SpawnedObjects.ArePrefabsRegistered() != true)
                    {
                        if (UnityEngine.Time.realtimeSinceStartup - prefabStartTime >= MAX_PREFAB_WAIT)
                        {
                            ModLogger.Warning("[SpawnSync] Timeout waiting for prefab registration!");
                            break;
                        }
                        yield return new WaitForSecondsRealtime(0.1f);
                    }

                    if (!IsSpawnWaitCurrent(generation))
                    {
                        ClearLocalPlayerInitCoroutineIfCurrent(generation);
                        yield break;
                    }

                    ModLogger.Msg("[SpawnSync] Client prefab registration complete");

                    // Ask the host for the full world and wait until it's applied, so we don't
                    // start in a half-empty map. The answer is a SpawnedObjectBatch with this
                    // round's id.
                    int round = Managers.MatchContext.Current?.SpawnSync.ServerRoundId ?? 0;
                    SteamNetworkClient.Instance?.SendMessage(new ClientPrefabsReadyMessage());
                    ModLogger.Msg($"[SpawnSync] Client requested world snapshot (round {round})...");

                    float snapshotStartTime = UnityEngine.Time.realtimeSinceStartup;
                    const float MAX_SNAPSHOT_WAIT = 15f;

                    while (IsSpawnWaitCurrent(generation)
                           && Managers.MatchContext.Current?.SpawnedObjects.HasAppliedSnapshot(round) != true)
                    {
                        if (UnityEngine.Time.realtimeSinceStartup - snapshotStartTime >= MAX_SNAPSHOT_WAIT)
                        {
                            ModLogger.Warning("[SpawnSync] Timeout waiting for world snapshot!");
                            break;
                        }
                        yield return new WaitForSecondsRealtime(0.1f);
                    }

                    if (!IsSpawnWaitCurrent(generation))
                    {
                        ClearLocalPlayerInitCoroutineIfCurrent(generation);
                        yield break;
                    }

                    ModLogger.Msg("[SpawnSync] Client world snapshot applied");
                }
            }

            if (isFinalArena)
            {
                // The intro creates the player before it calls SpawnBoss, so clients can report
                // ready without the boss.
                float nextDiagnostic = Time.realtimeSinceStartup + 10f;
                while (IsSpawnWaitCurrent(generation)
                       && !HasLocalPlayerInventory())
                {
                    // Scene setup can pause again after OnSceneLoaded. The intro has to keep
                    // running, and combat is still blocked.
                    if (MyTime.paused)
                    {
                        ModLogger.Warning("[FinalBossSync] Clearing pause while waiting for the final intro.");
                        MyTime.Unpause();
                    }
                    if (Time.realtimeSinceStartup >= nextDiagnostic)
                    {
                        nextDiagnostic = Time.realtimeSinceStartup + 10f;
                        ModLogger.Warning($"[FinalBossSync] Waiting for final intro inventory; IntroReady={MatchContext.Current.FinalBossSync.CinematicReady}, Paused={MyTime.paused}.");
                    }
                    yield return new WaitForSecondsRealtime(0.1f);
                }
                if (!IsSpawnWaitCurrent(generation))
                {
                    ClearLocalPlayerInitCoroutineIfCurrent(generation);
                    yield break;
                }
            }

            yield return Managers.MatchContext.Current?.LocalPlayer.AddNetworkedPlayerComponent();

            if (!IsSpawnWaitCurrent(generation))
            {
                ClearLocalPlayerInitCoroutineIfCurrent(generation);
                yield break;
            }

            yield return WaitForLocalPlayerInventoryInitialized(generation);

            if (!IsSpawnWaitCurrent(generation))
            {
                ClearLocalPlayerInitCoroutineIfCurrent(generation);
                yield break;
            }

            if (isFinalArena)
            {
                InitializeRemotePlayers();
                if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
                    MatchContext.Current.TimeSync.Initialize();
                MatchContext.Current.FinalBossSync.MarkLocalReady();
            }

            if (Managers.MatchContext.Current?.LocalPlayer.IsInitialized == true)
            {
                _localPlayerInitialized = true;
                // HealthUI.Start can run before the inventory exists, and its event isn't reliable.
                // Show the real values now.
                Managers.MatchContext.Current.LocalPlayer.RefreshLocalHealthUi();
                HarmonyPatches.Combat.AuraSyncPatches.BroadcastLocalAuraScales();

                if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
                {
                    var clientSpawnSync = Managers.MatchContext.Current?.SpawnSync;
                    if (clientSpawnSync == null || clientSpawnSync.ServerSessionId == 0 || clientSpawnSync.ServerRoundId <= 0)
                    {
                        ModLogger.Warning("[SpawnSync] Client local player initialized, but no valid server spawn stamp is available.");
                        ClearLocalPlayerInitCoroutineIfCurrent(generation);
                        yield break;
                    }

                    TrySendClientReady(generation);
                }
                else if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
                {
                    // Also checks whether everyone is ready.
                    Managers.MatchContext.Current?.SpawnSync.MarkServerReady(LocalSteamIdentity.UserId.m_SteamID);
                    ModLogger.Msg("[SpawnSync] Server marked itself ready");
                }
            }
            else
            {
                ModLogger.Error("[SpawnSync] Failed to initialize local player!");
            }

            ClearLocalPlayerInitCoroutineIfCurrent(generation);
        }

        private static bool TrySendClientReady(int generation, bool isRetry = false)
        {
            if (!IsSpawnWaitCurrent(generation) || SteamNetworkManager.Mode != SteamNetworkMode.Client)
                return false;

            var spawnSync = Managers.MatchContext.Current?.SpawnSync;
            var client = SteamNetworkClient.Instance;
            if (spawnSync == null || client == null || !client.IsConnected
                || spawnSync.ServerSessionId == 0 || spawnSync.ServerRoundId <= 0)
            {
                if (!isRetry)
                    ModLogger.Warning("[SpawnSync] Cannot send client ready without an active client, session, and round");
                return false;
            }

            client.SendMessage(new PlayerReadyForSpawnMessage
            {
                SessionId = spawnSync.ServerSessionId,
                RoundId = spawnSync.ServerRoundId
            });

            if (!isRetry)
                ModLogger.Msg($"[SpawnSync] Client sent ready message (session {spawnSync.ServerSessionId}, round {spawnSync.ServerRoundId})");

            return true;
        }

        private static bool HasLocalPlayerInventory()
        {
            return GameManager.Instance?.GetPlayerInventory() != null;
        }

        private static bool IsSpawnWaitCurrent(int generation)
        {
            return generation == _spawnWaitGeneration
                   && SteamNetworkManager.Mode != SteamNetworkMode.None
                   && MatchContext.Current != null;
        }

        private static void ClearSpawnWaitCoroutineIfCurrent(int generation)
        {
            if (generation == _spawnWaitGeneration)
                _spawnWaitCoroutine = null;
        }

        private static void ClearLocalPlayerInitCoroutineIfCurrent(int generation)
        {
            if (generation == _spawnWaitGeneration)
                _localPlayerInitCoroutine = null;
        }

        // The game never fires MyPlayer.A_PlayerInventoryInitialized (seen in host and client
        // logs), so we have to poll.
        private static void BeginWaitingForLocalPlayerInventory()
        {
            if (HasLocalPlayerInventory())
                _localPlayerInventoryInitialized = true;
        }

        private static IEnumerator WaitForLocalPlayerInventoryInitialized(int generation)
        {
            BeginWaitingForLocalPlayerInventory();

            float inventoryWaitStart = UnityEngine.Time.realtimeSinceStartup;
            float nextDiagnosticTime = inventoryWaitStart + 5f;
            const float MAX_INVENTORY_WAIT = 30f;
            while (IsSpawnWaitCurrent(generation)
                   && !_localPlayerInventoryInitialized
                   && !HasLocalPlayerInventory())
            {
                float now = UnityEngine.Time.realtimeSinceStartup;

                if (now >= nextDiagnosticTime)
                {
                    nextDiagnosticTime = now + 5f;
                    LogInventoryWaitDiagnostics(now - inventoryWaitStart);
                }

                if (now - inventoryWaitStart >= MAX_INVENTORY_WAIT)
                {
                    ModLogger.Diag("[SpawnSync] Local player inventory not ready after 30s wait — the game-side spawn chain broke.");
                    LogInventoryWaitDiagnostics(now - inventoryWaitStart);
                    yield break;
                }

                yield return new WaitForSecondsRealtime(0.05f);
            }

            if (!IsSpawnWaitCurrent(generation))
                yield break;

            _localPlayerInventoryInitialized = true;
        }

        // Logs everything the inventory wait depends on. The game creates the inventory in
        // MyPlayer.Start, so if that hangs this shows what's missing.
        private static void LogInventoryWaitDiagnostics(float waitedSeconds)
        {
            var gameManager = GameManager.Instance;
            var player = gameManager?.GetPlayer();
            var inventory = gameManager?.GetPlayerInventory();

            ModLogger.Msg(
                $"[SpawnSync] Still waiting for local player inventory ({waitedSeconds:F0}s) — " +
                $"GameManager: {(gameManager != null ? "alive" : "null")}, " +
                $"GM.player: {(player != null ? "alive" : "null")}, " +
                $"MyPlayer.Instance: {(MyPlayer.Instance != null ? "alive" : "null")}, " +
                $"PlayerActive: {(player != null ? player.gameObject.activeInHierarchy.ToString() : "n/a")}, " +
                $"PlayerEnabled: {(player != null ? player.enabled.ToString() : "n/a")}, " +
                $"Inventory: {(inventory != null ? "ok" : "NULL")}, " +
                $"MyTime.paused: {MyTime.paused}");
        }

        private static void InitializeRemotePlayers()
        {
            var lobby = SteamNetworkLobby.Instance;
            if (lobby == null)
            {
                ModLogger.Error("[InitializeRemotePlayers] SteamNetworkLobby.Instance is null — cannot initialize remote players.");
                return;
            }

            var lobbyMembers = lobby.Members;
            ModLogger.Msg($"[MP] [{SteamNetworkManager.Mode}] Lobby has {lobbyMembers.Count} members (expected {lobby.MemberCount}):");

            if (lobbyMembers.Count == 0)
            {
                ModLogger.Warning("[MP] No lobby members found — remote player creation skipped!");
                return;
            }

            Managers.MatchContext.Current?.RemotePlayers.Initialize();

            foreach (var member in lobbyMembers)
            {
                ModLogger.Msg($"[MP] Member - SteamID: {member.UserId.m_SteamID}, Character: {member.Character}, Skin: {member.SkinType}, Hat: {member.Hat}");

                if (member.UserId == LocalSteamIdentity.UserId)
                {
                    ModLogger.Msg($"[MP] Skipping self ({LocalSteamIdentity.UserId.m_SteamID})");
                    continue;
                }

                if (member.UserId.m_SteamID == 0)
                {
                    ModLogger.Error($"[MP] Invalid Steam ID (0) detected! Skipping.");
                    continue;
                }
                ModLogger.Msg($"[MP] Creating remote player for: {member.UserId.m_SteamID}");
                Managers.MatchContext.Current?.RemotePlayers.OnGameStarted(member.UserId, member.Character, member.SkinType, member.Hat);
            }

            int createdCount = Managers.MatchContext.Current?.RemotePlayers.PlayerCount ?? 0;
            ModLogger.Msg($"[MP] Remote player creation complete. Created: {createdCount} remote players.");

            Managers.MatchContext.Current?.RemotePlayers.AddMinimapIcons();
        }

        public static void OnSceneUnloaded(string scene)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None) return;

            CancelSpawnWait();

            // Floor change: only reset what belongs to the floor. Connections, players and game
            // state stay.
            Managers.MatchContext.Current?.ClearFloorState();

            HarmonyPatches.Enemies.EnemyPatches.SpawnPositions_Patch.ClearCache();
            World.ChargeShrineState.ClearState();
            HarmonyPatches.Player.DeathPPPatches.ClearState();
            HarmonyPatches.Game.GameStatePatches.ClearMinimapFollowState();
        }

        public static void CancelSpawnWait()
        {
            bool hadSpawnWait = _spawnWaitCoroutine != null;
            bool hadLocalInit = _localPlayerInitCoroutine != null;

            ModLogger.Msg(
                $"[SpawnSync] CancelSpawnWait (gen {_spawnWaitGeneration} -> {_spawnWaitGeneration + 1}) — " +
                $"spawnWaitActive={hadSpawnWait}, localInitActive={hadLocalInit}, MyTime.paused={MyTime.paused}");

            _spawnWaitGeneration++;

            if (_spawnWaitCoroutine != null)
            {
                CoroutineRunner.Stop(_spawnWaitCoroutine);
                _spawnWaitCoroutine = null;
            }

            if (_localPlayerInitCoroutine != null)
            {
                CoroutineRunner.Stop(_localPlayerInitCoroutine);
                _localPlayerInitCoroutine = null;
            }

            _localPlayerInitialized = false;
            _localPlayerInventoryInitialized = false;

            SpawnSyncUI.Destroy();

            // StopCoroutine doesn't always run finally blocks, so release our pause here. Old
            // coroutines check their round and can't unpause a newer scene.
            if (_spawnWaitOwnsPause)
            {
                MyTime.Unpause();
                _spawnWaitOwnsPause = false;
            }

            if (hadSpawnWait)
                ModLogger.Msg($"[SpawnSync] CancelSpawnWait done — MyTime.paused now {MyTime.paused}");
        }

        // Called by MatchContext.EndMatch, so an old scene name isn't loaded again when joining
        // another match.
        public static void Reset()
        {
            _pendingSceneToLoad = null;
            CancelSpawnWait();
        }
    }
}

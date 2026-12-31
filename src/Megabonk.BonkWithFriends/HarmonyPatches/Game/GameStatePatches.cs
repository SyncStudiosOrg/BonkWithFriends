using System;
using System.Linq;
using HarmonyLib;
using Assets.Scripts._Data;
using Assets.Scripts.Actors.Player;
using Assets.Scripts.Camera;
using Assets.Scripts.Game.Other;
using Assets.Scripts.Managers;
using Assets.Scripts.Utility;
using TMPro;
using Utility;
using Megabonk.BonkWithFriends.HarmonyPatches.Player;
using UnityEngine.UI;
using Megabonk.BonkWithFriends.Networking.Messages.Client;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Handlers;
using Megabonk.BonkWithFriends.Networking.Steam;
using Megabonk.BonkWithFriends.Managers;


namespace Megabonk.BonkWithFriends.HarmonyPatches.Game
{
    [HarmonyPatch]
    public static class GameStatePatches
    {
        [HarmonyPatch(typeof(SteamManager), nameof(SteamManager.Load), new Type[] { })]
        private static class SteamManagerLoadPatch {
            private static bool Prefix(SteamManager __instance) {
                return false;
            }
        }

        private static int? _authoritativeSeed;
        private static bool _networkGameOverTriggered;
        private static bool _forcingNetworkGameOver;

        internal static void SetAuthoritativeSeed(int seed) => _authoritativeSeed = seed;

        internal static void ClearAuthoritativeSeed() => _authoritativeSeed = null;

        internal static void ResetNetworkGameOverState()
        {
            _networkGameOverTriggered = false;
            _forcingNetworkGameOver = false;
            _lastTerminalBailReason = null;
            _nextTerminalBailLogTime = 0f;
        }

        #region Game State Synchronization

        [HarmonyPostfix]
        [HarmonyPatch(typeof(GameManager), nameof(GameManager.StartPlaying))]
        public static void OnGameStarted()
        {
            if (SteamNetworkLobbyManager.State == SteamNetworkLobbyState.None)
                return;

            ModLogger.Msg("[GameState] GameManager.StartPlaying — run is live");

            ResetNetworkGameOverState();

            Managers.MatchContext.Current?.GameState.TransitionTo(Managers.GameLifecycleState.GameStarted);
        }

        // The host decides when the run is over. Host and client deaths both end up here after
        // their dead state is updated.
        internal static bool TryEndGameIfAllPlayersDead()
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server || _networkGameOverTriggered)
                return false;

            var match = Managers.MatchContext.Current;
            if (match?.GameState?.State != Managers.GameLifecycleState.GameStarted)
            {
                return LogTerminalCheckBail(
                    $"match state is {match?.GameState?.State.ToString() ?? "<no match>"}, not GameStarted");
            }

            if (Managers.CoopChallenges.IsActive(Managers.CoopChallenge.OneFall) &&
                (IsLocalPlayerDead(match) || match.RemotePlayers?.IsAnyPlayerDead() == true))
            {
                TriggerNetworkGameOver(broadcastToClients: true, "a player died in the One Fall challenge");
                return true;
            }

            if (!IsLocalPlayerDead(match))
                return LogTerminalCheckBail("local player is alive");

            if (match.RemotePlayers?.AreAllRemotePlayersDead() != true)
                return LogTerminalCheckBail("at least one remote player is alive");

            TriggerNetworkGameOver(broadcastToClients: true, "all authoritative player states are dead");
            return true;
        }

        // LocalPlayerState.IsDead is only set by PlayerDied_Postfix and the OnDied prefix. A death
        // that skips both would leave the host counted as alive forever, so also check hp <= 0 like
        // PlayerHealth.CheckDead and MyPlayer.IsDead do (IDA).
        private static bool IsLocalPlayerDead(Managers.MatchContext match)
        {
            if (match.LocalPlayer?.LocalPlayerState.IsDead == true)
                return true;

            var health = GameManager.Instance?.player?.inventory?.playerHealth;
            if (health == null || health.hp > 0)
                return false;

            // Set the flag too. The revive shrine, enemy targeting and spectator camera use it, and
            // UpdatePlayerDeath sends it again.
            ModLogger.Warning(
                "[GameState] Local player hp <= 0 but was never marked dead — reconciling death state");
            match.LocalPlayer?.UpdatePlayerDeath(true);
            return true;
        }

        private static string _lastTerminalBailReason;
        private static float _nextTerminalBailLogTime;

        // Always returns false. Logs what kept the run going, so we can tell why a run hangs with
        // everyone dead. Limited per reason, since the 2s heartbeat calls this all the time.
        private static bool LogTerminalCheckBail(string reason)
        {
            if (!ModLogger.IsVerboseEnabled)
                return false;

            float now = UnityEngine.Time.unscaledTime;
            if (reason == _lastTerminalBailReason && now < _nextTerminalBailLogTime)
                return false;

            _lastTerminalBailReason = reason;
            _nextTerminalBailLogTime = now + 5f;
            ModLogger.Msg($"[GameState] All-dead check did not fire: {reason}");
            return false;
        }

        internal static void HandleAuthoritativeGameOver()
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
                return;

            TriggerNetworkGameOver(broadcastToClients: false, "host broadcast");
        }

        private static void TriggerNetworkGameOver(bool broadcastToClients, string reason)
        {
            if (_networkGameOverTriggered)
                return;

            _networkGameOverTriggered = true;
            ModLogger.Msg($"[GameState] Ending multiplayer run ({reason})");

            if (broadcastToClients)
                SteamNetworkServer.Instance?.BroadcastMessage(new GameOverMessage());

            var gameManager = GameManager.Instance;
            if (gameManager != null)
                gameManager._isGameOver_k__BackingField = true;

            Managers.MatchContext.Current?.GameState.TransitionTo(Managers.GameLifecycleState.GameOver);

            _forcingNetworkGameOver = true;
            try
            {
                // Stops suppressing and runs the game's death subscribers once. GameManager.OnDied
                // is one of them, so this is the real game over.
                HarmonyPatches.Player.DeathSequenceOverride.RestoreDeath(invokeVanilla: true);
            }
            finally
            {
                _forcingNetworkGameOver = false;
            }
        }

        #endregion

        #region Game Event Hooks

        // Disabled, no [HarmonyPatch] attribute.
        static bool ConfirmCharacterPatch_Prefix()
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None) return true;

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
                return true;

            var ui = UnityEngine.Object.FindObjectOfType<CharacterInfoUI>();

            if (ui)
            {
                var buttonConfirm = ui.GetComponentsInChildren<Button>(true).FirstOrDefault(b => b.name == "B_Confirm");

                if (buttonConfirm)
                {
                    buttonConfirm.GetComponentInChildren<TMP_Text>().text = "Waiting for host..";
                    buttonConfirm.GetComponent<ResizeOnLocalization>().DelayedRefresh();
                }
            }

            return true;
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(MyPlayer), "Start")]
        static void PlayerSpawned()
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None) return;

            // MyPlayer.Start creates the local inventory. If it never runs, the inventory wait in
            // PlayerSceneManager hangs.
            ModLogger.Msg(
                $"[GameState] MyPlayer.Start completed — " +
                $"inventory={(GameManager.Instance?.GetPlayerInventory() != null ? "ok" : "null")}");
        }


        [HarmonyPrefix]
        [HarmonyPatch(typeof(MyTime), nameof(MyTime.Pause))]
        static bool Pause_Prefix(out bool __state)
        {
            __state = false;

            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return true;

            // Loading and portal pauses stay local, and changes from the network must get through.
            if (!PauseSyncSystem.IsLiveGameplay || PauseSyncSystem.IsApplyingNetworkState)
                return true;

            if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
            {
                // The client doesn't know the host's pause setting. Ask the host and wait for its
                // answer before pausing.
                __state = true;
                return false;
            }

            __state = PauseSyncSystem.IsHostPauseSyncEnabled;
            return __state;
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(MyTime), nameof(MyTime.Unpause))]
        static bool UnpauseSync_Prefix(out bool __state)
        {
            __state = false;

            if (SteamNetworkManager.Mode == SteamNetworkMode.None ||
                PauseSyncSystem.IsApplyingNetworkState ||
                !PauseSyncSystem.IsLiveGameplay)
            {
                return true;
            }

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server &&
                !PauseSyncSystem.IsHostPauseSyncEnabled)
            {
                return true;
            }

            // The UI postfixes release their own pause. A plain Unpause must not resume while
            // anyone still holds one.
            __state = true;
            return PauseSyncSystem.CanLocalPlayerUnpause();
        }

        // Disabled, no [HarmonyPatch] attribute.
        static bool MyTime_Update_Prefix()
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None) return true;

            MyTime.paused = false;
            return true;
        }

        // Disabled, no [HarmonyPatch] attribute.
        static bool MyTime_FixedUpdate_Prefix()
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None) return true;

            MyTime.paused = false;
            return true;
        }

        // Disabled, no [HarmonyPatch] attribute.
        static bool Unpause_Prefix()
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return true;

            return false;
        }

        // Disabled, no [HarmonyPatch] attribute.
        static bool StartMap_Prefix()
        {
           if (SteamNetworkManager.Mode == SteamNetworkMode.None)
               return true;

           return true;
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(CharacterInfoUI), "OnCharacterSelected")]
        static void CharacterSelectionPatch_Postfix(MyButtonCharacter btn)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.None)
            {
                if (btn)
                {
                    SteamNetworkLobby.Instance.MemberSetCharacter(btn.characterData.eCharacter);
                    ModLogger.Msg($"Character Data: {btn.characterData?.ToString() ?? "null"}");
                }
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(MapStatsInfoUi), nameof(MapStatsInfoUi.SetConfig))]
        static void MapStatsInfoUISetConfig_Postfix(MapStatsInfoUi __instance, RunConfig runConfig)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None) return;

            if (runConfig != null && runConfig.mapData)
            {
                if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
                {
                    SteamNetworkLobby.Instance.SetMap(runConfig.mapData.eMap);
                    SteamNetworkLobby.Instance.SetTier(runConfig.mapTierIndex);
                    SteamNetworkLobby.Instance.SetChallenge(runConfig.challenge);

                    ModLogger.Msg($"Map Tier Index: {runConfig.mapTierIndex.ToString()}");
                    ModLogger.Msg($"Map Data: {runConfig.mapData.ToString()}");
                    if(runConfig.challenge) ModLogger.Msg($"challenge Data: {runConfig.challenge.ToString()}");
                }

            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(SkinSelection), nameof(SkinSelection.SetCurrentlySelected))]
        static void SkinSelectionCurrenlySelected_Postfix(SkinSelection __instance)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.None)
            {
                SteamNetworkLobby.Instance.MemberSetSkinType((ESkinType)__instance.currentlySelected);
            }
        }

        // Puts the picked hat in the lobby member data, like skins. SelectHat(null) means no hat.
        [HarmonyPostfix]
        [HarmonyPatch(typeof(HatSelection), nameof(HatSelection.SelectHat))]
        static void HatSelection_SelectHat_Postfix(HatData hatData)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return;

            var hat = hatData != null ? hatData.eHat : Assets.Scripts._Data.Hats.EHat.None;
            SteamNetworkLobby.Instance?.MemberSetHat(hat);
        }


        [HarmonyPrefix]
        [HarmonyPatch(typeof(MapController), nameof(MapController.StartNewMap))]
        static void MapControllerStartNewMap_Prefix(RunConfig newRunConfig)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None) return;

            int seed = _authoritativeSeed ?? SteamNetworkLobby.Instance.Seed;

            ModLogger.Msg($"[MapController] StartNewMap - Reinitializing RNGs with seed: {seed} ({(_authoritativeSeed.HasValue ? "authoritative" : "lobby mirror")})");

            UnityEngine.Random.InitState(seed);
            MapGenerator.seed = seed;
            MyRandom.random = new Il2CppSystem.Random(seed);

            ModLogger.Msg($"[MapController] Map: {newRunConfig?.mapData?.eMap}, Tier: {newRunConfig?.mapTierIndex}, Challenge: {newRunConfig?.challenge}, Music: {newRunConfig?.musicTrackIndex}");

            MatchContext.Current?.GameState.TransitionTo(GameLifecycleState.LoadingMap);
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(RunConfig), nameof(RunConfig.GetEnemyHp))]
        static void RunConfig_GetEnemyHp_Postfix(ref float __result)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None) return;

            __result *= Preferences.EnemyHpModifer.Value;
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(RunConfig), nameof(RunConfig.GetEnemyDamage))]
        static void RunConfig_GetEnemyDamage_Postfix(ref float __result)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None) return;

            __result *= Preferences.EnemyDmgModifer.Value;
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(RunConfig), nameof(RunConfig.GetEnemySpeed))]
        static void RunConfig_GetEnemySpeed_Postfix(ref float __result)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None) return;

            __result *= Preferences.EnemySpeedModifer.Value;
        }

        private static UnityEngine.Transform _minimapRigParent;
        private static UnityEngine.Vector3 _minimapRigLocalPosition;
        private static UnityEngine.Quaternion _minimapRigLocalRotation;
        private static bool _hasMinimapRigSnapshot;
        private static float _nextMinimapErrorLogTime;

        internal static void ClearMinimapFollowState()
        {
            _minimapRigParent = null;
            _hasMinimapRigSnapshot = false;
            _nextMinimapErrorLogTime = 0f;
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(MinimapCamera), nameof(MinimapCamera.Start))]
        static void MinimapCamera_Start_Postfix(MinimapCamera __instance)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None) return;

            // Still attached here, so this saves the prefab's parent and local pose.
            MaintainMinimapFollow(__instance);
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(MinimapCamera), "UpdateArrows")]
        private static bool MinimapCamera_UpdateArrows_Prefix(MinimapCamera __instance)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return true;

            if (!__instance || !MyPlayer.Instance || !__instance.minimapCamera || __instance.arrowDict == null)
                return false;

            RemoveStaleMinimapArrows(__instance);
            return true;
        }

        [HarmonyFinalizer]
        [HarmonyPatch(typeof(MinimapCamera), "Update")]
        private static Exception MinimapCamera_Update_Finalizer(MinimapCamera __instance, Exception __exception)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return __exception;

            try
            {
                if (__exception != null)
                {
                    int pruned = RemoveStaleMinimapArrows(__instance);
                    if (pruned > 0)
                    {
                        ModLogger.Error(
                            $"[GameStatePatches] MinimapCamera.Update threw ({__exception.GetType().Name}); " +
                            $"pruned {pruned} minimap arrow(s) with destroyed targets");
                    }
                    else if (UnityEngine.Time.unscaledTime >= _nextMinimapErrorLogTime)
                    {
                        _nextMinimapErrorLogTime = UnityEngine.Time.unscaledTime + 5f;
                        ModLogger.Error($"[GameStatePatches] MinimapCamera.Update threw: {__exception}");
                    }
                }

                MaintainMinimapFollow(__instance);
            }
            catch (Exception ex)
            {
                if (UnityEngine.Time.unscaledTime >= _nextMinimapErrorLogTime)
                {
                    _nextMinimapErrorLogTime = UnityEngine.Time.unscaledTime + 5f;
                    ModLogger.Error($"[GameStatePatches] Minimap maintenance failed: {ex}");
                }
            }

            return null;
        }

        private static int RemoveStaleMinimapArrows(MinimapCamera minimap)
        {
            var arrowDict = minimap != null ? minimap.arrowDict : null;
            if (arrowDict == null || arrowDict.Count == 0)
                return 0;

            System.Collections.Generic.List<UnityEngine.Transform> staleKeys = null;
            foreach (var entry in arrowDict)
            {
                var arrow = entry.Value;
                if (entry.Key == null || arrow == null || arrow.target == null)
                {
                    staleKeys ??= new System.Collections.Generic.List<UnityEngine.Transform>();
                    staleKeys.Add(entry.Key);
                }
            }

            if (staleKeys == null)
                return 0;

            foreach (var key in staleKeys)
            {
                if (arrowDict.TryGetValue(key, out var arrow) && arrow != null)
                    UnityEngine.Object.Destroy(arrow.gameObject);
                arrowDict.Remove(key);
            }

            return staleKeys.Count;
        }

        private static void MaintainMinimapFollow(MinimapCamera minimap, bool ignoreLocalDeadState = false)
        {
            if (minimap == null)
                return;

            var rig = minimap.transform;
            var parent = rig.parent;
            if (parent != null)
            {
                if (!_hasMinimapRigSnapshot)
                {
                    _minimapRigParent = parent;
                    _minimapRigLocalPosition = rig.localPosition;
                    _minimapRigLocalRotation = rig.localRotation;
                    _hasMinimapRigSnapshot = true;
                }
                return;
            }

            // Vanilla leaves the minimap camera at the corpse. Keep it there for the spectator.
            if (!ignoreLocalDeadState &&
                Managers.MatchContext.Current?.LocalPlayer.LocalPlayerState.IsDead == true)
            {
                return;
            }

            if (_hasMinimapRigSnapshot && _minimapRigParent != null)
            {
                rig.SetParent(_minimapRigParent, false);
                rig.localPosition = _minimapRigLocalPosition;
                rig.localRotation = _minimapRigLocalRotation;
                ModLogger.Msg("[GameStatePatches] Minimap rig re-attached to player");
            }
            else
            {
                SnapMinimapToLocalPlayer(minimap);
            }
        }

        internal static void ResetMinimapFollow()
        {
            var player = GameManager.Instance?.player;
            if (player == null)
                return;

            var minimap = player.minimapCameraScript;
            if (minimap == null && player.minimapCamera != null)
                minimap = player.minimapCamera.GetComponent<MinimapCamera>();
            if (minimap == null)
                return;

            minimap.gameObject.SetActive(true);
            minimap.enabled = true;
            if (minimap.minimapCamera != null)
                minimap.minimapCamera.enabled = true;

            // ReviveLocalPlayer hasn't cleared the death flag yet, so force the re-attach now.
            MaintainMinimapFollow(minimap, ignoreLocalDeadState: true);
            ModLogger.Msg("[GameStatePatches] Minimap follow restored after revive");
        }

        private static void SnapMinimapToLocalPlayer(MinimapCamera minimap)
        {
            var player = GameManager.Instance?.player;
            if (player == null || minimap == null)
                return;

            var cameraTransform = minimap.minimapCamera != null
                ? minimap.minimapCamera.transform
                : minimap.transform;

            var position = cameraTransform.position;
            position.x = player.transform.position.x;
            position.z = player.transform.position.z;
            cameraTransform.position = position;
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(GameManager), nameof(GameManager.OnDied))]
        private static bool GameManager_OnDied_Prefix(GameManager __instance)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None) return true;

            if (_forcingNetworkGameOver)
            {
                __instance._isGameOver_k__BackingField = true;
                Managers.MatchContext.Current?.GameState.TransitionTo(Managers.GameLifecycleState.GameOver);
                HarmonyPatches.Player.DeathSequenceOverride.NotifyVanillaOnDiedRan();
                return true;
            }

            ModLogger.Diag($"[GameState] Local death handling started; role={SteamNetworkManager.Mode}. Checking remaining players before ending the run.");

            Managers.MatchContext.Current?.LocalPlayer.UpdatePlayerDeath(true);

            if (Managers.MatchContext.Current?.RemotePlayers.AreAllRemotePlayersDead() != true)
            {
                __instance._isGameOver_k__BackingField = false;
            }
            else
            {
                // Everyone is dead, so the run is over. Set the flag and broadcast here like
                // TriggerNetworkGameOver does. Once GameOver is set below,
                // TryEndGameIfAllPlayersDead can't send it anymore.
                if (!_networkGameOverTriggered)
                {
                    _networkGameOverTriggered = true;

                    if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
                    {
                        ModLogger.Msg("[GameState] Ending multiplayer run (vanilla OnDied, all players dead)");
                        SteamNetworkServer.Instance?.BroadcastMessage(new GameOverMessage());
                    }
                }

                __instance._isGameOver_k__BackingField = true;
                Managers.MatchContext.Current?.GameState.TransitionTo(Managers.GameLifecycleState.GameOver);
                // The death subscribers are already running if we got here. Just stop suppressing,
                // don't run them again.
                HarmonyPatches.Player.DeathSequenceOverride.RestoreDeath(invokeVanilla: false);
                HarmonyPatches.Player.DeathSequenceOverride.NotifyVanillaOnDiedRan();
                return true;
            }


            try
            {
            }
            catch (System.Exception ex)
            {
                ModLogger.Error("[GameState] Game-over callback failed.", ex);
            }

            // PlayerDied_Postfix starts spectating
            // (DeathSequenceOverride.EnterSpectatorForLocalDeath). Vanilla's death visuals are
            // skipped so the screen doesn't go black while spectating.
            return false;
        }

        private static void EnterSpectatorMode()
        {
            try
            {
            var playerCamera = UnityEngine.Object.FindObjectOfType<PlayerCamera>();
            if (playerCamera != null)
            {
                playerCamera.cameraState = PlayerCamera.ECameraState.Player3rd;
                ModLogger.Msg("Set camera to normal mode for spectating");
            }

                ModLogger.Msg("Successfully entered spectator mode");
            }
            catch (System.Exception ex)
            {
                ModLogger.Error("[GameState] Failed to enter spectator mode after local death.", ex);
            }
        }

        #endregion

        public static void PrintGeneratedMapList()
        {
            var mapData = MapController.currentMap;
            if (!mapData)
            {
                ModLogger.Warning("[MapReport] Cannot print generated stages: MapController.currentMap is unavailable.");
                return;
            }

            ModLogger.Msg("========================================");
            ModLogger.Msg($"MAP GENERATION REPORT");
            ModLogger.Msg($"Seed: {MapGenerator.seed}");

            var stages = mapData.stages;

            if (stages == null)
            {
                ModLogger.Warning("[MapReport] Cannot print generated stages: the current map has no stage list.");
            }
            else
            {
                ModLogger.Msg($"Generated Count: {stages.Count}");
                for (int i = 0; i < stages.Count; i++)
                {
                    var stage = stages[i];
                    if (stage)
                    {
                        string name = stage.GetName();
                        ModLogger.Msg($"[{i}] {name}");
                    }
                }
            }
            ModLogger.Msg("========================================");
        }

    }
}

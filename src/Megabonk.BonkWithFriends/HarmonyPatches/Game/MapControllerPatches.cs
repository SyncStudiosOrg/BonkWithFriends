using HarmonyLib;
using Assets.Scripts.Managers;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Networking.Steam;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Game
{
    [HarmonyPatch]
    public static class MapControllerPatches
    {
        #region Stage Loading Patches

        private static bool _isNetworkLoading = false;
        private static bool _nextStageLoadStarted;
        private static int _nextStageLoadInitialIndex;
        private static bool _isFirstLoad;

        internal static bool IsNetworkLoading => _isNetworkLoading;
        internal static void SetNetworkLoading(bool value) => _isNetworkLoading = value;

        [HarmonyPrefix]
        [HarmonyPatch(typeof(MapController), nameof(MapController.LoadNextStage))]
        private static bool LoadNextStage_Prefix(out bool __state)
        {
            __state = false;
            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                _isFirstLoad = MapController.index < 0;
                // The first load goes from -1 to 0 from the menu and unloads no gameplay scene.
                // Setting the flag there would block the first boss exit.
                if (MapController.index >= 0)
                {
                    // The portal and its recovery can both fire in one frame. Only allow one until
                    // the old scene unloads.
                    if (_nextStageLoadStarted)
                    {
                        ModLogger.Diag($"[Portal] Duplicate stage load suppressed; currentStage={MapController.index}, fromStage={_nextStageLoadInitialIndex}.");
                        return false;
                    }
                    _nextStageLoadInitialIndex = MapController.index;
                    _nextStageLoadStarted = true;
                }
                __state = true;
                Networking.Handlers.PlayerSystem.ReviveAllAndBroadcast();

                // Endless: from the final boss to the next map's first stage.
                if (!_isFirstLoad && MapController.isFinalBossStage && Managers.EndlessRun.Active &&
                    !Managers.EndlessRun.EnterMap(Managers.EndlessRun.NextMap(), Managers.EndlessRun.MapsCleared + 1))
                {
                    _nextStageLoadStarted = false;
                    __state = false;
                    return false;
                }
                return true;
            }

            if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
            {
                if (MapController.index == -1) return true;

                return _isNetworkLoading;
            }

            return true;
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(MapController), nameof(MapController.LoadNextStage))]
        private static void LoadNextStage_Postfix(bool __state)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.Server && !__state)
                return;
            GameStatePatches.PrintGeneratedMapList();

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                int newIndex = MapController.index;

                if (_isFirstLoad) return;
                // Index 0 is the next map in Endless. Its final boss was already counted.
                if (newIndex > 0)
                    Managers.Party.TeamQuests.OnStageCleared();

                ModLogger.Diag($"[Portal] Host advanced stage; fromStage={_nextStageLoadInitialIndex}, toStage={newIndex}. Publishing LoadStage.");
                Managers.MatchContext.Current?.HostEnemies?.Dispose();

                var msg = new LoadStageMessage
                {
                    StageIndex = newIndex,
                    Map = (int)MapController.currentMap.eMap,
                    MapsCleared = Managers.EndlessRun.MapsCleared
                };
                SteamNetworkServer.Instance.BroadcastMessage(msg);
            }
            else if (SteamNetworkManager.Mode == SteamNetworkMode.Client && _isNetworkLoading)
            {
                Managers.MatchContext.Current?.TimeSync.Initialize();
                if (MapController.index > 0)
                    Managers.Party.TeamQuests.OnStageCleared();

                _isNetworkLoading = false;
            }
        }

        // LoadFinalStage must only run once: it flips isFinalBossStage and starts a loading
        // transition (IDA). Every peer calls it twice, from the network message and from the
        // portal's coroutine two seconds later. First one wins. Cleared by
        // MatchContext.ClearFloorState after the old scene unloads.
        private static bool _finalStageLoadStarted;

        internal static void ResetFinalStageLatch()
        {
            _finalStageLoadStarted = false;
            _nextStageLoadStarted = false;
        }

        [HarmonyFinalizer]
        [HarmonyPatch(typeof(MapController), nameof(MapController.LoadNextStage))]
        private static System.Exception LoadNextStage_Finalizer(System.Exception __exception, bool __state)
        {
            if (__state && __exception != null && MapController.index == _nextStageLoadInitialIndex)
                _nextStageLoadStarted = false;
            return __exception;
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(MapController), nameof(MapController.LoadFinalStage))]
        private static bool LoadFinalStage_Prefix(out bool __state)
        {
            __state = false;
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return true;

            if (_finalStageLoadStarted)
            {
                ModLogger.Msg("[MapControllerPatches] Duplicate LoadFinalStage suppressed");
                return false;
            }

            _finalStageLoadStarted = true;
            __state = true;
            return true;
        }

        // Host: tell everyone about the final boss stage. Normally each peer gets there through its
        // own portal coroutine, but a client that missed the portal message would be left behind.
        // LoadStageMessage only covers normal floors.
        [HarmonyPostfix]
        [HarmonyPatch(typeof(MapController), nameof(MapController.LoadFinalStage))]
        private static void LoadFinalStage_Postfix(bool __state)
        {
            // Postfixes run even when the prefix skipped the original, so don't broadcast a blocked
            // duplicate.
            if (!__state)
                return;

            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return;

            Managers.MatchContext.Current?.HostEnemies?.Dispose();

            SteamNetworkServer.Instance?.BroadcastMessage(new LoadFinalStageMessage());
            ModLogger.Msg("[MapControllerPatches] Host entered final boss stage; broadcast LoadFinalStage");
        }

        [HarmonyFinalizer]
        [HarmonyPatch(typeof(MapController), nameof(MapController.LoadFinalStage))]
        private static System.Exception LoadFinalStage_Finalizer(System.Exception __exception, bool __state)
        {
            if (__state && __exception != null)
                _finalStageLoadStarted = false;
            return __exception;
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(MapController), nameof(MapController.RestartRun))]
        public static bool RestartRun_Prefix()
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None) return true;

            return false;
        }

        #endregion
    }
}

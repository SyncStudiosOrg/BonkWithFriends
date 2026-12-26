using HarmonyLib;

using Megabonk.BonkWithFriends;
using Megabonk.BonkWithFriends.Managers;
using Megabonk.BonkWithFriends.Networking.Steam;

namespace Megabonk.BonkWithFriends.HarmonyPatches.UI
{
    [HarmonyPatch(typeof(TransitionUI))]
    public static class TransitionUiPatches
    {
        [HarmonyPrefix]
        [HarmonyPatch(nameof(TransitionUI.LoadMenu))]
        public static void LoadMenu_Prefix()
        {
            if (!HasMultiplayerState())
                return;

            if (IsEnteringGame())
                return;

            ModLogger.Msg("[MP] TransitionUI.LoadMenu: leaving multiplayer session before menu load.");
            SteamNetworkLobbyManager.LeaveLobby();
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(TransitionUI.LoadMenu))]
        public static void LoadMenu_Postfix()
        {
            if (!HasMultiplayerState())
                return;

            if (IsEnteringGame())
                return;

            ModLogger.Msg("[MP] TransitionUI.LoadMenu finished while multiplayer mode was still active; forcing cleanup.");
            SteamNetworkLobbyManager.LeaveLobby();
        }

        private static bool HasMultiplayerState()
        {
            return SteamNetworkManager.Mode != SteamNetworkMode.None
                   || SteamNetworkLobbyManager.State != SteamNetworkLobbyState.None
                   || MatchContext.Current != null;
        }

        private static bool IsEnteringGame()
        {
            var ctx = MatchContext.Current;
            return ctx?.SpawnSync?.IsWaitingForPlayers == true;
        }
    }
}

using HarmonyLib;
using Megabonk.BonkWithFriends.Networking.Handlers;
using Megabonk.BonkWithFriends.Networking.Steam;

namespace Megabonk.BonkWithFriends.HarmonyPatches.UI
{
    // Releases our pause when the Escape menu closes. If the game was already paused when the menu
    // opened, PauseUi skips MyTime.Unpause on Resume, and our pause would never be released.
    [HarmonyPatch(typeof(PauseUi))]
    internal static class PauseUiPatches
    {
        [HarmonyPostfix]
        [HarmonyPatch(nameof(PauseUi.Pause))]
        private static void Pause_Postfix()
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return;

            // Don't check IsPaused() here. On clients it stays false until the host accepts. Resume
            // and OnDisable both release it.
            PauseSyncSystem.SetLocalPauseSource(LocalPauseSource.PauseMenu, true);
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(PauseUi.Resume))]
        private static void Resume_Postfix()
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.None)
                PauseSyncSystem.SetLocalPauseSource(LocalPauseSource.PauseMenu, false);
        }

        [HarmonyPostfix]
        [HarmonyPatch("OnDisable")]
        private static void OnDisable_Postfix()
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.None)
                PauseSyncSystem.SetLocalPauseSource(LocalPauseSource.PauseMenu, false);
        }
    }
}

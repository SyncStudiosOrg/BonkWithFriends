using HarmonyLib;
using Assets.Scripts.Inventory__Items__Pickups;
using Megabonk.BonkWithFriends.Networking.Steam;

namespace Megabonk.BonkWithFriends.HarmonyPatches.UI
{
    // HealthUI draws whichever PlayerHealth its static events pass in, and teammates' avatars have
    // their own. Every handler ends in UpdateBars (IDA), so swap ours back in there.
    [HarmonyPatch(typeof(HealthUI))]
    internal static class HealthUiPatches
    {
        private static bool _loggedForeignRedraw;

        [HarmonyPrefix]
        [HarmonyPatch(nameof(HealthUI.UpdateBars))]
        private static void UpdateBars_Prefix(ref PlayerHealth __0)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None || __0 == null)
                return;

            var local = GameManager.Instance?.player?.inventory?.playerHealth;
            if (local == null || local.Pointer == __0.Pointer)
                return;

            if (!_loggedForeignRedraw)
            {
                _loggedForeignRedraw = true;
                ModLogger.Msg("[HealthUiPatches] Health bar was asked to draw a teammate avatar's health; drawing the local player's instead.");
            }

            __0 = local;
        }
    }
}

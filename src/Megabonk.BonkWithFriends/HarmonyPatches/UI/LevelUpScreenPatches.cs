using HarmonyLib;
using Assets.Scripts.Managers;
using Assets.Scripts.UI.InGame.Levelup;
using Assets.Scripts.Utility;
using Megabonk.BonkWithFriends.Networking.Handlers;
using Megabonk.BonkWithFriends.Networking.Steam;

namespace Megabonk.BonkWithFriends.HarmonyPatches.UI
{
    // The shady guy uses this screen too but gives no grace.
    [HarmonyPatch(typeof(LevelupScreen))]
    internal static class LevelUpScreenPatches
    {
        private const string ShadyGuyWarning = "You are vulnerable during shady guy interaction!";

        [HarmonyPostfix]
        [HarmonyPatch(nameof(LevelupScreen.ShowLevelupScreen))]
        private static void ShowLevelupScreen_Postfix(LevelupScreen __instance)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return;

            // With nothing left to upgrade, the game closes the screen before this runs (IDA).
            // Pausing now would freeze everyone, because no window is left to end the pause.
            if (!__instance.window.activeSelf)
                return;

            RewardInputGracePatches.Begin();

            if (!GameManager.Instance.player.playerInput.CanInput())
            {
                ModLogger.Msg("[LevelUpUI] Skipping invincibility - player input disabled");
                return;
            }

            if (InteractableShadyGuy.currentlyInteracting != null)
            {
                RewardGrace.ShowWarning(__instance.transform, ShadyGuyWarning);
                return;
            }

            MyTime.Unpause();
            PauseSyncSystem.SetLocalPauseSource(LocalPauseSource.LevelUp, true);

            RewardGrace.WindowOpened(__instance.transform);
        }

        // Refresh returns early without refreshes or gold (IDA). Only count a real one.
        [HarmonyPrefix]
        [HarmonyPatch(nameof(LevelupScreen.Refresh))]
        private static void Refresh_Prefix(LevelupScreen __instance, out int __state)
        {
            __state = SteamNetworkManager.Mode == SteamNetworkMode.None ? -1 : __instance.GetRefreshesUsed();
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(LevelupScreen.Refresh))]
        private static void Refresh_Postfix(LevelupScreen __instance, int __state)
        {
            if (__state < 0 || __instance.GetRefreshesUsed() == __state)
                return;

            PickTimer.Restart();

            // Same exceptions as when opening the screen.
            if (InteractableShadyGuy.currentlyInteracting != null || !GameManager.Instance.player.playerInput.CanInput())
                return;

            RewardGrace.WindowOpened(__instance.transform);
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(LevelupScreen.OnClose))]
        private static void OnClose_Postfix()
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return;

            PauseSyncSystem.SetLocalPauseSource(LocalPauseSource.LevelUp, false);

            if (InteractableShadyGuy.currentlyInteracting != null)
            {
                RewardGrace.HideWarning();
                InteractableShadyGuy.currentlyInteracting = null;
                return;
            }

            RewardGrace.WindowClosed();
        }

        internal static void ClearState()
        {
            PauseSyncSystem.SetLocalPauseSource(LocalPauseSource.LevelUp, false);
        }
    }
}

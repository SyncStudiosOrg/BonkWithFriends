using HarmonyLib;

using Assets.Scripts.Managers;
using Assets.Scripts.UI.InGame.Rewards;
using Assets.Scripts.Utility;
using Megabonk.BonkWithFriends.Networking.Steam;
using Megabonk.BonkWithFriends.Networking.Handlers;

namespace Megabonk.BonkWithFriends.HarmonyPatches.UI
{
    // Skips the chest opening animation in multiplayer.
    [HarmonyPatch(typeof(ChestOpening))]
    internal static class ChestOpeningPatches
    {
        [HarmonyPostfix]
        [HarmonyPatch(nameof(ChestOpening.OpenChest))]
        private static void OpenChest_Postfix(ChestOpening __instance)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return;

            __instance.skipped = true;
        }
    }

    [HarmonyPatch(typeof(ChestWindowUi))]
    internal static class ChestWindowUiPatches
    {
        [HarmonyPostfix]
        [HarmonyPatch(nameof(ChestWindowUi.Open))]
        private static void Open_Postfix(ChestWindowUi __instance)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return;

            PauseSyncSystem.SetLocalPauseSource(LocalPauseSource.Chest, true);
            RewardInputGracePatches.Begin();
            // Protect the player as soon as the window covers the screen. Do it before opening, so
            // an error there can't skip it.
            if (GameManager.Instance.player.playerInput.CanInput())
                RewardGrace.WindowOpened(__instance.transform);
            __instance.OpenButton();
            // Open schedules ShowOpenButton 0.35s later. We open right away, so cancel it. Leave
            // b_open alone, later windows need it.
            __instance.CancelInvoke("ShowOpenButton");
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(ChestWindowUi.OpeningFinished))]
        private static void OpeningFinished_Postfix(ChestWindowUi __instance)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return;

            if (!GameManager.Instance.player.playerInput.CanInput())
            {
                ModLogger.Msg("[ChestUI] Skipping invincibility - player input disabled");
                return;
            }

            MyTime.Unpause();

            // The full grace starts when the item is shown and can be picked.
            RewardGrace.WindowOpened(__instance.transform);
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(ChestWindowUi.OnClose))]
        private static void OnClose_Postfix()
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return;

            PauseSyncSystem.SetLocalPauseSource(LocalPauseSource.Chest, false);
            RewardGrace.WindowClosed();
        }

        internal static void ClearState()
        {
            PauseSyncSystem.SetLocalPauseSource(LocalPauseSource.Chest, false);
        }
    }
}

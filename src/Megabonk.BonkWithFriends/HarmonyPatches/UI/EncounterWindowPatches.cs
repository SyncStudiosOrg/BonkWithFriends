using HarmonyLib;

using Assets.Scripts.UI.InGame.Levelup;
using Assets.Scripts.UI.InGame.Rewards;
using Assets.Scripts.Utility;
using Megabonk.BonkWithFriends.Networking.Steam;
using Megabonk.BonkWithFriends.Networking.Handlers;

namespace Megabonk.BonkWithFriends.HarmonyPatches.UI
{
    [HarmonyPatch(typeof(EncounterWindows))]
    internal static class EncounterWindowPatches
    {
        [HarmonyPrefix]
        [HarmonyPatch(nameof(EncounterWindows.AddEncounter))]
        public static bool AddEncounter_Prefix(EncounterWindows __instance, EEncounter rewardWindowType)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return true;

            if (Items.ChargeShrineRewardPatches.IsTransitioning)
                return true; // real portal travel, keep vanilla's delay

            // A crypt teleport that starts during a grace period. Open the reward now, or the game
            // keeps it for the next floor.
            bool graceDeferral = GameManager.Instance?.player?.isTeleporting == true &&
                RewardGrace.IsActive &&
                !Items.ChargeShrineRewardPatches.IsTransitioning;
            if (__instance.encounterInProgress || graceDeferral)
            {
                Items.ChargeShrineRewardPatches.TrackNativeEncounter(rewardWindowType);
                __instance.rewardQueue.Enqueue(rewardWindowType);
                if (!__instance.encounterInProgress) __instance.PopReward();
                return false;
            }

            if (GameManager.Instance?.player?.isTeleporting != true)
                Items.ChargeShrineRewardPatches.TrackNativeEncounter(rewardWindowType);
            return true;
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(EncounterWindows.PopReward))]
        private static bool PopReward_Prefix(EncounterWindows __instance, out bool __state)
        {
            __state = false;
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return true;

            if (Items.ChargeShrineRewardPatches.IsTransitioning)
                return false;

            if (!GameManager.Instance.player.playerInput.CanInput())
                return false;

            if (GameManager.Instance.player.IsDead() || __instance.rewardQueue.Count == 0)
                return false;

            Items.ChargeShrineRewardPatches.PrepareOpen(__instance);
            __state = true;
            // Claim the pause before PopReward pauses and opens the reward.
            PauseSyncSystem.SetLocalPauseSource(LocalPauseSource.RewardQueue, true);
            // After claiming RewardQueue, so there's always at least one pause owner.
            ClosePauseMenu();
            return true;
        }

        private static void ClosePauseMenu()
        {
            var pause = UiManager.Instance?.pause;
            if (pause == null || !pause.IsPaused())
                return;

            pause.gameObject.SetActive(false);
            ModLogger.Msg("[PauseMenu] Closed the pause menu: a reward window is opening.");
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(EncounterWindows.PopReward))]
        private static void PopReward_Postfix(EncounterWindows __instance, bool __state)
        {
            if (!__state || SteamNetworkManager.Mode == SteamNetworkMode.None)
                return;

            if (!__instance.encounterInProgress)
                PauseSyncSystem.SetLocalPauseSource(LocalPauseSource.RewardQueue, false);
            RewardInputGracePatches.Begin();
            if (__instance.encounterInProgress)
                PickTimer.Restart();
            // PopReward pauses before it opens the window. Resume if host pause sync is off. If a
            // choice is still open somewhere, the pause owners keep this from resuming.
            MyTime.Unpause();
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(EncounterWindows.RewardFinished))]
        private static void RewardFinished_Postfix(EncounterWindows __instance)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return;

            // RewardFinished opens the next queued reward right away. Keep the pause until there
            // are none left.
            PauseSyncSystem.SetLocalPauseSource(LocalPauseSource.RewardQueue, __instance.encounterInProgress);
            if (!__instance.encounterInProgress)
            {
                RewardInputGracePatches.ClearState();
                PickTimer.WindowClosed();
            }
        }

        [HarmonyFinalizer]
        [HarmonyPatch(nameof(EncounterWindows.PopReward))]
        private static System.Exception PopReward_Finalizer(EncounterWindows __instance, System.Exception __exception, bool __state)
        {
            if (__state && __exception != null && !__instance.encounterInProgress)
                PauseSyncSystem.SetLocalPauseSource(LocalPauseSource.RewardQueue, false);
            return __exception;
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(EncounterWindows.LateUpdate))]
        private static void LateUpdate_Prefix(EncounterWindows __instance)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return;

            if (!GameManager.Instance.player.playerInput.CanInput())
                return;


            if (GameManager.Instance.player.IsDead())
                return;

            if (__instance.rewardQueue.Count > 0 && !__instance.encounterInProgress)
            {
                __instance.PopReward();
            }
        }
    }
}

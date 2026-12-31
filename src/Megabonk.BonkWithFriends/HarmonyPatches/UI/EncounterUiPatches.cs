using HarmonyLib;

using Assets.Scripts.Managers;
using Assets.Scripts.UI.InGame.Rewards;
using Assets.Scripts.Utility;
using Megabonk.BonkWithFriends.Networking.Steam;
using Megabonk.BonkWithFriends.Networking.Handlers;
using UnityEngine;

namespace Megabonk.BonkWithFriends.HarmonyPatches.UI
{
    [HarmonyPatch(typeof(EncounterUi))]
    internal static class EncounterUiPatches
    {
        [HarmonyPostfix]
        [HarmonyPatch(nameof(EncounterUi.Open))]
        private static void Open_Postfix(EEncounter encounterType)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return;

            PickTimer.SetEncounterType(encounterType);

            PauseSyncSystem.SetLocalPauseSource(LocalPauseSource.Encounter, true);
            RewardInputGracePatches.Begin();

            if (!GameManager.Instance.player.playerInput.CanInput())
            {
                ModLogger.Msg("[EncounterUI] Skipping invincibility - player input disabled");
                return;
            }

            MyTime.Unpause();

            RewardGrace.WindowOpened(CountdownParent());
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(EncounterUi.OnClose))]
        private static void OnClose_Postfix()
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return;

            PauseSyncSystem.SetLocalPauseSource(LocalPauseSource.Encounter, false);
            // The windows' root stays on screen, so the countdown can be shown there.
            RewardGrace.WindowClosed(CountdownParent());
        }

        private static Transform CountdownParent()
        {
            var windows = UiManager.Instance != null ? UiManager.Instance.encounterWindows : null;
            return windows ? windows.transform : null;
        }

        internal static void ClearState()
        {
            PauseSyncSystem.SetLocalPauseSource(LocalPauseSource.Encounter, false);
        }
    }
}

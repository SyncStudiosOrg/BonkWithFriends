using HarmonyLib;
using Megabonk.BonkWithFriends.Managers.World;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Steam;

namespace Megabonk.BonkWithFriends.HarmonyPatches.FinalBoss
{
    [HarmonyPatch(typeof(BossPylon))]
    internal static class BossPylonPatches
    {
        [HarmonyPrefix]
        [HarmonyPatch(nameof(BossPylon.Complete))]
        private static bool Complete_Prefix() =>
            SteamNetworkManager.Mode != SteamNetworkMode.Client
            || Managers.MatchContext.Current?.FinalBossSync.IsApplyingState == true;

        [HarmonyPrefix]
        [HarmonyPatch(nameof(BossPylon.OnTriggerEnter))]
        private static bool OnTriggerEnter_Prefix(BossPylon __instance)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return true;

            if (Managers.MatchContext.Current?.SpawnedObjects.CanSendNetworkMessages != true)
                return true;

            if (Managers.MatchContext.Current?.SpawnedObjects.TryGetObjectId(__instance.gameObject, out int pylonId) != true)
            {
                ModLogger.Warning("[BossPylon] Pylon has no network ID assigned");
                return true;
            }

            var message = new BossPylonChargeMessage
            {
                PylonId = pylonId,
                IsStarting = true
            };

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                SteamNetworkServer.Instance?.BroadcastMessage(message);
                ModLogger.Msg($"[BossPylon] Server broadcasting pylon {pylonId} charge start");
            }
            else if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
            {
                SteamNetworkClient.Instance?.SendMessage(message);
                ModLogger.Msg($"[BossPylon] Client sending pylon {pylonId} charge start to server");
                return false; // wait for the server
            }

            return true;
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(BossPylon.OnTriggerExit))]
        private static bool OnTriggerExit_Prefix(BossPylon __instance)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return true;

            if (Managers.MatchContext.Current?.SpawnedObjects.CanSendNetworkMessages != true)
                return true;

            if (Managers.MatchContext.Current?.SpawnedObjects.TryGetObjectId(__instance.gameObject, out int pylonId) != true)
            {
                ModLogger.Warning("[BossPylon] Pylon has no network ID assigned");
                return true;
            }

            var message = new BossPylonChargeMessage
            {
                PylonId = pylonId,
                IsStarting = false
            };

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                SteamNetworkServer.Instance?.BroadcastMessage(message);
                ModLogger.Msg($"[BossPylon] Server broadcasting pylon {pylonId} charge stop");
            }
            else if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
            {
                SteamNetworkClient.Instance?.SendMessage(message);
                ModLogger.Msg($"[BossPylon] Client sending pylon {pylonId} charge stop to server");
                return false; // wait for the server
            }

            return true;
        }
    }
}

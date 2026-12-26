using Megabonk.BonkWithFriends.Steam;
using HarmonyLib;
using Assets.Scripts.Inventory__Items__Pickups.Interactables;
using Megabonk.BonkWithFriends.Managers.World;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Networking.Steam;
using Steamworks;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Items
{
    [HarmonyPatch(typeof(ChargeShrine))]
    public static class ChargeShrinePatches
    {
        [HarmonyPrefix]
        [HarmonyPatch(nameof(ChargeShrine.OnTriggerEnter))]
        private static bool OnTriggerEnter_Prefix(ChargeShrine __instance)
        {
            if (SteamNetworkLobbyManager.State != SteamNetworkLobbyState.Joined)
                return true;

            if (Managers.MatchContext.Current?.SpawnedObjects.CanSendNetworkMessages != true)
                return true;

            int shrineObjectId = 0;
            if (Managers.MatchContext.Current?.SpawnedObjects.TryGetObjectId(__instance.gameObject, out shrineObjectId) != true)
            {
                ModLogger.Warning(
                    $"[ChargeShrinePatches] Shrine {__instance.gameObject.name} has no network ID!");
                return true; // not tracked, let vanilla run
            }

            var localSteamId = LocalSteamIdentity.UserId.m_SteamID;
            var msg = new StartChargingShrineMessage
            {
                ShrineObjectId = shrineObjectId,
                PlayerSteamId = localSteamId
            };

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                bool isFirst = ChargeShrineState.AddCharger(shrineObjectId, localSteamId);
                SteamNetworkServer.Instance?.BroadcastMessage(msg);

                ModLogger.Msg($"[ChargeShrinePatches] Host started charging shrine {shrineObjectId}. First: {isFirst}");

                return isFirst;
            }
            else
            {
                SteamNetworkClient.Instance?.SendMessage(msg);

                ModLogger.Msg($"[ChargeShrinePatches] Client requesting to charge shrine {shrineObjectId}");

                return false;
            }
        }

        // Runs even when the prefix skipped vanilla.
        [HarmonyPostfix]
        [HarmonyPatch(nameof(ChargeShrine.OnTriggerEnter))]
        private static void OnTriggerEnter_Postfix(ChargeShrine __instance) => ApplyChargeSpeed(__instance);

        [HarmonyPostfix]
        [HarmonyPatch(nameof(ChargeShrine.OnTriggerExit))]
        private static void OnTriggerExit_Postfix(ChargeShrine __instance) => ApplyChargeSpeed(__instance);

        private static void ApplyChargeSpeed(ChargeShrine shrine)
        {
            if (SteamNetworkLobbyManager.State != SteamNetworkLobbyState.Joined)
                return;

            int shrineObjectId = 0;
            if (Managers.MatchContext.Current?.SpawnedObjects.TryGetObjectId(shrine.gameObject, out shrineObjectId) == true)
                ChargeShrineState.ApplyChargeSpeed(shrineObjectId, shrine);
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(ChargeShrine.OnTriggerExit))]
        public static bool OnTriggerExit_Prefix(ChargeShrine __instance)
        {
            if (SteamNetworkLobbyManager.State != SteamNetworkLobbyState.Joined)
                return true;

            if (Managers.MatchContext.Current?.SpawnedObjects.CanSendNetworkMessages != true)
                return true;

            int shrineObjectId = 0;
            if (Managers.MatchContext.Current?.SpawnedObjects.TryGetObjectId(__instance.gameObject, out shrineObjectId) != true)
            {
                ModLogger.Warning(
                    $"[ChargeShrinePatches] Shrine {__instance.gameObject.name} has no network ID!");
                return true;
            }

            var localSteamId = LocalSteamIdentity.UserId.m_SteamID;
            var msg = new StopChargingShrineMessage
            {
                ShrineObjectId = shrineObjectId,
                PlayerSteamId = localSteamId
            };

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                bool isEmpty = ChargeShrineState.RemoveCharger(shrineObjectId, localSteamId);
                SteamNetworkServer.Instance?.BroadcastMessage(msg);

                ModLogger.Msg(
                    $"[ChargeShrinePatches] Host stopped charging shrine {shrineObjectId}. Empty: {isEmpty}");

                return isEmpty;
            }
            else
            {
                SteamNetworkClient.Instance?.SendMessage(msg);

                ModLogger.Msg(
                    $"[ChargeShrinePatches] Client requesting to stop charging shrine {shrineObjectId}");

                return false;
            }
        }
    }
}

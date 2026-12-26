using HarmonyLib;
using Megabonk.BonkWithFriends.Managers.World;
using Megabonk.BonkWithFriends.Managers.Enemies;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Steam;

namespace Megabonk.BonkWithFriends.HarmonyPatches.FinalBoss
{
    [HarmonyPatch(typeof(BossLamp))]
    internal static class BossLampPatches
    {
        private static int _applyingHostStateDepth;

        internal static void ApplyHostState(BossLamp lamp, bool isTurnedOn)
        {
            if (!lamp || lamp.isTurnedOn == isTurnedOn)
                return;

            _applyingHostStateDepth++;
            try
            {
                if (isTurnedOn)
                    lamp.Complete();
                else
                    lamp.Deactivate();
            }
            finally
            {
                _applyingHostStateDepth--;
            }
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(BossLamp.Complete))]
        private static bool Complete_Prefix(BossLamp __instance, out bool __state)
        {
            __state = __instance.isTurnedOn;
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return true;
            if (__state)
                return false;
            return SteamNetworkManager.Mode == SteamNetworkMode.Server || _applyingHostStateDepth > 0;
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(BossLamp.Complete))]
        private static void Complete_Postfix(BossLamp __instance, bool __state)
        {
            if (!__state && __instance.isTurnedOn)
                BroadcastState(__instance, true);
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(BossLamp.Deactivate))]
        private static bool Deactivate_Prefix(BossLamp __instance, out bool __state)
        {
            __state = __instance.isTurnedOn;
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return true;
            if (!__state)
                return false;
            return SteamNetworkManager.Mode == SteamNetworkMode.Server || _applyingHostStateDepth > 0;
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(BossLamp.Deactivate))]
        private static void Deactivate_Postfix(BossLamp __instance, bool __state)
        {
            if (__state && !__instance.isTurnedOn)
                BroadcastState(__instance, false);
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(BossLamp.CheckRandomDeactivate))]
        private static bool CheckRandomDeactivate_Prefix() =>
            SteamNetworkManager.Mode != SteamNetworkMode.Client;

        private static void BroadcastState(BossLamp lamp, bool isTurnedOn)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return;

            var objects = Managers.MatchContext.Current?.SpawnedObjects;
            if (objects?.TryGetObjectId(lamp.gameObject, out int lampId) != true)
            {
                ModLogger.Warning("[BossLamp] Cannot publish lamp state without a network ID");
                return;
            }

            SteamNetworkServer.Instance?.BroadcastMessage(new BossLampStateMessage
            {
                SessionId = EnemyMessageStamp.SessionId,
                RoundId = EnemyMessageStamp.RoundId,
                LampId = lampId,
                IsTurnedOn = isTurnedOn
            });
        }

        // The first player to enter starts the charge. Others are blocked until they leave.
        [HarmonyPrefix]
        [HarmonyPatch(nameof(BossLamp.OnTriggerEnter))]
        private static bool OnTriggerEnter_Prefix(BossLamp __instance)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return true;

            if (Managers.MatchContext.Current?.SpawnedObjects.CanSendNetworkMessages != true)
                return true;

            if (Managers.MatchContext.Current?.SpawnedObjects.TryGetObjectId(__instance.gameObject, out int lampId) != true)
            {
                ModLogger.Warning("[BossLamp] Lamp has no network ID assigned");
                return true;
            }

            var message = new BossLampChargeMessage
            {
                LampId = lampId,
                IsStarting = true
            };

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                SteamNetworkServer.Instance?.BroadcastMessage(message);
                ModLogger.Msg($"[BossLamp] Server broadcasting lamp {lampId} charge start");
            }
            else if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
            {
                SteamNetworkClient.Instance?.SendMessage(message);
                ModLogger.Msg($"[BossLamp] Client sending lamp {lampId} charge start to server");
                return false; // wait for the server
            }

            return true;
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(BossLamp.OnTriggerExit))]
        private static bool OnTriggerExit_Prefix(BossLamp __instance)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return true;

            if (Managers.MatchContext.Current?.SpawnedObjects.CanSendNetworkMessages != true)
                return true;

            if (Managers.MatchContext.Current?.SpawnedObjects.TryGetObjectId(__instance.gameObject, out int lampId) != true)
            {
                ModLogger.Warning("[BossLamp] Lamp has no network ID assigned");
                return true;
            }

            var message = new BossLampChargeMessage
            {
                LampId = lampId,
                IsStarting = false
            };

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                SteamNetworkServer.Instance?.BroadcastMessage(message);
                ModLogger.Msg($"[BossLamp] Server broadcasting lamp {lampId} charge stop");
            }
            else if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
            {
                SteamNetworkClient.Instance?.SendMessage(message);
                ModLogger.Msg($"[BossLamp] Client sending lamp {lampId} charge stop to server");
                return false; // wait for the server
            }

            return true;
        }
    }
}

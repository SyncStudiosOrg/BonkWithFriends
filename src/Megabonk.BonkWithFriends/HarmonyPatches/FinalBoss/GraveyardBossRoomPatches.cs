using HarmonyLib;
using Megabonk.BonkWithFriends.Managers.World;
using Megabonk.BonkWithFriends.Networking.Steam;
using UnityEngine;

namespace Megabonk.BonkWithFriends.HarmonyPatches.FinalBoss
{
    [HarmonyPatch(typeof(GraveyardBossRoom))]
    internal static class GraveyardBossRoomPatches
    {
        // Above the crypt and pylon ranges, below the reserved ids (1 << 29).
        private const int BossRoomIdBase = (1 << 28) + (1 << 20);
        private const int GhostBossLeaveId = BossRoomIdBase;
        private const int LampIdBase = BossRoomIdBase + 1;

        // Same fixed ids on every peer. Activate runs mid-match, when the host no longer broadcasts
        // registrations. lamps is serialized, so the order is the same everywhere.
        [HarmonyPrefix]
        [HarmonyPatch(nameof(GraveyardBossRoom.Activate))]
        private static void Activate_Prefix(GraveyardBossRoom __instance)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return;

            var objects = Managers.MatchContext.Current?.SpawnedObjects;
            if (objects == null)
                return;

            var lamps = __instance.lamps;
            int lampCount = lamps != null ? lamps.Length : 0;
            for (int i = 0; i < lampCount; i++)
            {
                var lamp = lamps[i];
                if (lamp)
                    objects.RegisterSharedObject(LampIdBase + i, lamp.gameObject);
            }

            if (__instance.interactableGhostBossLeave)
                objects.RegisterSharedObject(GhostBossLeaveId, __instance.interactableGhostBossLeave.gameObject);

            ModLogger.Msg($"[GraveyardBossRoom] Registered {lampCount} lamps and boss leave interactable under shared ids");
        }
    }
}

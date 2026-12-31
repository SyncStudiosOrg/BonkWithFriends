using HarmonyLib;

using Assets.Scripts.Inventory__Items__Pickups.Interactables;
using Megabonk.BonkWithFriends.Managers.World;
using Megabonk.BonkWithFriends.Networking.Steam;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Items
{
    [HarmonyPatch]
    internal static class FinalInteractableRegistrationPatches
    {
        [HarmonyPostfix]
        [HarmonyPatch(typeof(InteractableBossSpawnerFinal), nameof(InteractableBossSpawnerFinal.Start))]
        private static void BossSpawnerFinal_Start_Postfix(InteractableBossSpawnerFinal __instance)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None || __instance == null)
                return;

            Managers.MatchContext.Current?.SpawnedObjects.EnsureFinalInteractableRegistered(
                __instance.gameObject, SpawnedObjectManager.FinalBossSpawnerReservedId);
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(InteractablePortalFinal), nameof(InteractablePortalFinal.GetInteractString))]
        private static void PortalFinal_GetInteractString_Postfix(InteractablePortalFinal __instance, ref string __result)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None || __instance == null)
                return;

            if (Managers.EndlessRun.Active)
                __result = "Go to the next map";

            Managers.MatchContext.Current?.SpawnedObjects.EnsureFinalInteractableRegistered(
                __instance.gameObject, SpawnedObjectManager.FinalPortalReservedId);
        }
    }
}



using System.Collections;
using HarmonyLib;
using Assets.Scripts.Inventory__Items__Pickups.Pickups;
using Assets.Scripts.Managers;
using Megabonk.BonkWithFriends.Managers;
using Megabonk.BonkWithFriends.Managers.World;
using Megabonk.BonkWithFriends.Networking.Steam;
using UnityEngine;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Items
{
    [HarmonyPatch(typeof(EffectManager))]
    internal static class EffectManagerPatches
    {
        [HarmonyPrefix]
        [HarmonyPatch(nameof(EffectManager.OnMapGenerationComplete))]
        private static bool OnMapGenerationComplete_Prefix()
        {
            if (SteamNetworkLobbyManager.State != SteamNetworkLobbyState.Joined)
                return true;

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
                return true;

            var em = EffectManager.Instance;
            if (em == null)
                return true;

            if (em.bananaQuest) Managers.MatchContext.Current?.SpawnedObjects.AddPrefab(em.bananaQuest);
            if (em.banditQuest) Managers.MatchContext.Current?.SpawnedObjects.AddPrefab(em.banditQuest);
            if (em.boomboxQuest) Managers.MatchContext.Current?.SpawnedObjects.AddPrefab(em.boomboxQuest);
            if (em.bushQuest) Managers.MatchContext.Current?.SpawnedObjects.AddPrefab(em.bushQuest);
            if (em.katanaQuest) Managers.MatchContext.Current?.SpawnedObjects.AddPrefab(em.katanaQuest);
            if (em.luckTomeQuest) Managers.MatchContext.Current?.SpawnedObjects.AddPrefab(em.luckTomeQuest);
            if (em.shotgunQuest) Managers.MatchContext.Current?.SpawnedObjects.AddPrefab(em.shotgunQuest);
            if (em.presentQuest) Managers.MatchContext.Current?.SpawnedObjects.AddPrefab(em.presentQuest);

            foreach (var grave in em.desertGraves)
            {
                if (grave) Managers.MatchContext.Current?.SpawnedObjects.AddPrefab(grave);
            }

            ModLogger.Msg("[EffectManagerPatches] Client registered quest/grave prefabs, skipping spawn");
            return false;
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(EffectManager.OnMapGenerationComplete))]
        private static void OnMapGenerationComplete_Postfix()
        {
            if (SteamNetworkLobbyManager.State != SteamNetworkLobbyState.Joined)
                return;
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return;

            CoroutineRunner.Start(MarkWorldGenerationCompleteAfterSettle());
        }

        private static IEnumerator MarkWorldGenerationCompleteAfterSettle()
        {
            // Let the ones that register themselves in Start() go first (ShadyGuy/Microwave).
            yield return null;

            var ctx = MatchContext.Current;
            if (ctx == null)
                yield break;

            ctx.SpawnedObjects.MarkWorldGenerationComplete(ctx.SpawnSync.CurrentSyncId);
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(EffectManager.SpawnPickupOrb))]
        public static bool OnSpawnPickupOrb_Prefix(EPickup ePickup, Vector3 position)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return true;

            if (MatchContext.Current?.Pickups?.IsSpawningFromNetwork == true || SteamNetworkManager.Mode == SteamNetworkMode.Server)
                return true;

            return false;
        }
    }
}

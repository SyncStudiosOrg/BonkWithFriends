using HarmonyLib;

using Assets.Scripts._Data.MapsAndStages;
using Assets.Scripts.Game.MapGeneration;
using Assets.Scripts.Managers;
using Megabonk.BonkWithFriends.Managers.World;
using Megabonk.BonkWithFriends.Networking.Steam;
using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Map
{
    // Syncs map objects placed on tiles (boss spawners, flat tiles, map-specific tiles, graveyard
    // portal). Clients register the prefabs and skip the spawn. The host spawns normally and
    // registers the results so they get broadcast.
    [HarmonyPatch(typeof(GenerateTileObjects))]
    public static class GenerateTileObjectsPatches
    {
        [HarmonyPrefix]
        [HarmonyPatch(nameof(GenerateTileObjects.Generate))]
        public static bool Generate_Prefix(GenerateTileObjects __instance, StageData stageData)
        {
            if (SteamNetworkLobbyManager.State != SteamNetworkLobbyState.Joined)
                return true;

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
                return true;

            // Needed to spawn these when the host's SpawnedObjectBatch arrives.
            if (stageData?.stageTilePrefabs != null)
            {
                foreach (var prefab in stageData.stageTilePrefabs.flatTilePrefabs)
                {
                    if (prefab) Managers.MatchContext.Current?.SpawnedObjects.AddPrefab(prefab);
                }

                foreach (var prefab in stageData.stageTilePrefabs.mapSpecificTilesPrefabs)
                {
                    if (prefab) Managers.MatchContext.Current?.SpawnedObjects.AddPrefab(prefab);
                }
            }

            if (__instance.bossSpawner) Managers.MatchContext.Current?.SpawnedObjects.AddPrefab(__instance.bossSpawner);
            if (__instance.bossSpawnerFinal) Managers.MatchContext.Current?.SpawnedObjects.AddPrefab(__instance.bossSpawnerFinal);

            if (MapController.currentMap?.eMap == EMap.Graveyard && __instance.graveyardBossPortal)
                Managers.MatchContext.Current?.SpawnedObjects.AddPrefab(__instance.graveyardBossPortal);

            ModLogger.Msg("[GenerateTileObjectsPatches] Client registered tile prefabs, skipping spawn");
            return false;
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(GenerateTileObjects.Generate))]
        public static void Generate_Postfix(GenerateTileObjects __instance, StageData stageData)
        {
            if (SteamNetworkLobbyManager.State != SteamNetworkLobbyState.Joined)
                return;

            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return;

            var prefabNames = new HashSet<string>();

            if (stageData?.stageTilePrefabs != null)
            {
                foreach (var prefab in stageData.stageTilePrefabs.flatTilePrefabs)
                {
                    if (prefab) prefabNames.Add(prefab.name);
                }

                foreach (var prefab in stageData.stageTilePrefabs.mapSpecificTilesPrefabs)
                {
                    if (prefab) prefabNames.Add(prefab.name);
                }
            }

            if (__instance.bossSpawner) prefabNames.Add(__instance.bossSpawner.name);
            if (__instance.bossSpawnerFinal) prefabNames.Add(__instance.bossSpawnerFinal.name);

            if (MapController.currentMap?.eMap == EMap.Graveyard && __instance.graveyardBossPortal)
                prefabNames.Add(__instance.graveyardBossPortal.name);

            if (prefabNames.Count == 0) return;

            var allObjects = Object.FindObjectsOfType<GameObject>();
            int registered = 0;

            foreach (var obj in allObjects)
            {
                if (!obj) continue;
                string objectName = obj.name;
                if (string.IsNullOrEmpty(objectName)) continue;
                if (Managers.MatchContext.Current?.SpawnedObjects.TryGetObjectId(obj, out _) == true) continue;

                foreach (var prefabName in prefabNames)
                {
                    if (!objectName.StartsWith(prefabName, StringComparison.Ordinal)) continue;

                    Managers.MatchContext.Current?.SpawnedObjects.RegisterHostObject(
                        obj,
                        prefabName,
                        obj.transform.position,
                        obj.transform.rotation
                    );

                    registered++;
                    break;
                }
            }

            ModLogger.Msg($"[GenerateTileObjectsPatches] Server registered {registered} tile objects");
        }
    }
}

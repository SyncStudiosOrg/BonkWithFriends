using HarmonyLib;

using Assets.Scripts.Game.MapGeneration;
using Assets.Scripts.Managers;
using Megabonk.BonkWithFriends.Managers.World;
using Megabonk.BonkWithFriends.Networking.Messages.Client;
using Megabonk.BonkWithFriends.Networking.Steam;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Map
{
    [HarmonyPatch(typeof(MapGenerationController._GenerateMap_d__39))]
    public static class MapGenerationPrefabRegistration
    {
        // Clients only. Has to happen before spawns arrive.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(MapGenerationController._GenerateMap_d__39), nameof(MapGenerationController._GenerateMap_d__39.MoveNext))]
        private static void MoveNext_Prefix(MapGenerationController._GenerateMap_d__39 __instance)
        {
            if (SteamNetworkLobbyManager.State != SteamNetworkLobbyState.Joined)
                return;

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
                return;

            if (__instance._stageData_5__3 == null)
                return;

            ModLogger.Msg("[MapGenerationPrefabRegistration] Client registering map prefabs...");

            int registeredCount = 0;

            foreach (var objs in __instance.__4__this.randomObjectPlacer.randomObjects)
            {
                foreach (var prefab in objs.prefabs)
                {
                    if (prefab)
                    {
                        Managers.MatchContext.Current?.SpawnedObjects.AddPrefab(prefab);
                        registeredCount++;
                    }
                }
            }

            foreach (var objs in __instance._stageData_5__3.randomMapObjects)
            {
                if (objs?.prefabs != null)
                {
                    foreach (var prefab in objs.prefabs)
                    {
                        if (prefab)
                        {
                            Managers.MatchContext.Current?.SpawnedObjects.AddPrefab(prefab);
                            registeredCount++;
                        }
                    }
                }
            }

            foreach (var prefab in __instance.__4__this.randomObjectPlacer.greedShrineSpawns.prefabs)
            {
                if (prefab)
                {
                    Managers.MatchContext.Current?.SpawnedObjects.AddPrefab(prefab);
                    registeredCount++;
                }
            }

            foreach (var prefab in __instance.__4__this.randomObjectPlacer.chargeShrineSpawns.prefabs)
            {
                if (prefab)
                {
                    Managers.MatchContext.Current?.SpawnedObjects.AddPrefab(prefab);
                    registeredCount++;
                }
            }

            foreach (var prefab in __instance._mapData_5__4.shrines)
            {
                if (prefab)
                {
                    Managers.MatchContext.Current?.SpawnedObjects.AddPrefab(prefab);
                    registeredCount++;
                }
            }

            foreach (var randomMapObject in __instance._mapData_5__4.randomObjectsOverride)
            {
                if (randomMapObject?.prefabs != null)
                {
                    foreach (var prefab in randomMapObject.prefabs)
                    {
                        if (prefab)
                        {
                            // InteractablePatches handles Microwave, it needs a rarity.
                            if (prefab.name.Contains("Microwave"))
                            {
                                ModLogger.Msg("[MapGenerationPrefabRegistration] Skipping Microwave (handled by InteractablePatches)");
                                continue;
                            }

                            Managers.MatchContext.Current?.SpawnedObjects.AddPrefab(prefab);
                            registeredCount++;
                        }
                    }
                }
            }

            Managers.MatchContext.Current?.SpawnedObjects.AddPrefab(EffectManager.Instance.frogQuest1);
            registeredCount++;
            Managers.MatchContext.Current?.SpawnedObjects.AddPrefab(EffectManager.Instance.frogQuest2);
            registeredCount++;
            Managers.MatchContext.Current?.SpawnedObjects.AddPrefab(EffectManager.Instance.frogQuest3);
            registeredCount++;

            if (__instance._mapData_5__4?.mapType == Assets.Scripts._Data.MapsAndStages.EMapType.ProceduralMesh)
            {
                if (__instance.__4__this?.bossPortal)
                {
                    Managers.MatchContext.Current?.SpawnedObjects.AddPrefab(__instance.__4__this.bossPortal);
                    registeredCount++;
                }

                if (__instance.__4__this?.bossPortalFinal)
                {
                    Managers.MatchContext.Current?.SpawnedObjects.AddPrefab(__instance.__4__this.bossPortalFinal);
                    registeredCount++;
                }
            }

            ModLogger.Msg($"[MapGenerationPrefabRegistration] Registered {registeredCount} prefabs from map generation");

            // Tell PlayerSceneManager we're done, and process spawn batches that came in early.
            // Without this the client always waits for the full timeout before creating remote
            // players.
            Managers.MatchContext.Current?.SpawnedObjects.OnPrefabRegistrationComplete();
        }
    }
}

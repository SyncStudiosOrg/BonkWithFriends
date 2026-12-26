using HarmonyLib;

using System;
using Assets.Scripts.Game.MapGeneration;
using Assets.Scripts.Inventory__Items__Pickups.Chests;
using Assets.Scripts.Inventory__Items__Pickups.Interactables;
using Assets.Scripts.Inventory__Items__Pickups.Items;
using Assets.Scripts.Managers;
using Megabonk.BonkWithFriends.Managers.World;
using Megabonk.BonkWithFriends.Networking.Steam;
using UnityEngine;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Items
{
    [HarmonyPatch]
    public static class RandomObjectPlacerPatches
    {

        [HarmonyPrefix]
        [HarmonyPatch(typeof(RandomObjectPlacer), nameof(RandomObjectPlacer.RandomObjectSpawner))]
        public static bool RandomObjectSpawner_Prefix(RandomObjectPlacer __instance)
        {
            if (SteamNetworkLobbyManager.State != SteamNetworkLobbyState.Joined)
                return true;

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                ModLogger.Msg($"[RandomObjectPlacerPatches] Host spawning RandomObjects");
                return true;
            }

            ModLogger.Msg($"[RandomObjectPlacerPatches] Client suppressing RandomObjects spawn");
            return false;
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(RandomObjectPlacer), nameof(RandomObjectPlacer.RandomObjectSpawner))]
        public static void RandomObjectSpawner_Postfix(RandomObjectPlacer __instance, RandomMapObject randomObject)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server) return;

            if (randomObject == null) return;

            var allObjects = UnityEngine.Object.FindObjectsOfType<GameObject>();
            int registeredCount = 0;

            var objectNames = new string[allObjects.Length];
            for (int i = 0; i < allObjects.Length; i++)
                objectNames[i] = allObjects[i] ? allObjects[i].name : null;

            foreach (var prefab in randomObject.prefabs)
            {
                if (prefab == null) continue;

                string prefabName = prefab.name;
                string cloneName = prefabName + "(Clone)";
                if (prefabName.Contains("Microwave", StringComparison.Ordinal))
                {
                    ModLogger.Msg($"[RandomObjectPlacer] Skipping Microwave (handled by InteractablePatches)");
                    continue;
                }

                for (int i = 0; i < allObjects.Length; i++)
                {
                    var obj = allObjects[i];
                    string objectName = objectNames[i];
                    if (objectName == null) continue;

                    // Exact name, or children like "Tree0Forest2 (1)" get registered too. They
                    // already come with their parent.
                    if (objectName != cloneName) continue;

                    if (Managers.MatchContext.Current?.SpawnedObjects.TryGetObjectId(obj, out _) == true)
                        continue;

                    Managers.MatchContext.Current?.SpawnedObjects.RegisterHostObject(
                        obj,
                        objectName,
                        obj.transform.position,
                        obj.transform.rotation
                    );

                    registeredCount++;
                    ModLogger.Msg($"[RandomObjectPlacer] Registered: {objectName} at {obj.transform.position}");
                }
            }
        }
    }
}

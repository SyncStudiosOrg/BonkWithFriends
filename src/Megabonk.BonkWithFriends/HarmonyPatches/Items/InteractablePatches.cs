using HarmonyLib;

using System;
using Assets.Scripts.Inventory__Items__Pickups;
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
    public static class InteractablePatches
    {
        #region Spawn Control - Prefix Suppressors

        [HarmonyPrefix]
        [HarmonyPatch(typeof(SpawnInteractables), nameof(SpawnInteractables.SpawnChests))]
        public static bool SpawnChests_Prefix(SpawnInteractables __instance)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
            {
                Managers.MatchContext.Current?.SpawnedObjects.AddPrefab(__instance.chest);
                Managers.MatchContext.Current?.SpawnedObjects.AddPrefab(__instance.chestFree);
                ModLogger.Msg($"[InteractablePatches] Client suppressing Chest spawn");
                return false;
            }

            // More players share the chests, so raise the free chest chance. SpawnInteractables is
            // new every floor, so this doesn't stack.
            if (SteamNetworkManager.Mode == SteamNetworkMode.Server && Preferences.PlayerCountBalance.Value)
            {
                __instance.chanceForFreeChest *= Managers.GameBalance.FreeChestRateMultiplier();
            }

            return ShouldAllowSpawn("Chests");
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(SpawnInteractables), nameof(SpawnInteractables.SpawnRails))]
        public static bool SpawnRails_Prefix(SpawnInteractables __instance)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
            {
                if (__instance.rails != null)
                {
                    foreach (var rail in __instance.rails)
                    {
                        if (rail) Managers.MatchContext.Current?.SpawnedObjects.AddPrefab(rail);
                    }
                }

                ModLogger.Msg($"[InteractablePatches] Client suppressing Rails spawn");
                return false;
            }

            return ShouldAllowSpawn("Rails");
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(SpawnInteractables), nameof(SpawnInteractables.SpawnShrines))]
        private static bool SpawnShrines_Prefix()
        {
            return ShouldAllowSpawn("Shrines");
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(SpawnInteractables), nameof(SpawnInteractables.SpawnShit))]
        private static bool SpawnPots_Prefix()
        {
            return ShouldAllowSpawn("Pots");
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(SpawnInteractables), nameof(SpawnInteractables.SpawnOther))]
        private static bool SpawnOther_Prefix()
        {
            return ShouldAllowSpawn("Other");
        }

        private static bool ShouldAllowSpawn(string spawnType)
        {
            if (SteamNetworkLobbyManager.State != SteamNetworkLobbyState.Joined)
                return true;

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                ModLogger.Msg($"[InteractablePatches] Host spawning {spawnType}");
                return true;
            }

            return false;
        }

        #endregion

        #region Spawn Capture - Scene Search

        [HarmonyPostfix]
        [HarmonyPatch(typeof(SpawnInteractables), nameof(SpawnInteractables.SpawnChests))]
        private static void SpawnChests_Postfix(SpawnInteractables __instance)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server) return;

            var chests = UnityEngine.Object.FindObjectsOfType<InteractableChest>();
            foreach (var chest in chests)
            {
                var go = chest.gameObject;

                if (Managers.MatchContext.Current?.SpawnedObjects.TryGetObjectId(go, out _) == true)
                    continue;

                Managers.MatchContext.Current?.SpawnedObjects.RegisterHostObject(
                    go,
                    go.name,
                    go.transform.position,
                    go.transform.rotation
                );
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(SpawnInteractables), nameof(SpawnInteractables.SpawnShrines))]
        private static void SpawnShrines_Postfix(SpawnInteractables __instance)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server) return;

            RegisterAllShrines();
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(SpawnInteractables), nameof(SpawnInteractables.SpawnRails))]
        private static void SpawnRails_Postfix(SpawnInteractables __instance)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server) return;
            if (__instance.rails == null) return;

            // Only the host places rails. Find them by prefab name, like RegisterAllShrines.
            var allObjects = UnityEngine.Object.FindObjectsOfType<GameObject>();
            int registeredCount = 0;

            foreach (var spawnedObject in allObjects)
            {
                if (Managers.MatchContext.Current?.SpawnedObjects.TryGetObjectId(spawnedObject, out _) == true)
                    continue;

                foreach (var railPrefab in __instance.rails)
                {
                    if (railPrefab == null) continue;

                    if (spawnedObject.name.StartsWith(railPrefab.name))
                    {
                        Managers.MatchContext.Current?.SpawnedObjects.RegisterHostObject(
                            spawnedObject,
                            spawnedObject.name,
                            spawnedObject.transform.position,
                            spawnedObject.transform.rotation
                        );

                        registeredCount++;
                        break;
                    }
                }
            }

            ModLogger.Msg($"[InteractablePatches] Registered {registeredCount} rails");
        }

        private static void RegisterAllShrines()
        {
            var currentMap = MapController.currentMap;

            var mapShrinePrefabs = new System.Collections.Generic.List<GameObject>();
            foreach (var prefab in currentMap.shrines)
            {
                if (prefab == null) continue;

                // ShadyGuy and Microwave register themselves once Start() has set their rarity.
                if (prefab.GetComponentInChildren<InteractableShadyGuy>() != null) continue;
                if (prefab.GetComponentInChildren<InteractableMicrowave>() != null) continue;

                mapShrinePrefabs.Add(prefab);
            }

            ModLogger.Msg($"[InteractablePatches] Found {mapShrinePrefabs.Count} shrine prefabs in current map");

            var allObjects = UnityEngine.Object.FindObjectsOfType<GameObject>();
            int registeredCount = 0;

            foreach (var spawnedObject in allObjects)
            {
                if (Managers.MatchContext.Current?.SpawnedObjects.TryGetObjectId(spawnedObject, out _) == true)
                    continue;

                string objectName = spawnedObject.name;

                foreach (var shrinePrefab in mapShrinePrefabs)
                {
                    if (objectName.StartsWith(shrinePrefab.name, StringComparison.Ordinal))
                    {
                        Managers.MatchContext.Current?.SpawnedObjects.RegisterHostObject(
                            spawnedObject,
                            objectName,
                            spawnedObject.transform.position,
                            spawnedObject.transform.rotation
                        );

                        registeredCount++;
                        ModLogger.Msg($"[InteractablePatches] Registered shrine: {objectName} (matched prefab: {shrinePrefab.name})");
                        break;
                    }
                }
            }

            ModLogger.Msg($"[InteractablePatches] Registered {registeredCount} shrines total");
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(SpawnInteractables), nameof(SpawnInteractables.SpawnShit))]
        private static void SpawnPots_Postfix(SpawnInteractables __instance)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server) return;

            // Pots are part of the map. We track them but don't respawn them on clients.
            var pots = UnityEngine.Object.FindObjectsOfType<InteractablePot>();
            foreach (var pot in pots)
            {
                var go = pot.gameObject;

                if (Managers.MatchContext.Current?.SpawnedObjects.TryGetObjectId(go, out _) == true)
                    continue;

                Managers.MatchContext.Current?.SpawnedObjects.RegisterHostObject(
                    go,
                    go.name,
                    go.transform.position,
                    go.transform.rotation
                );
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(SpawnInteractables), nameof(SpawnInteractables.SpawnOther))]
        private static void SpawnOther_Postfix(SpawnInteractables __instance)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server) return;

            var portals = UnityEngine.Object.FindObjectsOfType<InteractablePortal>();
            foreach (var portal in portals)
            {
                var go = portal.gameObject;

                if (Managers.MatchContext.Current?.SpawnedObjects.TryGetObjectId(go, out _) == true)
                    continue;

                Managers.MatchContext.Current?.SpawnedObjects.RegisterHostObject(
                    go,
                    go.name,
                    go.transform.position,
                    go.transform.rotation
                );
            }
        }

        #endregion

        #region Deferred Registration - ShadyGuy & Microwave

        // SubType is (int)rarity + 1, because 0 means no data and Common is 0.
        // SpawnedObjectManager.ApplySubTypeData decodes it.

        [HarmonyPostfix]
        [HarmonyPatch(typeof(InteractableShadyGuy), nameof(InteractableShadyGuy.Start))]
        private static void InteractableShadyGuy_Start_Postfix(InteractableShadyGuy __instance)
        {
            NetworkRarityState.EndClientBracket(__instance.Pointer);

            if (SteamNetworkManager.Mode != SteamNetworkMode.Server) return;

            var go = __instance.gameObject;
            var transform = go.transform;
            EItemRarity rarity = __instance.rarity;

            ModLogger.Msg($"[InteractablePatches] ShadyGuy Start complete (rarity: {rarity}), registering...");

            Managers.MatchContext.Current?.SpawnedObjects.RegisterHostObject(
                go,
                go.name,
                transform.position,
                transform.rotation,
                (int)rarity + 1
            );
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(InteractableMicrowave), nameof(InteractableMicrowave.Start))]
        private static void InteractableMicrowave_Start_Postfix(InteractableMicrowave __instance)
        {
            NetworkRarityState.EndClientBracket(__instance.Pointer);

            if (SteamNetworkManager.Mode != SteamNetworkMode.Server) return;

            var go = __instance.gameObject;
            var transform = go.transform;
            EItemRarity rarity = __instance.rarity;

            ModLogger.Msg($"[InteractablePatches] Microwave Start complete (rarity: {rarity}), registering...");

            Managers.MatchContext.Current?.SpawnedObjects.RegisterHostObject(
                go,
                go.name,
                transform.position,
                transform.rotation,
                (int)rarity + 1
            );
        }

        #endregion

        #region Client Rarity Override - ShadyGuy & Microwave

        // Start() rolls the rarity again and overwrites the host's (IDA), so clients would see the
        // wrong material and shop items. Make the roll return the host's value during Start().

        [HarmonyPrefix]
        [HarmonyPatch(typeof(InteractableShadyGuy), nameof(InteractableShadyGuy.Start))]
        private static void InteractableShadyGuy_Start_Prefix(InteractableShadyGuy __instance)
        {
            NetworkRarityState.BeginClientBracket(__instance.Pointer);
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(InteractableMicrowave), nameof(InteractableMicrowave.Start))]
        private static void InteractableMicrowave_Start_Prefix(InteractableMicrowave __instance)
        {
            NetworkRarityState.BeginClientBracket(__instance.Pointer);
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(Rarity), nameof(Rarity.GetShadyGuyRarity))]
        private static void GetShadyGuyRarity_Postfix(ref EItemRarity __result)
        {
            if (NetworkRarityState.TryGetActiveOverride(out var rarity))
                __result = rarity;
        }

        #endregion
    }

    // Holds the host's rarity for each ShadyGuy/Microwave from spawn until its Start() runs.
    // Cleared by MatchContext on floor change and match end.
    internal static class NetworkRarityState
    {
        private static readonly System.Collections.Generic.Dictionary<System.IntPtr, EItemRarity> _pending = new();
        private static bool _bracketActive;
        private static EItemRarity _bracketRarity;

        internal static void SetPending(System.IntPtr instancePointer, EItemRarity rarity)
        {
            _pending[instancePointer] = rarity;
        }

        internal static void BeginClientBracket(System.IntPtr instancePointer)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
                return;

            if (_pending.TryGetValue(instancePointer, out var rarity))
            {
                _bracketActive = true;
                _bracketRarity = rarity;
            }
        }

        internal static void EndClientBracket(System.IntPtr instancePointer)
        {
            _bracketActive = false;
            _pending.Remove(instancePointer);
        }

        internal static bool TryGetActiveOverride(out EItemRarity rarity)
        {
            rarity = _bracketRarity;
            return _bracketActive;
        }

        internal static void Clear()
        {
            _pending.Clear();
            _bracketActive = false;
        }
    }
}

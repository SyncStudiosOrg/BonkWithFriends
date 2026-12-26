using HarmonyLib;
using Assets.Scripts.Managers;
using Megabonk.BonkWithFriends.Networking.Steam;
using UnityEngine;

namespace Megabonk.BonkWithFriends.HarmonyPatches.MapGeneration
{
    [HarmonyPatch]
    internal static class RsgControllerPatches
    {
        // Well above the normal ids and below the boss portal flag (1 << 30).
        private const int CryptIdBase = 1 << 28;

        // Keeps counting across all crypts on a floor. Both sides generate them in the same seeded
        // order, so the ids match. Reset per floor.
        private static int _nextCryptIndex;

        internal static void Reset() => _nextCryptIndex = 0;

        [HarmonyPostfix]
        [HarmonyPatch(typeof(RsgController._GenerateMap_d__41), nameof(RsgController._GenerateMap_d__41.MoveNext))]
        private static void GenerateMap_MoveNext_Postfix(RsgController._GenerateMap_d__41 __instance, bool __result)
        {
            // Only once the coroutine is done.
            if (__result)
                return;

            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return;

            var controller = __instance.__4__this;
            if (controller == null)
                return;

            var spawnedObjects = Managers.MatchContext.Current?.SpawnedObjects;
            if (spawnedObjects == null)
                return;

            int registered = 0;

            if (controller.allPieces != null)
            {
                foreach (var piece in controller.allPieces)
                {
                    var children = piece?.children;
                    if (children == null)
                        continue;

                    foreach (var child in children.GetComponentsInChildren<Transform>(true))
                    {
                        if (child == null)
                            continue;

                        string name = child.name;
                        if (!name.StartsWith("Pot") && !name.StartsWith("ChestFreeCrypt"))
                            continue;

                        spawnedObjects.RegisterSharedObject(CryptIdBase + _nextCryptIndex++, child.gameObject);
                        registered++;
                    }
                }
            }

            if (controller.rsgEnd != null)
            {
                spawnedObjects.RegisterSharedObject(CryptIdBase + _nextCryptIndex++, controller.rsgEnd.gameObject);
                registered++;
            }

            ModLogger.Msg($"[RsgControllerPatches] Registered {registered} crypt objects under shared ids");
        }
    }
}

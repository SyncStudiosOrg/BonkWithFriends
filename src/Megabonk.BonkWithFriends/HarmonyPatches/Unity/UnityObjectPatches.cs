using System;
using HarmonyLib;

using Assets.Scripts._Data.MapsAndStages;
using Assets.Scripts.Game.MapGeneration;
using Assets.Scripts.Managers;
using Megabonk.BonkWithFriends.Managers.Enemies;
using Megabonk.BonkWithFriends.Managers.World;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Steam;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Unity
{
    // Hooks Object.Instantiate and Destroy to sync boss spawners on ProceduralMesh maps, quest
    // objects, desert graves and destroyed final boss orbs.
    //
    // Chests are in SpawnedObjectManager / InteractablePatches, orb spawns in
    // FinalFightControllerPatches.
    [HarmonyPatch(typeof(Object))]
    internal static class UnityObjectPatches
    {
        private static int _worldReplayDepth;

        internal static WorldReplayScope BeginWorldReplay()
        {
            _worldReplayDepth++;
            return new WorldReplayScope();
        }

        // A struct so it doesn't allocate. Always use it with `using`.
        internal struct WorldReplayScope : System.IDisposable
        {
            private bool _disposed;
            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                _worldReplayDepth--;
            }
        }

        // Clients don't create boss spawners on ProceduralMesh maps. The host sends them in
        // SpawnedObjectBatch.
        [HarmonyPrefix]
        [HarmonyPatch(nameof(Object.Instantiate), new[] { typeof(Object), typeof(Vector3), typeof(Quaternion) })]
        private static bool Instantiate_Prefix(Object original)
        {
            // Our own replay uses this overload too. Only block map generation.
            if (_worldReplayDepth > 0)
                return true;

            if (SteamNetworkLobbyManager.State != SteamNetworkLobbyState.Joined)
                return true;

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
                return true;

            // "BossSpawner" is the normal stage one, "BossPortalFinal" the last stage's
            // (InteractableBossSpawnerFinal). GenerateMap puts both at a random spot, so clients
            // skip theirs and use the host's.
            if (original == null)
                return true;

            // .name allocates a new string every time, and Instantiate runs for every enemy,
            // projectile and pickup. Read it once.
            var name = original.name;
            if (name.Contains("BossSpawner", StringComparison.Ordinal)
                || name.StartsWith("BossPortalFinal", StringComparison.Ordinal))
            {
                ModLogger.Msg($"[UnityObjectPatches] Client suppressing {name} spawn");
                return false;
            }

            return true;
        }

        // Host: registers quest objects, desert graves and ProceduralMesh boss spawners for the
        // next BroadcastPendingSpawns.
        [HarmonyPostfix]
        [HarmonyPatch(nameof(Object.Instantiate), new[] { typeof(Object), typeof(Vector3), typeof(Quaternion) })]
        private static void Instantiate_Postfix(Object __result, Object original)
        {
            if (SteamNetworkLobbyManager.State != SteamNetworkLobbyState.Joined)
                return;

            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return;

            if (__result == null || original == null)
                return;

            var originalGo = original.TryCast<GameObject>();
            var resultGo = __result.TryCast<GameObject>();

            if (originalGo == null || resultGo == null)
                return;

            var effectManager = EffectManager.Instance;
            HandleQuestObjectsSpawned(originalGo, resultGo, effectManager);
            HandleBossSpawnerOnProceduralMap(originalGo, resultGo);
            HandleDesertGraves(originalGo, resultGo, effectManager);
        }

        // Same native object? Works on destroyed wrappers too, and skips the native check Unity's
        // == does.
        private static bool SameNativeObject(GameObject a, GameObject b) =>
            b is not null && a.Pointer == b.Pointer;

        private static void HandleBossSpawnerOnProceduralMap(GameObject originalGo, GameObject resultGo)
        {
            if (MapController.runConfig?.mapData?.mapType != EMapType.ProceduralMesh)
                return;

            // Same two names as above. The final one must be registered too, or only the player
            // using it reaches the boss stage.
            var resultName = resultGo.name;
            if (!resultName.StartsWith("BossSpawner", StringComparison.Ordinal)
                && !resultName.StartsWith("BossPortalFinal", StringComparison.Ordinal))
                return;

            if (Managers.MatchContext.Current?.SpawnedObjects.TryGetObjectId(resultGo, out _) == true)
                return;

            var originalName = originalGo.name;
            Managers.MatchContext.Current?.SpawnedObjects.RegisterHostObject(
                resultGo,
                originalName,
                resultGo.transform.position,
                resultGo.transform.rotation
            );

            ModLogger.Msg($"[UnityObjectPatches] Registered BossSpawner: {originalName}");
        }

        private static void HandleQuestObjectsSpawned(GameObject originalGo, GameObject resultGo, EffectManager em)
        {
            if (em == null)
                return;

            // Unity's != does a native check every time, and this runs for every spawned
            // GameObject.
            if (!SameNativeObject(originalGo, em.bananaQuest) &&
                !SameNativeObject(originalGo, em.banditQuest) &&
                !SameNativeObject(originalGo, em.boomboxQuest) &&
                !SameNativeObject(originalGo, em.bushQuest) &&
                !SameNativeObject(originalGo, em.katanaQuest) &&
                !SameNativeObject(originalGo, em.luckTomeQuest) &&
                !SameNativeObject(originalGo, em.shotgunQuest) &&
                !SameNativeObject(originalGo, em.presentQuest) &&
                !SameNativeObject(originalGo, em.frogQuest1) &&
                !SameNativeObject(originalGo, em.frogQuest2) &&
                !SameNativeObject(originalGo, em.frogQuest3))
            {
                return;
            }

            if (Managers.MatchContext.Current?.SpawnedObjects.TryGetObjectId(resultGo, out _) == true)
                return;

            var originalName = originalGo.name;
            Managers.MatchContext.Current?.SpawnedObjects.RegisterHostObject(
                resultGo,
                originalName,
                resultGo.transform.position,
                resultGo.transform.rotation
            );

            ModLogger.Msg($"[UnityObjectPatches] Registered quest object: {originalName}");
        }

        private static void HandleDesertGraves(GameObject originalGo, GameObject resultGo, EffectManager effectManager)
        {
            if (effectManager == null)
                return;

            if (Managers.MatchContext.Current?.SpawnedObjects.CanSendNetworkMessages != true)
                return;

            // A plain loop, because List.Contains can call Unity's == for each entry.
            var graves = effectManager.desertGraves;
            bool isGrave = false;
            for (int i = 0; i < graves.Count; i++)
            {
                if (SameNativeObject(originalGo, graves[i]))
                {
                    isGrave = true;
                    break;
                }
            }
            if (!isGrave)
                return;

            if (Managers.MatchContext.Current?.SpawnedObjects.TryGetObjectId(resultGo, out _) == true)
                return;

            var originalName = originalGo.name;
            Managers.MatchContext.Current?.SpawnedObjects.RegisterHostObject(
                resultGo,
                originalName,
                resultGo.transform.position,
                resultGo.transform.rotation
            );

            ModLogger.Msg($"[UnityObjectPatches] Registered desert grave: {originalName}");
        }

        // Removes destroyed final boss orbs from FinalBossOrbs, and the host tells the clients.
        // FinalBossSystem.HandleOrbDestroyed calls RemoveOrb again afterwards, which does nothing.
        [HarmonyPrefix]
        [HarmonyPatch(nameof(Object.Destroy), new[] { typeof(Object) })]
        private static void Destroy_Prefix(Object obj)
        {
            if (SteamNetworkLobbyManager.State != SteamNetworkLobbyState.Joined)
                return;

            if (obj == null)
                return;

            var go = obj.TryCast<GameObject>();
            if (go == null)
                return;

            if (Managers.MatchContext.Current?.FinalBossOrbs.ContainsOrb(go) != true)
                return;

            var orbKey = Managers.MatchContext.Current?.FinalBossOrbs.RemoveOrb(go);

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server && orbKey.HasValue)
            {
                var msg = new FinalBossOrbDestroyedMessage
                {
                    OrbId = (uint)orbKey.Value
                };

                SteamNetworkServer.Instance?.BroadcastMessage(msg);
                ModLogger.Msg($"[UnityObjectPatches] Broadcast orb destroyed (ID: {orbKey.Value})");
            }
        }
    }
}

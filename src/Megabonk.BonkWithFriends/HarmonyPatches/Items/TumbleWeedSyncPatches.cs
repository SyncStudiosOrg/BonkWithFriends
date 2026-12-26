using System;
using System.Collections.Generic;
using HarmonyLib;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Steam;
using UnityEngine;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Items
{
    [HarmonyPatch]
    internal static class TumbleWeedSyncPatches
    {
        private const float StateSendInterval = 0.25f;

        // Host: next time each tumbleweed may send its state, by object id.
        private static readonly Dictionary<int, float> _nextStateSend = new();

        internal static void ClearState()
        {
            _nextStateSend.Clear();
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(EffectManager), nameof(EffectManager.SpawnTumbleWeeds))]
        private static bool SpawnTumbleWeeds_Prefix()
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
                return true;

            // Register the prefab so clients can spawn it from the host's batches.
            var prefab = EffectManager.Instance?.tumbleweed;
            if (prefab)
                Managers.MatchContext.Current?.SpawnedObjects.AddPrefab(prefab);

            return false;
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(InteractableTumbleWeed), nameof(InteractableTumbleWeed.OnEnable))]
        private static void OnEnable_Postfix(InteractableTumbleWeed __instance)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return;

            var go = __instance.gameObject;
            var transform = go.transform;

            Managers.MatchContext.Current?.SpawnedObjects.RegisterHostObjectAndBroadcast(
                go,
                go.name,
                transform.position,
                transform.rotation
            );
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(InteractableTumbleWeed), nameof(InteractableTumbleWeed.FixedUpdate))]
        private static bool FixedUpdate_Prefix()
        {
            return SteamNetworkManager.Mode != SteamNetworkMode.Client;
        }

        // Host: sends position and velocity now and then so clients see the tumbleweed where the
        // host has it. The XP drops at the host's position.
        [HarmonyPostfix]
        [HarmonyPatch(typeof(InteractableTumbleWeed), nameof(InteractableTumbleWeed.FixedUpdate))]
        private static void FixedUpdate_Postfix(InteractableTumbleWeed __instance)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return;

            var spawnedObjects = Managers.MatchContext.Current?.SpawnedObjects;
            if (spawnedObjects == null)
                return;

            if (!spawnedObjects.TryGetObjectId(__instance.gameObject, out int id))
                return;

            float now = Time.time;
            if (_nextStateSend.TryGetValue(id, out float next) && now < next)
                return;
            _nextStateSend[id] = now + StateSendInterval;

            var rb = __instance.rb;
            SteamNetworkServer.Instance?.BroadcastMessage(new TumbleWeedStateMessage
            {
                ObjectId = id,
                Position = __instance.transform.position,
                Velocity = rb != null ? rb.velocity : Vector3.zero
            });
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(InteractableTumbleWeed), nameof(InteractableTumbleWeed.Despawn))]
        private static bool Despawn_Prefix()
        {
            // Clients only remove it when the host says so (SpawnedObjectDespawnedMessage).
            return SteamNetworkManager.Mode != SteamNetworkMode.Client;
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(InteractableTumbleWeed), nameof(InteractableTumbleWeed.Despawn))]
        private static void Despawn_Postfix(InteractableTumbleWeed __instance)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return;

            var spawnedObjects = Managers.MatchContext.Current?.SpawnedObjects;
            if (spawnedObjects == null)
                return;

            if (spawnedObjects.TryGetObjectId(__instance.gameObject, out int id))
                _nextStateSend.Remove(id);

            spawnedObjects.DespawnHostObject(__instance.gameObject);
        }
    }
}

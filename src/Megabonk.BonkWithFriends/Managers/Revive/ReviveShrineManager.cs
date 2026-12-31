using System;
using System.Collections.Generic;
using Assets.Scripts.Managers;
using Megabonk.BonkWithFriends.Components;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Steam;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Managers.Revive
{
    public class ReviveShrineManager : IDisposable
    {
        private readonly Dictionary<ulong, ReviveShrine> _activeShrines = new();

        public void OnPlayerDied(ulong steamId, string playerName, Vector3 deathPosition)
        {
            if (CoopChallenges.IsActive(CoopChallenge.NoRevives))
                return;

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                SteamNetworkServer.Instance?.BroadcastMessage(new ReviveShrineSpawnMessage
                {
                    DeadPlayerSteamId = steamId,
                    DeadPlayerName = playerName,
                    SpawnPosition = deathPosition
                });

                SpawnShrine(steamId, playerName, deathPosition);
            }
            else if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
            {
                ModLogger.Msg(
                    $"[ReviveShrineManager] Reported death of {playerName} to host");
            }
        }

        // Runs on every client when ReviveShrineSpawnMessage arrives.
        public void SpawnShrine(ulong deadPlayerSteamId, string deadPlayerName, Vector3 position)
        {
            if (_activeShrines.ContainsKey(deadPlayerSteamId))
            {
                ModLogger.Warning(
                    $"[ReviveShrineManager] Shrine already exists for player {deadPlayerSteamId}");
                return;
            }

            Vector3 spawnPosition = FindGroundPosition(position);

            var shrineObject = new GameObject($"ReviveShrine_{deadPlayerSteamId}");
            shrineObject.transform.position = spawnPosition;

            var shrine = shrineObject.AddComponent<ReviveShrine>();
            shrine.Initialize(deadPlayerSteamId, deadPlayerName);

            _activeShrines[deadPlayerSteamId] = shrine;

            ModLogger.Msg(
                $"[ReviveShrineManager] Spawned shrine for {deadPlayerName} at {spawnPosition} (original: {position})");
        }

        internal const float GroundSearchDistance = 1000f;

        // Ground below origin. Only checks the game's ground layers, so enemies, pickups and
        // triggers don't count as floor.
        internal static bool TryFindGround(Vector3 origin, float distance, out Vector3 ground)
        {
            var gameManager = GameManager.Instance;
            int mask = gameManager ? gameManager.whatIsGround.value : Physics.DefaultRaycastLayers;
            if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, distance, mask, QueryTriggerInteraction.Ignore))
            {
                ground = hit.point;
                return true;
            }

            ground = default;
            return false;
        }

        private Vector3 FindGroundPosition(Vector3 position)
        {
            // Start a bit higher, in case the corpse lies right on the floor.
            if (TryFindGround(position + Vector3.up * 0.5f, GroundSearchDistance, out var ground))
                return ground + Vector3.up * 0.5f;

            ModLogger.Warning(
                $"[ReviveShrineManager] Could not find ground at {position}, using original position");
            return position;
        }

        public ReviveShrine GetShrine(ulong deadPlayerSteamId)
        {
            _activeShrines.TryGetValue(deadPlayerSteamId, out var shrine);
            return shrine;
        }

        public void RemoveShrine(ulong deadPlayerSteamId, ReviveShrine shrine)
        {
            if (_activeShrines.TryGetValue(deadPlayerSteamId, out var tracked) && tracked == shrine)
            {
                _activeShrines.Remove(deadPlayerSteamId);
                ModLogger.Msg(
                    $"[ReviveShrineManager] Removed shrine for player {deadPlayerSteamId}");
            }
        }

        public void RemoveForPlayer(ulong deadPlayerSteamId)
        {
            if (!_activeShrines.TryGetValue(deadPlayerSteamId, out var shrine))
                return;

            _activeShrines.Remove(deadPlayerSteamId);
            if (shrine != null && shrine.gameObject != null)
                UnityEngine.Object.Destroy(shrine.gameObject);
        }

        public void Dispose()
        {
            foreach (var shrine in _activeShrines.Values)
            {
                if (shrine != null && shrine.gameObject != null)
                {
                    UnityEngine.Object.Destroy(shrine.gameObject);
                }
            }

            _activeShrines.Clear();

            ModLogger.Msg("[ReviveShrineManager] Cleared all shrines");
        }

        public int ActiveShrineCount => _activeShrines.Count;
    }
}

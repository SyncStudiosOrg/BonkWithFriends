using System;
using System.Collections.Generic;
using System.Diagnostics;
using Assets.Scripts.Actors.Enemies;
using Megabonk.BonkWithFriends.Managers.Player;
using Steamworks;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Managers.Enemies
{
    // Finds the nearest player for each enemy. Close enemies update more often, and the result is
    // cached so movement only does a lookup. There are only a few players (MaxPlayers, 4 by
    // default), so a plain loop beats a spatial grid. Updates are spread over frames.
    public class SmartSpatialTargeting : IDisposable
    {
        #region Configuration

        private const float TIER_1_DISTANCE = 15f;  // close combat
        private const float TIER_2_DISTANCE = 40f;  // medium range

        // In seconds. Bigger means fewer updates.
        private const float TIER_1_UPDATE_INTERVAL = 0.33f;
        private const float TIER_2_UPDATE_INTERVAL = 1.0f;
        private const float TIER_3_UPDATE_INTERVAL = 3.0f;

        private const int TIER_1_ENEMY_CAP = 35;

        #endregion

        #region Data Structures

        // Tiers only decide how often we pick the nearest player. The position itself is fresh
        // every frame through PlayerIndex. CachedPosition is used when the player list has changed
        // since (PlayerVersion).
        private struct TargetInfo
        {
            public Vector3 CachedPosition;
            public int PlayerIndex;
            public int PlayerVersion;
            public float DistanceToTarget;
            public int CurrentTier;
        }

        private struct PlayerSpatialData
        {
            public Vector3 Position;
            public Transform Transform;
            public Rigidbody Rigidbody;
        }

        // Keeps the Enemy so the update loop doesn't have to look it up. Destroyed ones are dropped
        // by the null check.
        private struct BucketEntry
        {
            public uint Id;
            public Enemy Enemy;
        }

        #endregion

        #region State

        private readonly Dictionary<uint, TargetInfo> _enemyTargets = new();
        private readonly Dictionary<uint, (int Tier, int Index)> _bucketLocations = new();

        private readonly List<BucketEntry>[] _tierBuckets = new List<BucketEntry>[3]
        {
            new(256),
            new(512),
            new(512),
        };

        private readonly List<PlayerSpatialData> _allPlayers = new(16);
        private readonly List<Managers.Player.RemotePlayerManager.PlayerTarget> _tempPlayerTargets = new(16);

        // Goes up when the order of _allPlayers changes, which makes saved PlayerIndex values
        // invalid. Compares rigidbodies because Transform wrappers are new on every read.
        private readonly List<Rigidbody> _playerSlotBodies = new(16);
        private int _playerVersion;

        // Where each tier continues next frame, and how much work it still has. A few enemies per
        // frame keeps the frame time flat.
        private readonly int[] _tierCursors = new int[3];
        private readonly float[] _tierAccumulators = new float[3];

        #endregion

        #region Public API

        public void RegisterEnemy(Enemy enemy)
        {
            if (enemy == null || enemy.id == 0)
            {
                ModLogger.Warning("[SmartSpatial] Cannot register null enemy or enemy with ID 0");
                return;
            }

            if (_allPlayers.Count == 0)
            {
                RefreshPlayers();
            }

            if (_allPlayers.Count == 0)
            {
                ModLogger.Warning("[SmartSpatial] No players available for targeting");
                return;
            }

            int playerIndex = FindNearestPlayer(enemy.transform.position, out float distance);
            // Registered again, so take it out of its old list first.
            RemoveFromBucket(enemy.id);
            int tier = AdmitTier(GetTierForDistance(distance), distance);

            StoreTarget(enemy.id, playerIndex, distance, tier);

            AddToBucket(tier, new BucketEntry { Id = enemy.id, Enemy = enemy });

            #if HOST_METRICS
            ModLogger.Msg(
                $"[SmartSpatial] Enemy {enemy.id} → Tier {tier + 1} " +
                $"(checked {_allPlayers.Count} players, dist: {distance:F1})");
            #endif
        }

        public void UnregisterEnemy(uint enemyId)
        {
            RemoveFromBucket(enemyId);
            _enemyTargets.Remove(enemyId);
        }

        private void AddToBucket(int tier, BucketEntry entry)
        {
            var bucket = _tierBuckets[tier];
            _bucketLocations[entry.Id] = (tier, bucket.Count);
            bucket.Add(entry);
        }

        private void RemoveFromBucket(uint id)
        {
            if (_bucketLocations.TryGetValue(id, out var location))
                SwapRemoveAt(location.Tier, location.Index);
        }

        // If the close tier is full, an enemy only gets in by being closer than one already there.
        // That's at most 35 compares, and enemies don't bounce between tiers every frame.
        private int AdmitTier(int requestedTier, float distance)
        {
            var closeBucket = _tierBuckets[0];
            if (requestedTier != 0 || closeBucket.Count < TIER_1_ENEMY_CAP)
                return requestedTier;

            int furthestIndex = -1;
            float furthestDistance = distance;
            for (int i = 0; i < closeBucket.Count; i++)
            {
                float candidateDistance = _enemyTargets[closeBucket[i].Id].DistanceToTarget;
                if (candidateDistance > furthestDistance)
                {
                    furthestDistance = candidateDistance;
                    furthestIndex = i;
                }
            }

            if (furthestIndex < 0)
                return 1;

            var displaced = closeBucket[furthestIndex];
            SwapRemoveAt(0, furthestIndex);
            AddToBucket(1, displaced);
            var info = _enemyTargets[displaced.Id];
            info.CurrentTier = 1;
            _enemyTargets[displaced.Id] = info;
            return 0;
        }

        // Hot path, called from enemy movement.
        public bool TryGetTargetPosition(uint enemyId, out Vector3 position)
        {
            if (_enemyTargets.TryGetValue(enemyId, out var info))
            {
                position = info.PlayerVersion == _playerVersion
                    ? _allPlayers[info.PlayerIndex].Position
                    : info.CachedPosition;
                return true;
            }

            position = Vector3.zero;
            return false;
        }

        // Pick a new target right now, e.g. because the old one died.
        public void InvalidateTarget(uint enemyId)
        {
            if (!_enemyTargets.ContainsKey(enemyId)) return;

            var enemy = Managers.MatchContext.Current?.HostEnemies.GetTrackedEnemy(enemyId);
            if (enemy)
            {
                RefreshPlayers();
                RecalculateTarget(enemyId, enemy);
            }
        }

        private int _firstServiceTier;

        public void Update()
        {
            RefreshPlayers();
            if (_allPlayers.Count == 0) return;

            float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0f, 1f / 30f);
            long deadline = Stopwatch.GetTimestamp() + (long)(Stopwatch.Frequency * 0.001);
            // Start with a different tier each time, so a busy close tier can't block the others.
            for (int i = 0; i < 3; i++)
            {
                int tier = (_firstServiceTier + i) % 3;
                float interval = tier == 0 ? TIER_1_UPDATE_INTERVAL
                    : tier == 1 ? TIER_2_UPDATE_INTERVAL : TIER_3_UPDATE_INTERVAL;
                ProcessTierSlice(tier, interval, dt, deadline);
            }
            _firstServiceTier = (_firstServiceTier + 1) % 3;
        }

        public void Dispose()
        {
            _enemyTargets.Clear();
            _firstServiceTier = 0;
            _bucketLocations.Clear();
            _allPlayers.Clear();
            _playerSlotBodies.Clear();
            _playerVersion++;

            for (int i = 0; i < _tierBuckets.Length; i++)
                _tierBuckets[i].Clear();

            for (int i = 0; i < 3; i++)
            {
                _tierCursors[i] = 0;
                _tierAccumulators[i] = 0f;
            }

            #if HOST_METRICS
            ModLogger.Msg("[SmartSpatial] State cleared.");
            #endif
        }

        #endregion

        #region Internal Update Logic

        private void RefreshPlayers()
        {
            _allPlayers.Clear();
            _tempPlayerTargets.Clear();

            Managers.MatchContext.Current?.RemotePlayers.FillAllPlayerTargets(_tempPlayerTargets);

            foreach (var player in _tempPlayerTargets)
            {
                if (!player.Transform) continue;

                _allPlayers.Add(new PlayerSpatialData
                {
                    Position = player.Transform.position,
                    Transform = player.Transform,
                    Rigidbody = player.Rigidbody
                });
            }

            bool slotsChanged = _allPlayers.Count != _playerSlotBodies.Count;
            for (int i = 0; !slotsChanged && i < _allPlayers.Count; i++)
                slotsChanged = !ReferenceEquals(_allPlayers[i].Rigidbody, _playerSlotBodies[i]);
            if (slotsChanged)
            {
                _playerVersion++;
                _playerSlotBodies.Clear();
                foreach (var player in _allPlayers)
                    _playerSlotBodies.Add(player.Rigidbody);
            }
        }

        // Handles a few enemies of one tier, enough to get through all of them once per interval.
        private void ProcessTierSlice(int tier, float interval, float dt, long deadline)
        {
            var bucket = _tierBuckets[tier];
            int count = bucket.Count;
            if (count == 0)
            {
                _tierAccumulators[tier] = 0f;
                return;
            }

            // Carry over fractions, but never more than one small batch, so a slow frame doesn't
            // trigger a huge update.
            float owed = interval > 0f ? count * dt / interval : count;
            float acc = _tierAccumulators[tier] + owed;
            acc = Mathf.Min(acc, Mathf.Min(count, 64));

            int toProcess = (int)acc;
            _tierAccumulators[tier] = acc;
            if (toProcess <= 0) return;

            int processed = 0;
            while (processed < toProcess && bucket.Count > 0)
            {
                // Every tier gets at least one, even if another used up the time.
                if (processed > 0 && Stopwatch.GetTimestamp() >= deadline) break;
                _tierAccumulators[tier] -= 1f;
                if (_tierCursors[tier] >= bucket.Count) _tierCursors[tier] = 0;
                int c = _tierCursors[tier];

                var entry = bucket[c];
                var enemy = entry.Enemy;

                if (!enemy)
                {
                    // Dead enemy. The last one moves into its place, so check this index again.
                    SwapRemoveAt(tier, c);
                    _enemyTargets.Remove(entry.Id);
                    processed++;
                    continue;
                }

                int playerIndex = FindNearestPlayer(enemy.transform.position, out float distance);
                int newTier = GetTierForDistance(distance);
                if (newTier != tier)
                    newTier = AdmitTier(newTier, distance);

                StoreTarget(entry.Id, playerIndex, distance, newTier);

                if (newTier != tier)
                {
                    SwapRemoveAt(tier, c);
                    AddToBucket(newTier, entry);
                }
                else
                {
                    _tierCursors[tier] = c + 1 < bucket.Count ? c + 1 : 0;
                }

                processed++;
            }
        }

        private void SwapRemoveAt(int tier, int index)
        {
            var bucket = _tierBuckets[tier];
            uint removedId = bucket[index].Id;
            int last = bucket.Count - 1;
            if (index != last)
            {
                bucket[index] = bucket[last];
                _bucketLocations[bucket[index].Id] = (tier, index);
            }
            bucket.RemoveAt(last);
            _bucketLocations.Remove(removedId);
            // Removing from outside the loop can move an unvisited enemy behind the current
            // position.
            if (index < _tierCursors[tier])
                _tierCursors[tier] = index;
            if (_tierCursors[tier] >= bucket.Count)
                _tierCursors[tier] = 0;
        }

        private int RecalculateTarget(uint enemyId, Enemy enemy)
        {
            if (_allPlayers.Count == 0)
                return _bucketLocations[enemyId].Tier;

            int playerIndex = FindNearestPlayer(enemy.transform.position, out float distance);
            int newTier = GetTierForDistance(distance);
            var location = _bucketLocations[enemyId];
            if (newTier != location.Tier)
            {
                newTier = AdmitTier(newTier, distance);
                if (newTier != location.Tier)
                {
                    var entry = _tierBuckets[location.Tier][location.Index];
                    SwapRemoveAt(location.Tier, location.Index);
                    AddToBucket(newTier, entry);
                }
            }

            StoreTarget(enemyId, playerIndex, distance, newTier);

            return newTier;
        }

        private void StoreTarget(uint enemyId, int playerIndex, float distance, int tier)
        {
            _enemyTargets[enemyId] = new TargetInfo
            {
                CachedPosition = _allPlayers[playerIndex].Position,
                PlayerIndex = playerIndex,
                PlayerVersion = _playerVersion,
                DistanceToTarget = distance,
                CurrentTier = tier
            };
        }

        // Squared distance to the nearest living player, from this frame's positions. Returns 0
        // without players, so callers use full detail. Dead players don't count, they're spectating
        // a living one.
        internal float NearestPlayerDistanceSq(in Vector3 position)
        {
            int count = _allPlayers.Count;
            if (count == 0) return 0f;

            float minDistSq = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                Vector3 player = _allPlayers[i].Position;
                float dx = position.x - player.x;
                float dy = position.y - player.y;
                float dz = position.z - player.z;
                float distSq = dx * dx + dy * dy + dz * dz;
                if (distSq < minDistSq) minDistSq = distSq;
            }
            return minDistSq;
        }

        private int FindNearestPlayer(in Vector3 position, out float distance)
        {
            float minDistSq = float.MaxValue;
            int closestIndex = 0;
            for (int i = 0; i < _allPlayers.Count; i++)
            {
                float distSq = (position - _allPlayers[i].Position).sqrMagnitude;
                if (distSq < minDistSq)
                {
                    minDistSq = distSq;
                    closestIndex = i;
                }
            }

            distance = Mathf.Sqrt(minDistSq);
            return closestIndex;
        }

        private int GetTierForDistance(float distance)
        {
            if (distance < TIER_1_DISTANCE) return 0;
            if (distance < TIER_2_DISTANCE) return 1;
            return 2;
        }

        #endregion
    }
}

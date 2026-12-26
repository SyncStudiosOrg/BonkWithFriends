//#define HOST_METRICS // Comment this out to disable logging overhead

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Assets.Scripts.Actors.Enemies;
using Assets.Scripts.Managers;
using Megabonk.BonkWithFriends.HarmonyPatches.Enemies;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Networking.Steam;
using Megabonk.BonkWithFriends.Net;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Megabonk.BonkWithFriends.Managers.Enemies
{
    public class HostEnemyManager : IDisposable
    {
#if HOST_METRICS
        private float _nextLogTime;
        private int _metricCheckedCount;
        private int _metricSentCount;
        private int _metricBatchesSent;
        private int _metricBytesSent;
#endif

        // Keyed by the game's Enemy.id. Ids only go up during a match, so use a dictionary. An
        // array would run out late in a run and leave clients with frozen enemies they can't
        // damage.
        private sealed class TrackedEnemy
        {
            public uint Id;
            public Enemy Enemy;
            public Transform Transform;
            // Linked in a circle, so removing one never skips another or needs a search.
            public TrackedEnemy Next;
            public TrackedEnemy Previous;
            public EnemySendPolicy.SentState? LastSent;
            // Bosses are visible from far away, so they always get full precision.
            public bool FullDetail;
        }

        private readonly Dictionary<uint, TrackedEnemy> _tracked = new(512);
        private readonly HashSet<uint> _activeEnemyIds = new();

        private float _lastStatBatchTime;
        private const float STAT_BATCH_INTERVAL = 0.05f;

        private TrackedEnemy _movementCursor;
        private TrackedEnemy _retargetCursor;
        private float _lastMovementTickTime;
        private double _movementSampleCredit;
        private const float MOVEMENT_BATCH_INTERVAL = 0.1f;

        private int _statPhase = 0;
        private const int NUM_BATCH_PHASES = 10;

        private readonly EnemyStateBatchMessage _movementBatchMsg = new() { States = new(256) };

        public void RegisterHostEnemy(Enemy enemy)
        {
            if (enemy == null) return;
            uint id = enemy.id;
            if (id == 0) return;

            if (!_tracked.TryGetValue(id, out var tracked))
            {
                tracked = new TrackedEnemy { Id = id };
                _tracked[id] = tracked;
                _activeEnemyIds.Add(id);
                if (_movementCursor == null)
                {
                    tracked.Next = tracked.Previous = tracked;
                    _movementCursor = tracked;
                    _retargetCursor = tracked;
                    _lastMovementTickTime = Time.unscaledTime;
                    _movementSampleCredit = 0;
                }
                else
                {
                    tracked.Next = _movementCursor;
                    tracked.Previous = _movementCursor.Previous;
                    tracked.Previous.Next = tracked;
                    _movementCursor.Previous = tracked;
                }
            }

            tracked.Enemy = enemy;
            tracked.Transform = enemy.transform;
            tracked.LastSent = null;
            EEnemyFlag flag = enemy.enemyFlag;
            tracked.FullDetail = flag == EEnemyFlag.Boss || flag == EEnemyFlag.StageBoss
                || flag == EEnemyFlag.FinalBoss || flag == EEnemyFlag.SummonerMiniboss
                || flag == EEnemyFlag.AnyBoss;
        }

        public void UnregisterHostEnemy(uint id, bool _clientKilled)
        {
            Networking.Handlers.EnemyDamageReplication.Forget(id);
            // Nothing else clears these on the host, so they would pile up over a floor.
            EnemyTargetTracker.ClearEnemy(id);
            if (_tracked.Remove(id, out var tracked))
            {
                _activeEnemyIds.Remove(id);
                if (tracked.Next == tracked)
                {
                    _movementCursor = null;
                    _retargetCursor = null;
                    _movementSampleCredit = 0;
                }
                else
                {
                    tracked.Previous.Next = tracked.Next;
                    tracked.Next.Previous = tracked.Previous;
                    if (_movementCursor == tracked)
                        _movementCursor = tracked.Next;
                    if (_retargetCursor == tracked)
                        _retargetCursor = tracked.Next;
                }
                tracked.Next = tracked.Previous = null;

                if (_clientKilled && tracked.Enemy) tracked.Enemy.EnemyDied();
            }

            Managers.MatchContext.Current?.SmartSpatial.UnregisterEnemy(id);
        }

        // Has its own position in the list, separate from the state updates.
        internal Enemy NextRetargetEnemy(out uint id)
        {
            var tracked = _retargetCursor;
            if (tracked == null) { id = 0; return null; }
            _retargetCursor = tracked.Next;
            id = tracked.Id;
            return tracked.Enemy;
        }

        public Enemy GetTrackedEnemy(uint id)
        {
            return _tracked.TryGetValue(id, out var tracked) ? tracked.Enemy : null;
        }

        // Ids of the enemies we track. Don't add or remove any while looping over it.
        internal IReadOnlyCollection<uint> ActiveEnemyIds => _activeEnemyIds;

        // Adds every enemy aimed at steamId to results, so the caller can retarget them after the
        // loop. Uses the dictionary directly to avoid boxing the enumerator.
        internal void CollectEnemiesTargeting(ulong steamId, List<Enemy> results)
        {
            foreach (var pair in _tracked)
            {
                if (EnemyTargetTracker.GetTarget(pair.Key) != steamId)
                    continue;
                var enemy = pair.Value.Enemy;
                if (enemy != null)
                    results.Add(enemy);
            }
        }

        public void Dispose()
        {
            _tracked.Clear();
            _activeEnemyIds.Clear();

            _lastStatBatchTime = 0f;
            _movementCursor = null;
            _retargetCursor = null;
            _lastMovementTickTime = 0f;
            _movementSampleCredit = 0;
            _statPhase = 0;

#if HOST_METRICS
            ModLogger.Msg("[HostEnemyManager] State cleared.");
#endif
        }

        public void HostNetworkTick()
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server) return;

            using var meter = Managers.Diagnostics.PerformanceDiagnostics.Measure("enemy.host-tick");

            // We are the host, so local time is server time.
            float now = Time.unscaledTime;

            Managers.MatchContext.Current?.SmartSpatial.Update();

            if (now - _lastStatBatchTime >= STAT_BATCH_INTERVAL)
            {
                ProcessStatBatch(now);
                _lastStatBatchTime = now;
            }

            // Spreads the 10 Hz sampling over all frames instead of doing every enemy at once.
            ProcessMovementBatch(now);

#if HOST_METRICS
            if (now > _nextLogTime)
            {
                if (_metricCheckedCount > 0)
                {
                    // Lower is better.
                    float ratio = _metricCheckedCount > 0
                        ? (float)_metricSentCount / _metricCheckedCount * 100f
                        : 0f;

                    ModLogger.Msg(
                        $"[Host] Enemies: {_activeEnemyIds.Count} | " +
                        $"Updates: {_metricSentCount}/{_metricCheckedCount} ({ratio:F0}%) | " +
                        $"Batches: {_metricBatchesSent} | " +
                        $"Bandwidth: {_metricBytesSent / 1024f:F1} KB/s");
                }

                _nextLogTime = now + 1.0f;
                _metricCheckedCount = 0;
                _metricSentCount = 0;
                _metricBatchesSent = 0;
                _metricBytesSent = 0;
            }
#endif
        }

        private void ProcessStatBatch(float serverTime)
        {
            _statPhase = (_statPhase + 1) % NUM_BATCH_PHASES;
        }

        private void ProcessMovementBatch(float serverTime)
        {
            float elapsed = MathF.Max(0f, serverTime - _lastMovementTickTime);
            _lastMovementTickTime = serverTime;
            int count = _tracked.Count;
            if (count == 0)
            {
                _movementSampleCredit = 0;
                return;
            }

            // Don't try to catch up on everything after a stall.
            const int maxSamples = 128;
            _movementSampleCredit = Math.Min(Math.Min(count, maxSamples), _movementSampleCredit +
                count * (double)MathF.Min(elapsed, 1f / 30f) / MOVEMENT_BATCH_INTERVAL);
            int sampleCount = (int)_movementSampleCredit;
            if (sampleCount == 0)
                return;

            using var meter = Managers.Diagnostics.PerformanceDiagnostics.Measure("enemy.host-batch");

            var batch = _movementBatchMsg;
            batch.States.Clear();
            batch.SessionId = EnemyMessageStamp.SessionId;
            batch.RoundId = EnemyMessageStamp.RoundId;

            // SmartSpatial.Update already refreshed the player positions this tick.
            var spatial = Managers.MatchContext.Current?.SmartSpatial;

            long deadline = Stopwatch.GetTimestamp() + (long)(Stopwatch.Frequency * 0.0015);
            for (int i = 0; i < sampleCount && _movementCursor != null; i++)
            {
                // Always do at least one.
                if (i > 0 && Stopwatch.GetTimestamp() >= deadline) break;
                _movementSampleCredit -= 1;
                var tracked = _movementCursor;
                _movementCursor = tracked.Next;
                uint id = tracked.Id;

                var enemy = tracked.Enemy;
                if (!enemy) continue;

#if HOST_METRICS
                _metricCheckedCount++;
#endif
                bool canMove = enemy.CanMove();

                // Cached, because .transform goes through our detour.
                var enemyTransform = tracked.Transform;
                if (!enemyTransform) continue;
                Vector3 pos = enemyTransform.position;
                Quaternion rot = enemyTransform.rotation;
                float yawDeg = ManagedMath.Yaw(rot);

                Vector2 velXZ = default(Vector2);
                float angVelDeg = 0f;

                if (canMove)
                {
                    var movement = enemy.enemyMovement;
                    if (movement)
                    {
                        var rb = movement.rb;
                        if (rb != null && !rb.isKinematic)
                        {
                            Vector3 v = rb.velocity;
                            velXZ = ManagedMath.Vec2(v.x, v.z);
                            angVelDeg = rb.angularVelocity.y * ManagedMath.Rad2Deg;
                        }
                        else
                        {
                            Vector3 v = movement.baseVelocity;
                            velXZ = ManagedMath.Vec2(v.x, v.z);
                        }
                    }
                }
                else
                {
                    // Enemy can't move (time freeze, for example). Send zero velocity so clients
                    // stop predicting.
                    velXZ = default(Vector2);
                    angVelDeg = 0f;
                }

                float playerDistanceSq = tracked.FullDetail || spatial == null
                    ? 0f
                    : spatial.NearestPlayerDistanceSq(pos);
                if (tracked.LastSent.HasValue && !EnemySendPolicy.ShouldSend(tracked.LastSent.Value,
                        EnemySendPolicy.TierFor(playerDistanceSq), pos, yawDeg, velXZ, angVelDeg, serverTime))
                    continue;

                float maxHp = enemy.maxHp;
                var state = new EnemyStateBatchMessage.EnemyState
                {
                    EnemyId = id,
                    PosX = Quant.QPos(pos.x),
                    PosY = Quant.QPos(pos.y),
                    PosZ = Quant.QPos(pos.z),
                    YawQuantized = Quant.QYaw(yawDeg),
                    VelX = Quant.QVel(velXZ.x),
                    VelZ = Quant.QVel(velXZ.y),
                    AngVelQuantized = Quant.QAngVel(angVelDeg),
                    // HP as a fraction of maxHp (0..65535 = 0..100%), so bosses with a lot of HP
                    // still fit in a ushort.
                    HpFraction = maxHp > 0f
                        ? (ushort)(Math.Clamp(enemy.hp / maxHp, 0f, 1f) * 65535f)
                        : (ushort)0,
                    ServerTime = serverTime
                };

                // The send queue merges these per player and splits them into packets.
                batch.States.Add(state);

                tracked.LastSent = new EnemySendPolicy.SentState
                {
                    Pos = ManagedMath.Vec(Quant.DPos(state.PosX), Quant.DPos(state.PosY), Quant.DPos(state.PosZ)),
                    YawDeg = Quant.DYaw(state.YawQuantized),
                    VelXZ = ManagedMath.Vec2(Quant.DVel(state.VelX), Quant.DVel(state.VelZ)),
                    AngVelDeg = Quant.DAngVel(state.AngVelQuantized),
                    ServerTime = serverTime
                };

#if HOST_METRICS
                _metricSentCount++;
#endif
            }

            if (batch.States.Count > 0)
            {
                SendBatch(batch);
            }
        }

        private void SendBatch(EnemyStateBatchMessage batch)
        {
            if (SteamNetworkServer.Instance != null)
            {
#if HOST_METRICS
                _metricBatchesSent++;
                _metricBytesSent += EnemyStateBatchMessage.SerializedHeaderSize +
                    (EnemyStateBatchMessage.SerializedStateSize * batch.States.Count);
#endif
                SteamNetworkServer.Instance.BroadcastMessage(batch);
            }
        }
    }
}

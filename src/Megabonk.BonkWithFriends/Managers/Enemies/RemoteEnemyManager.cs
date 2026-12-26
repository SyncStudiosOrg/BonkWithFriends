
using Megabonk.BonkWithFriends.Steam;
using System;
using Assets.Scripts.Actors.Enemies;
using Assets.Scripts.Managers;
using Assets.Scripts.Utility;
using Megabonk.BonkWithFriends.HarmonyPatches.Enemies;
using Megabonk.BonkWithFriends.Net;
using System.Collections.Generic;
using Actors.Enemies;
using Assets.Scripts.Camera;
using Megabonk.BonkWithFriends.Managers.Server;
using Steamworks;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Managers.Enemies
{
    // Client side: spawns, moves and removes the copies of the host's enemies.
    public partial class RemoteEnemyManager : IDisposable
    {
        private sealed class ActiveEnemy
        {
            public uint Id;
            public bool IsFinalBoss;
            public EnemyInterpolatedTransform Interp;
            public Enemy EnemyRef;
            public IntPtr EnemyPtr; // EnemyRef.Pointer, to compare without Unity's ==
            public Transform Transform;
            public int BucketIndex = -1;
            public int BucketSlot;
            public int InterpolationStride;
            public bool HasLastStateSequence;
            public uint LastStateSequence;
            public float LastInterpolationTime;
            public float NextTierRefreshTime;
        }

        private const float NearInterpolationDistanceSq = 35f * 35f;
        private const float MediumInterpolationDistanceSq = 75f * 75f;
        private const float FarInterpolationDistanceSq = 150f * 150f;
        private const float InterpolationTierRefreshInterval = 0.25f;

        private readonly Dictionary<uint, ActiveEnemy> _activeEnemiesMap = new();
        // Never change vanilla's Enemy.id. EnemyManager registers it before SpawnEnemy returns, and
        // changing it later breaks removal and pooling.
        //
        // EnemyRef keeps the object alive so the address can't be reused.
        private readonly Dictionary<IntPtr, ActiveEnemy> _activeEnemyByPointer = new();
        // One list updated every frame, plus lists for every 2nd, 4th and 8th frame.
        private readonly List<ActiveEnemy>[] _interpolationBuckets = CreateInterpolationBuckets();
        private readonly List<ActiveEnemy> _dueInterpolations = new(64);
        private readonly List<uint> _deadIdsScratch = new(32);
        private uint _interpolationFrame;

        // Only enemies that are flashing from a hit need a check every frame.
        private readonly HashSet<uint> _flashingIds = new();
        private readonly List<uint> _finishedFlashIds = new(16);

        public void SpawnRemoteEnemy(uint id, int type, Vector3 pos, Vector3 euler, Vector2 velXZ, float maxHp, EEnemyFlag flags, float extraSizeMultiplier)
        {
            using var meter = Diagnostics.PerformanceDiagnostics.Measure("enemy.spawn");
            if (_pendingSpawns.Remove(id, out var pendingNode))
                _spawnQueue.Remove(pendingNode);
            if (_activeEnemiesMap.ContainsKey(id))
            {
                var existing = _activeEnemiesMap[id].EnemyRef;
                if (existing && ((int)existing.enemyData.enemyName != type || existing.enemyFlag != flags))
                    ModLogger.Warning($"[RemoteEnemyManager] Enemy ID collision {id}: existing {existing.enemyData.enemyName}/{existing.enemyFlag}, incoming {(EEnemy)type}/{flags}.");
                return;
            }

            var data = DataManager.Instance.GetEnemyData((EEnemy)type);
            if (!data)
            {
                return;
            }

            EnemyPatches.SetSpawningFromNetwork(true);
            Enemy gameEnemy = null;
            try
            {
                gameEnemy = EnemyManager.Instance.SpawnEnemy(
                    data,
                    pos,
                    0, // spawn point index
                    true, // use spawn point
                    flags,
                    false, // the host already decided if it's an elite, don't roll again
                    extraSizeMultiplier
                );
            }
            finally
            {
                EnemyPatches.SetSpawningFromNetwork(false);
            }

            if (!gameEnemy)
            {
                ModLogger.Error($"[RemoteEnemyManager] Failed to spawn game enemy for ID {id}, Type {type}.");
                return;
            }

            ResetEnemyRendererState(gameEnemy, data);

            gameEnemy.hp = maxHp;
            gameEnemy.controlHp = maxHp;
            gameEnemy.maxHp = maxHp;
            gameEnemy._hp_k__BackingField = maxHp;

            // Everyone shares Config.DefaultEnemy. EnableGrounding is off, so GroundMask and
            // FootOffset aren't used.
            var interp = new EnemyInterpolatedTransform(EnemyInterpolatedTransform.Config.DefaultEnemy);

            interp.Teleport(pos, Quaternion.Euler(euler));

            float startTime = Managers.MatchContext.Current?.TimeSync.IsInitialized == true ? Managers.MatchContext.Current.TimeSync.CurrentServerTime : Time.unscaledTime;

            interp.SetTarget(startTime, 0, pos, Quaternion.Euler(euler), new Vector3(velXZ.x, 0, velXZ.y), 0f);

            float localTime = Time.unscaledTime;
            var active = new ActiveEnemy
            {
                Id = id,
                IsFinalBoss = flags == EEnemyFlag.FinalBoss,
                Interp = interp,
                EnemyRef = gameEnemy,
                EnemyPtr = gameEnemy.Pointer,
                Transform = gameEnemy.transform,
                InterpolationStride = 1,
                LastInterpolationTime = localTime,
                NextTierRefreshTime = localTime +
                    ((id & 15u) / 16f * InterpolationTierRefreshInterval)
            };
            _activeEnemiesMap[id] = active;
            _activeEnemyByPointer[active.EnemyPtr] = active;
            ScheduleInterpolation(active);

        }

        public void ApplyMaxHpUpdate(uint id, float maxHp, float hp)
        {
            if (_pendingSpawns.TryGetValue(id, out var node))
            {
                if (float.IsFinite(maxHp) && maxHp > 0f && float.IsFinite(hp))
                {
                    node.Value.Message.MaxHp = maxHp;
                    node.Value.Hp = Mathf.Clamp(hp, 0f, maxHp);
                }
                return;
            }
            if (!_activeEnemiesMap.TryGetValue(id, out var active) || !active.EnemyRef
                || !float.IsFinite(maxHp) || maxHp <= 0f || !float.IsFinite(hp))
                return;

            // SetSwarmMultiplierHp sets everything to the new maximum. Keep the host's value.
            float currentHp = Mathf.Clamp(hp, 0f, maxHp);
            active.EnemyRef.maxHp = maxHp;
            active.EnemyRef.hp = currentHp;
            active.EnemyRef.controlHp = currentHp;
            active.EnemyRef._hp_k__BackingField = currentHp;
        }

        internal void ApplyTarget(uint enemyId, ulong targetSteamId)
        {
            if (targetSteamId == 0)
                return;

            if (_pendingSpawns.TryGetValue(enemyId, out var pendingTarget))
                pendingTarget.Value.Message.TargetSteamId = targetSteamId;
            EnemyTargetTracker.SetTarget(enemyId, targetSteamId);
            var enemy = GetEnemy(enemyId);
            if (!enemy)
                return;

            Rigidbody target = targetSteamId == LocalSteamIdentity.UserId.m_SteamID
                ? Managers.MatchContext.Current?.LocalPlayer.LocalPlayer?.CachedRigidbody
                : Managers.MatchContext.Current?.RemotePlayers.GetPlayer(new CSteamID(targetSteamId))?.CachedRigidbody;
            if (target)
                enemy.target = target;
        }

        private void ResetEnemyRendererState(Enemy enemy, EnemyData data)
        {
            try
            {
                var dissolve = enemy.gameObject.GetComponent<EnemyDissolve>();
                if (dissolve != null)
                {
                    dissolve.Reset();
                }

                var enemyRenderer = enemy.gameObject.GetComponent<EnemyRenderer>();
                if (enemyRenderer != null)
                {
                    enemyRenderer.Set(data);

                    enemyRenderer.RefreshColor(0);
                }

                if (enemy.renderer != null && data.material != null)
                {
                    enemy.renderer.sharedMaterial = data.material;
                }
            }
            catch
            {
                // Only cosmetic, so don't stop tracking the enemy because of it.
            }
        }

        public void RemoveEnemy(uint id, bool hostKilled, ulong killerSteamId = 0)
        {
            if (!TryUntrackEnemy(id, out var active))
                return;

            EnemyTargetTracker.ClearEnemy(id);

            var enemy = active.EnemyRef;
            if (hostKilled && enemy && enemy.enemyFlag == EEnemyFlag.FinalBoss)
                ModLogger.Diag($"[RemoteEnemyManager] Removed final boss {id} after host death notice.");
            if (!hostKilled || !enemy)
                return;

            // The only place a client runs EnemyDied, always because the host said so. Stop
            // tracking first, so a second death message does nothing and we don't move it during
            // its death.
            //
            // The replayed death still triggers vanilla's money and stats with no owner, so keep
            // the host's killer id for the length of the call.
            HarmonyPatches.Combat.KillAttributionPatches.RememberKillForRelease(enemy, killerSteamId);
            EnemyReplayAuthority.BeginDeath(enemy);
            HarmonyPatches.Combat.KillAttributionPatches.BeginAuthoritativeKill(killerSteamId);
            try
            {
                enemy.EnemyDied();
            }
            catch (Exception ex)
            {
                ModLogger.Warning(
                    $"[RemoteEnemyManager] Death sequence failed for enemy {id}; forcing release.", ex);
                ForceReleaseEnemy(enemy, id);
            }
            finally
            {
                HarmonyPatches.Combat.KillAttributionPatches.EndAuthoritativeKill();
                EnemyReplayAuthority.EndDeath();
            }
        }

        private bool TryUntrackEnemy(uint id, out ActiveEnemy active)
        {
            if (!_activeEnemiesMap.TryGetValue(id, out active))
                return false;

            _activeEnemiesMap.Remove(id);
            // Also for destroyed enemies, since nothing keeps their address reserved anymore. Only
            // remove this exact record, so a late release can't remove a newer one.
            if (_activeEnemyByPointer.TryGetValue(active.EnemyPtr, out var mapped) && mapped == active)
                _activeEnemyByPointer.Remove(active.EnemyPtr);

            UnscheduleInterpolation(active);
            _flashingIds.Remove(id);
            return true;
        }

        private static void ForceReleaseEnemy(Enemy enemy, uint id)
        {
            if (!enemy)
                return;

            try
            {
                enemy.ReleaseToPool();
            }
            catch (Exception releaseEx)
            {
                ModLogger.Warning(
                    $"[RemoteEnemyManager] Forced release failed for enemy {id}: {releaseEx.Message}");

                try
                {
                    var gameObject = enemy.gameObject;
                    if (gameObject)
                        gameObject.SetActive(false);
                }
                catch (Exception deactivateEx)
                {
                    ModLogger.Warning(
                        $"[RemoteEnemyManager] Forced deactivate failed for enemy {id}: {deactivateEx.Message}");
                }
            }
        }

        // The host says this enemy is gone but didn't die (despawned or fell off the map). Put it
        // back in the pool without effects, drops or kill credit.
        public void DespawnEnemy(uint id)
        {
            if (!TryUntrackEnemy(id, out var active))
                return;

            EnemyTargetTracker.ClearEnemy(id);
            var enemy = active.EnemyRef;
            if (!enemy)
                return;

            if (enemy.enemyFlag == EEnemyFlag.FinalBoss)
                ModLogger.Warning($"[RemoteEnemyManager] Host silently despawned final boss {id}.");

            try
            {
                enemy.ReleaseToPool();
            }
            catch (Exception ex)
            {
                ModLogger.Warning(
                    $"[RemoteEnemyManager] Despawn failed for enemy {id}; forcing release.", ex);
                ForceReleaseEnemy(enemy, id);
            }
        }

        // The client's own game released this enemy (timed despawn or fell off the map, neither
        // raises EnemyDied). Stop tracking it, or we'd move the object when the pool reuses it.
        public void OnGameReleasedEnemy(Enemy enemy)
        {
            if (enemy is null) return;

            if (_activeEnemyByPointer.TryGetValue(enemy.Pointer, out var active))
                RemoveEnemy(active.Id, false);
        }

        public bool HasEnemy(uint id)
        {
            return _activeEnemiesMap.ContainsKey(id) || _pendingSpawns.ContainsKey(id);
        }

        internal int ActiveEnemyCount => _activeEnemiesMap.Count;

        public bool IsTrackingInstance(Enemy enemy)
        {
            return enemy is not null && _activeEnemyByPointer.ContainsKey(enemy.Pointer);
        }

        public bool TryGetNetworkId(Enemy enemy, out uint id)
        {
            if (enemy is not null && _activeEnemyByPointer.TryGetValue(enemy.Pointer, out var active))
            {
                id = active.Id;
                return true;
            }

            id = 0;
            return false;
        }

        public Enemy GetEnemy(uint id)
        {
            if (_activeEnemiesMap.TryGetValue(id, out var active))
            {
                return active.EnemyRef;
            }
            return null;
        }

        public void Update()
        {
            using var meter = Diagnostics.PerformanceDiagnostics.Measure("enemy.update");
            DrainSpawnQueue();
            // Get the server time once per frame, not per enemy.
            var timeSync = Managers.MatchContext.Current?.TimeSync;
            bool serverTimeValid = timeSync != null && timeSync.IsInitialized;
            float currentServerTime = serverTimeValid ? timeSync.CurrentServerTime : 0f;
            float localTime = Time.unscaledTime;
            bool observerValid = TryGetObserverPosition(out Vector3 observerPosition);
            _interpolationFrame++;

            // Collect first. Enemies can change lists or be released during the update.
            _dueInterpolations.Clear();
            _dueInterpolations.AddRange(_interpolationBuckets[0]);
            _dueInterpolations.AddRange(_interpolationBuckets[1 + (int)(_interpolationFrame & 1u)]);
            _dueInterpolations.AddRange(_interpolationBuckets[3 + (int)(_interpolationFrame & 3u)]);
            _dueInterpolations.AddRange(_interpolationBuckets[7 + (int)(_interpolationFrame & 7u)]);
            for (int i = 0; i < _dueInterpolations.Count; i++)
            {
                var active = _dueInterpolations[i];
                if (active.BucketIndex < 0) // released while handling an earlier one
                    continue;
                if (!active.EnemyRef)
                {
                    if (active.IsFinalBoss)
                        ModLogger.Warning($"[RemoteEnemyManager] Lost local final boss {active.Id} without a host removal notice.");
                    _deadIdsScratch.Add(active.Id);
                    continue;
                }

                if (localTime >= active.NextTierRefreshTime)
                {
                    int stride = GetInterpolationStride(active, observerPosition, observerValid);
                    active.NextTierRefreshTime = localTime + InterpolationTierRefreshInterval;
                    if (stride != active.InterpolationStride)
                    {
                        UnscheduleInterpolation(active);
                        active.InterpolationStride = stride;
                        ScheduleInterpolation(active);
                    }
                }

                float elapsed = MathF.Max(0f, localTime - active.LastInterpolationTime);
                active.LastInterpolationTime = localTime;
                active.Interp.Update(active.Transform, currentServerTime, serverTimeValid, elapsed, localTime);
            }
            _dueInterpolations.Clear();

            UpdateHitFlashes();

            if (_deadIdsScratch.Count > 0)
            {
                foreach (uint id in _deadIdsScratch)
                {
                    RemoveEnemy(id, false);
                }
                _deadIdsScratch.Clear();
            }
        }

        private static List<ActiveEnemy>[] CreateInterpolationBuckets()
        {
            var buckets = new List<ActiveEnemy>[15];
            for (int i = 0; i < buckets.Length; i++)
                buckets[i] = new List<ActiveEnemy>(16);
            return buckets;
        }

        private void ScheduleInterpolation(ActiveEnemy active)
        {
            int stride = active.InterpolationStride;
            // Same timing as (id + frame) % stride, also when the uint wraps.
            int phase = (int)(unchecked(0u - active.Id) & (uint)(stride - 1));
            int bucketIndex = stride - 1 + phase;
            var bucket = _interpolationBuckets[bucketIndex];
            active.BucketIndex = bucketIndex;
            active.BucketSlot = bucket.Count;
            bucket.Add(active);
        }

        private void UnscheduleInterpolation(ActiveEnemy active)
        {
            var bucket = _interpolationBuckets[active.BucketIndex];
            int last = bucket.Count - 1;
            if (active.BucketSlot != last)
            {
                var moved = bucket[last];
                moved.BucketSlot = active.BucketSlot;
                bucket[active.BucketSlot] = moved;
            }
            bucket.RemoveAt(last);
            active.BucketIndex = -1;
        }

        private static int GetInterpolationStride(
            in ActiveEnemy active,
            in Vector3 observerPosition,
            bool observerValid)
        {
            if (!observerValid)
                return 1;

            EEnemyFlag flags = active.EnemyRef.enemyFlag;
            if (flags == EEnemyFlag.FinalBoss || flags == EEnemyFlag.StageBoss)
                return 1;

            float distanceSq = (active.Interp.TargetPosition - observerPosition).sqrMagnitude;
            if (distanceSq <= NearInterpolationDistanceSq)
                return 1;
            if (distanceSq <= MediumInterpolationDistanceSq)
                return 2;
            if (distanceSq <= FarInterpolationDistanceSq)
                return 4;
            return 8;
        }

        private static bool TryGetObserverPosition(out Vector3 position)
        {
            // Camera.main is slow, ObserverCamera caches it.
            var camera = ObserverCamera.Resolve();
            if (camera)
            {
                position = camera.transform.position;
                return true;
            }

            var localPlayer = Managers.MatchContext.Current?.LocalPlayer?.LocalPlayer;
            if (localPlayer)
            {
                position = localPlayer.transform.position;
                return true;
            }

            position = default;
            return false;
        }

        // Makes sure the white hit flash ends. Vanilla only restores the material while local HP >
        // 0, and a client's HP can be 0 for an enemy the host still has alive. It would stay white
        // forever.
        internal void TrackHitFlash(Enemy enemy)
        {
            if (enemy && enemy.flashing && TryGetNetworkId(enemy, out uint id))
                _flashingIds.Add(id);
        }

        private void UpdateHitFlashes()
        {
            if (_flashingIds.Count == 0)
                return;

            float now = MyTime.time;
            _finishedFlashIds.Clear();
            foreach (uint id in _flashingIds)
            {
                if (!_activeEnemiesMap.TryGetValue(id, out var active) || !active.EnemyRef)
                {
                    _finishedFlashIds.Add(id);
                    continue;
                }

                var enemy = active.EnemyRef;
                if (enemy.flashing && now <= enemy.stopFlashTime)
                    continue;

                // Vanilla can stop flashing without restoring the material, so always restore it.
                enemy.flashing = false;
                RestoreBaseMaterial(enemy);
                _finishedFlashIds.Add(id);
            }

            foreach (uint id in _finishedFlashIds)
                _flashingIds.Remove(id);
        }

        private static void RestoreBaseMaterial(Enemy enemy)
        {
            // state 1 is dying. Leave the dissolve material alone.
            if ((int)enemy.state == 1)
                return;

            var data = enemy.enemyData;
            if (data == null || enemy.renderer == null || data.material == null)
                return;

            enemy.renderer.sharedMaterial = data.material;
        }

        public void OnEnemyStateSnapshot(uint enemyId, short posX, short posY, short posZ, byte yawQuantized,
            sbyte velX, sbyte velZ, sbyte angVelQuantized, ushort hpFraction, float serverTime, uint seq)
        {
            if (_pendingSpawns.TryGetValue(enemyId, out var pending))
            {
                var previous = pending.Value.Snapshot;
                if (previous.HasValue && seq <= previous.Value.Seq) return;
                pending.Value.Snapshot = new Networking.Messages.Server.EnemyStateBatchMessage.EnemyState
                {
                    EnemyId = enemyId, PosX = posX, PosY = posY, PosZ = posZ,
                    YawQuantized = yawQuantized, VelX = velX, VelZ = velZ,
                    AngVelQuantized = angVelQuantized, HpFraction = hpFraction,
                    ServerTime = serverTime, Seq = seq
                };
                pending.Value.Hp = hpFraction / 65535f * pending.Value.Message.MaxHp;
                return;
            }
            if (!_activeEnemiesMap.TryGetValue(enemyId, out var active))
            {
                return;
            }

            // Ignore old batches, or position and HP would jump back. A new enemy starts without a
            // sequence number.
            if (active.HasLastStateSequence && seq <= active.LastStateSequence)
                return;
            active.HasLastStateSequence = true;
            active.LastStateSequence = seq;

            Vector3 pos = ManagedMath.Vec(Quant.DPos(posX), Quant.DPos(posY), Quant.DPos(posZ));
            float yawDeg = Quant.DYaw(yawQuantized);
            Quaternion rot = ManagedMath.YawRotation(yawDeg);
            Vector3 vel = ManagedMath.Vec(Quant.DVel(velX), 0f, Quant.DVel(velZ));
            float angVelDeg = Quant.DAngVel(angVelQuantized);

            active.Interp.SetTarget(serverTime, seq, pos, rot, vel, angVelDeg, yawDeg);

            // HP comes as a fraction of the host's maxHp. Only apply it if it's lower (damage) or a
            // lot higher (healing), so old batches don't make it flicker.
            if (active.EnemyRef)
            {
                float maxHp = active.EnemyRef.maxHp;
                if (maxHp > 0f)
                {
                    float currentHp = active.EnemyRef.hp;
                    float newHp = (hpFraction / 65535f) * maxHp;

                    if (newHp < currentHp)
                    {
                        active.EnemyRef.hp = newHp;
                        // Keep controlHp the same. Enemy.Damage reports HP tampering when it's more
                        // than 2 off from hp.
                        active.EnemyRef.controlHp = newHp;
                    }
                    // Clearly higher, so it was healed.
                    else if (newHp > currentHp + 5f)
                    {
                        active.EnemyRef.hp = newHp;
                        active.EnemyRef.controlHp = newHp;
                    }
                }
            }
        }

        public void Dispose()
        {
            _spawnQueue.Clear();
            _pendingSpawns.Clear();
            _nextBacklogReport = 0f;
            foreach (var active in _activeEnemiesMap.Values)
                active.BucketIndex = -1;
            foreach (var bucket in _interpolationBuckets)
                bucket.Clear();
            _dueInterpolations.Clear();
            _activeEnemiesMap.Clear();
            _activeEnemyByPointer.Clear();
            _deadIdsScratch.Clear();
            _flashingIds.Clear();
            _finishedFlashIds.Clear();
            _interpolationFrame = 0;
            ModLogger.Msg("[RemoteEnemyManager] State cleared.");
        }
    }
}

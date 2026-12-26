using Megabonk.BonkWithFriends.Networking.Handlers;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Steam;
using System;
using System.Collections.Generic;

using Assets.Scripts.Inventory__Items__Pickups.Pickups;
using Assets.Scripts.Objects.Pooling;
using Megabonk.BonkWithFriends.Networking.Messages.Client;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Steam;
using Steamworks;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Megabonk.BonkWithFriends.Managers.Items
{
    public class PickupSpawnManager : IDisposable
    {
        private const int MaxPendingFollowAttempts = 120;

        private enum PickupLifecycleState
        {
            Spawned,
            Following,
            Applied,
            Despawned
        }

        private sealed class PickupRecord
        {
            public int PickupId;
            public Pickup Pickup;
            public ulong OwnerSteamId;
            public PickupLifecycleState State;
            public bool ProxyParkedAtTarget;

            // LevelSync off: this orb came from our own kill and only exists here. Collected the
            // vanilla way, other machines never hear about it.
            public bool IsPrivate;
        }

        private struct PendingPickupSpawn
        {
            public int PickupId;
            public int EPickup;
            public Vector3 Position;
            public int Value;
            public ulong KillerSteamId;
        }

        private struct PendingPickupFollow
        {
            public int PickupId;
            public ulong CollectorSteamId;
            public int Attempts;
        }

        private struct PendingPickupValueUpdate
        {
            public int PickupId;
            public int Value;
            public int Attempts;
        }

        private struct PendingPickupDespawn
        {
            public int PickupId;
            public bool ApplyGlobalEffect;
        }

        #region Network Flags

        public bool IsSpawningFromNetwork;
        public bool IsProcessingNetworkDespawn;
        public bool IsProcessingRemoteCollection;
        public bool IsApplyingGlobalPickup;

        #endregion

        #region Private Kill XP

        // Host: who killed the enemy that's dropping orbs right now, set by PickupPatches around
        // PickupManager.OnEnemyDied. 0 if nobody (scripted deaths), those orbs are shared.
        private ulong _currentKillSpawnKiller;
        private readonly Stack<(ulong Killer, bool IsPrivate)> _killSpawnStack = new();

        // True while spawning an orb that's only ours. CheckOverlap uses it to avoid merging
        // private and shared orbs.
        internal bool IsSpawningPrivateOrb { get; private set; }

        internal void BeginKillSpawnWindow(ulong killerSteamId)
        {
            _killSpawnStack.Push((_currentKillSpawnKiller, IsSpawningPrivateOrb));
            _currentKillSpawnKiller = killerSteamId;
            // Orbs for remote killers never get here, so this is our own kill.
            IsSpawningPrivateOrb = killerSteamId != 0 && killerSteamId == LocalSteamIdentity.UserId.m_SteamID;
        }

        internal void EndKillSpawnWindow()
        {
            if (_killSpawnStack.Count == 0)
                return;

            var previous = _killSpawnStack.Pop();
            _currentKillSpawnKiller = previous.Killer;
            IsSpawningPrivateOrb = previous.IsPrivate;
        }

        internal void SetSpawningPrivateOrb(bool isPrivate) => IsSpawningPrivateOrb = isPrivate;

        internal ulong CurrentKillSpawnKiller => _currentKillSpawnKiller;

        // Takes an id for a remote killer's private orb. We don't track that orb, but the id must
        // never be used twice.
        internal int AllocatePickupId() => _nextPickupId++;

        private void MarkPickupPrivate(int pickupId)
        {
            if (!_pickupRecords.TryGetValue(pickupId, out var record))
                return;

            record.IsPrivate = true;
            record.OwnerSteamId = LocalSteamIdentity.UserId.m_SteamID;
        }

        public bool IsPrivateToLocal(int pickupId)
        {
            return _pickupRecords.TryGetValue(pickupId, out var record) && record.IsPrivate;
        }

        private static readonly List<int> _privateXpScratch = new(64);

        // Pulls in all our private XP orbs. The host's PickupAllXp doesn't know about them.
        public void MagnetLocalPrivateXp()
        {
            _privateXpScratch.Clear();
            foreach (var record in _pickupRecords.Values)
            {
                if (record.IsPrivate
                    && record.State == PickupLifecycleState.Spawned
                    && record.Pickup != null
                    && record.Pickup.ePickup == EPickup.Xp
                    && !record.Pickup.pickedUp)
                {
                    _privateXpScratch.Add(record.PickupId);
                }
            }

            ulong localSteamId = LocalSteamIdentity.UserId.m_SteamID;
            foreach (int pickupId in _privateXpScratch)
            {
                TryStartFollowingAuthoritatively(pickupId, localSteamId, broadcastToClients: false);
            }
        }

        #endregion

        #region Pickup Registry

        private readonly Dictionary<int, PickupRecord> _pickupRecords = new();
        // The PickupRecord keeps the pickup alive, so remove both together.
        private readonly Dictionary<IntPtr, int> _pickupIdByObject = new();
        private readonly HashSet<int> _terminalPickupIds = new();
        private int _nextPickupId;

        #endregion

        #region Queues

        private readonly Queue<PendingPickupSpawn> _pendingSpawns = new();
        private readonly Queue<PendingPickupValueUpdate> _pendingValueUpdates = new();
        private readonly Queue<PendingPickupFollow> _pendingFollows = new();
        private readonly Queue<PendingPickupDespawn> _pendingDespawns = new();

        #endregion

        public ulong CurrentSessionId => SteamNetworkManager.Mode == SteamNetworkMode.Server
            ? MatchContext.Current?.SpawnSync?.CurrentSessionId ?? 0
            : MatchContext.Current?.SpawnSync?.ServerSessionId ?? 0;

        public int CurrentRoundId => SteamNetworkManager.Mode == SteamNetworkMode.Server
            ? MatchContext.Current?.SpawnSync?.CurrentRoundId ?? 0
            : MatchContext.Current?.SpawnSync?.ServerRoundId ?? 0;

        public bool IsCurrentRound(ulong sessionId, int roundId) =>
            sessionId != 0 && roundId > 0 && sessionId == CurrentSessionId && roundId == CurrentRoundId;

        public int RegisterPickup(Pickup pickup)
        {
            if (!pickup)
                return -1;

            if (_pickupIdByObject.TryGetValue(pickup.Pointer, out var existingPickupId))
                return existingPickupId;

            int pickupId = _nextPickupId++;
            RegisterPickupInternal(pickupId, pickup);
            ModLogger.Msg($"[PickupSpawnManager] Registered pickup ID: {pickupId}, Type: {pickup.ePickup}");
            return pickupId;
        }

        public void RegisterPickupWithId(int pickupId, Pickup pickup)
        {
            if (!pickup)
                return;

            RegisterPickupInternal(pickupId, pickup);

            if (pickupId >= _nextPickupId)
            {
                _nextPickupId = pickupId + 1;
            }

            ModLogger.Msg($"[PickupSpawnManager] Registered pickup with ID: {pickupId}, Type: {pickup.ePickup}");
        }

        private void RegisterPickupInternal(int pickupId, Pickup pickup)
        {
            IntPtr pointer = pickup.Pointer;
            if (_pickupIdByObject.TryGetValue(pointer, out var previousPickupId) && previousPickupId != pickupId)
            {
                UnregisterPickup(previousPickupId);
            }

            if (_pickupRecords.TryGetValue(pickupId, out var replaced))
            {
                Unpark(replaced);
                // The old record no longer keeps its pickup alive, so drop its entry.
                RemovePickupMapping(replaced.Pickup, pickupId);
            }

            _pickupRecords[pickupId] = new PickupRecord
            {
                PickupId = pickupId,
                Pickup = pickup,
                OwnerSteamId = 0,
                State = PickupLifecycleState.Spawned
            };
            _pickupIdByObject[pointer] = pickupId;
        }

        private void RemovePickupMapping(Pickup pickup, int pickupId)
        {
            if (pickup is null)
                return;
            IntPtr pointer = pickup.Pointer;
            if (_pickupIdByObject.TryGetValue(pointer, out int mappedId) && mappedId == pickupId)
                _pickupIdByObject.Remove(pointer);
        }

        public Pickup GetPickup(int pickupId)
        {
            return _pickupRecords.TryGetValue(pickupId, out var record) ? record.Pickup : null;
        }

        public int GetPickupId(Pickup pickup)
        {
            if (!pickup)
                return -1;

            return _pickupIdByObject.TryGetValue(pickup.Pointer, out var pickupId) ? pickupId : -1;
        }

        public void SetPickupOwner(int pickupId, ulong steamId)
        {
            if (_pickupRecords.TryGetValue(pickupId, out var record))
            {
                record.OwnerSteamId = steamId;
            }
        }

        public bool IsOwnedByLocal(int pickupId)
        {
            if (!_pickupRecords.TryGetValue(pickupId, out var record) || record.OwnerSteamId == 0)
                return true;

            return record.OwnerSteamId == LocalSteamIdentity.UserId.m_SteamID;
        }

        public void MarkPickupApplied(int pickupId)
        {
            if (_pickupRecords.TryGetValue(pickupId, out var record) && record.State != PickupLifecycleState.Despawned)
            {
                record.State = PickupLifecycleState.Applied;
            }
        }

        public void ParkRemotePickupAtTarget(int pickupId)
        {
            if (_pickupRecords.TryGetValue(pickupId, out var record)
                && record.State == PickupLifecycleState.Following
                && !record.ProxyParkedAtTarget)
            {
                record.ProxyParkedAtTarget = true;
                // Disabling the component stops Update (homing) and FixedUpdate (ApplyPickup
                // retry), so we don't need patches for that.
                if (record.Pickup)
                    record.Pickup.enabled = false;
            }
        }

        // Undoes ParkRemotePickupAtTarget. Call it whenever a record is dropped, or the pool gives
        // back a disabled pickup. The object is already inactive, so OnEnable doesn't fire early.
        private static void Unpark(PickupRecord record)
        {
            if (!record.ProxyParkedAtTarget)
                return;
            record.ProxyParkedAtTarget = false;
            if (record.Pickup)
                record.Pickup.enabled = true;
        }

        // Lets go of orbs that fly to a teammate who is leaving. Their avatar is about to be
        // destroyed, and vanilla would throw every frame for each orb. They can be picked up again.
        internal void ReleasePickupsFollowing(ulong steamId)
        {
            foreach (var record in _pickupRecords.Values)
            {
                if (record.OwnerSteamId == steamId)
                    ReleaseFollowing(record);
            }
        }

        private static void ReleaseFollowing(PickupRecord record)
        {
            if (record.State != PickupLifecycleState.Following)
                return;

            Unpark(record);
            record.State = PickupLifecycleState.Spawned;
            record.OwnerSteamId = 0;
            if (record.Pickup)
            {
                record.Pickup.pickedUp = false;
                record.Pickup.target = null;
            }
        }

        public void HandlePickupTriggered(Pickup pickup)
        {
            int pickupId = GetPickupId(pickup);
            if (pickupId == -1 || !_pickupRecords.TryGetValue(pickupId, out var record))
                return;

            if (!record.IsPrivate)
            {
                if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
                {
                    BroadcastPickupDespawned(pickupId, pickup.ePickup == EPickup.Time || pickup.ePickup == EPickup.Magnet);
                }
                else if (SteamNetworkManager.Mode == SteamNetworkMode.Client
                    && !IsApplyingGlobalPickup
                    && record.OwnerSteamId == LocalSteamIdentity.UserId.m_SteamID)
                {
                    PickupReplication.Queue(new PickupBatchMessage.Entry
                    {
                        Kind = PickupBatchMessage.Kind.Collected,
                        PickupId = pickupId,
                    }, CurrentSessionId, CurrentRoundId);
                }
            }

            _terminalPickupIds.Add(pickupId);
            // PickupTriggered already took it off the XP/gold list.
            UnregisterPickup(pickupId, removeFromGameStackList: false);
        }

        // True if this pickup was already collected or despawned. ApplyPickup can run twice for one
        // orb (pooling, magnet plus collision), which would give its value twice.
        public bool IsConsumed(int pickupId)
        {
            return _pickupRecords.TryGetValue(pickupId, out var record)
                && (record.State == PickupLifecycleState.Applied
                    || record.State == PickupLifecycleState.Despawned);
        }

        // True if the host hasn't given this pickup to anyone yet. Clients must not take or despawn
        // it, only wait for the host's message.
        public bool IsUnassigned(int pickupId)
        {
            return _pickupRecords.TryGetValue(pickupId, out var record) && record.OwnerSteamId == 0;
        }

        public void GetAllXpPickups(List<Pickup> buffer)
        {
            buffer.Clear();

            foreach (var record in _pickupRecords.Values)
            {
                var pickup = record.Pickup;
                if (pickup != null && record.State == PickupLifecycleState.Spawned && pickup.ePickup == EPickup.Xp && !pickup.pickedUp)
                {
                    buffer.Add(pickup);
                }
            }
        }

        public void UnregisterPickup(int pickupId, bool removeFromGameStackList = true)
        {
            if (!_pickupRecords.TryGetValue(pickupId, out var record))
                return;

            Unpark(record);

            // DespawnPickup leaves the pickup on the game's XP/gold lists, only PickupTriggered
            // removes it. So remove it here, unless PickupTriggered already ran (pass false).
            if (removeFromGameStackList && record.Pickup && PickupManager.Instance != null)
            {
                if (record.Pickup.ePickup == EPickup.Xp && PickupManager.Instance.xpList != null)
                {
                    PickupManager.Instance.xpList.RemovePickup(record.Pickup);
                }
                else if (record.Pickup.ePickup == EPickup.Gold && PickupManager.Instance.goldList != null)
                {
                    PickupManager.Instance.goldList.RemovePickup(record.Pickup);
                }
            }

            // Also when the pickup was destroyed, its pointer must not stay in the map.
            RemovePickupMapping(record.Pickup, pickupId);

            _pickupRecords.Remove(pickupId);
        }

        #region Spawn Synchronization

        public void BroadcastPickupSpawned(Pickup pickup, int ePickup)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server || !pickup)
                return;

            // Vanilla merged it into an existing orb, and AddValue already sent the new value.
            if (GetPickupId(pickup) != -1)
                return;

            int pickupId = RegisterPickup(pickup);
            if (pickupId == -1)
                return;

            // LevelSync off: this is the host's own kill XP, so keep it local. Orbs for remote
            // killers never get here. Powerups stay shared, and kill gold doesn't use pickups
            // (MoneyUtility.SpawnMoney).
            if (ePickup == (int)EPickup.Xp && _currentKillSpawnKiller != 0)
            {
                MarkPickupPrivate(pickupId);
                return;
            }

            PickupReplication.Queue(new PickupBatchMessage.Entry
            {
                Kind = PickupBatchMessage.Kind.Spawned,
                PickupId = pickupId,
                EPickup = ePickup,
                Position = pickup.transform.position,
                Value = pickup.GetValue(),
                PlayerId = 0,
            }, CurrentSessionId, CurrentRoundId);
        }

        public void BroadcastPickupValueUpdated(Pickup pickup)
        {
            int pickupId = GetPickupId(pickup);
            if (pickupId == -1 || !_pickupRecords.TryGetValue(pickupId, out var record)
                || record.IsPrivate || record.State == PickupLifecycleState.Despawned)
                return;

            PickupReplication.Queue(new PickupBatchMessage.Entry
            {
                Kind = PickupBatchMessage.Kind.ValueUpdated,
                PickupId = pickupId,
                Value = pickup.GetValue(),
            }, CurrentSessionId, CurrentRoundId);
        }

        internal void QueuePickupValueUpdated(PickupValueUpdatedMessage msg)
            => QueuePickupValueUpdated(msg.PickupId, msg.Value);

        internal void QueuePickupValueUpdated(int pickupId, int value)
        {
            _pendingValueUpdates.Enqueue(new PendingPickupValueUpdate
            {
                PickupId = pickupId,
                Value = value
            });
        }

        public void ProcessPendingValueUpdates()
        {
            int count = _pendingValueUpdates.Count;
            for (int i = 0; i < count; i++)
            {
                if (!_pendingValueUpdates.TryDequeue(out var update))
                    break;

                if (_terminalPickupIds.Contains(update.PickupId))
                    continue;

                if (TryGetValidRecord(update.PickupId, out var record)
                    && record.State != PickupLifecycleState.Applied
                    && record.State != PickupLifecycleState.Despawned)
                {
                    record.Pickup.SetValue(update.Value);
                }
                else if (record == null && ++update.Attempts < MaxPendingFollowAttempts)
                {
                    // The orb's spawn may still be waiting, so keep the update for later.
                    _pendingValueUpdates.Enqueue(update);
                }
            }
        }

        internal void HandlePickupSpawn(PickupSpawnedMessage msg)
            => QueuePickupSpawn(msg.PickupId, msg.EPickup, msg.Position, msg.Value, msg.KillerSteamId);

        internal void QueuePickupSpawn(int pickupId, int ePickup, Vector3 position, int value, ulong killerSteamId)
        {
            _pendingSpawns.Enqueue(new PendingPickupSpawn
            {
                PickupId = pickupId,
                EPickup = ePickup,
                Position = position,
                Value = value,
                KillerSteamId = killerSteamId
            });
        }

        public void ProcessPendingSpawns()
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.Server || _pendingSpawns.Count == 0)
                return;

            if (!PickupManager.Instance)
                return;

            // PoolManager creates these in Start, but its singleton is already set in Awake. Keep
            // spawns waiting until the pools really exist.
            var pools = PoolManager.Instance;
            if (!pools || pools.xpPool == null || pools.goldPool == null)
                return;

            while (_pendingSpawns.TryDequeue(out var pendingSpawn))
            {
                if (_terminalPickupIds.Contains(pendingSpawn.PickupId))
                    continue;

                // We already have this orb, so set its value. Going through SpawnPickup would add
                // to it.
                if (TryGetValidRecord(pendingSpawn.PickupId, out var existing))
                {
                    existing.Pickup.SetValue(pendingSpawn.Value);
                    continue;
                }

                bool isPrivateSpawn = pendingSpawn.KillerSteamId != 0
                    && pendingSpawn.KillerSteamId == LocalSteamIdentity.UserId.m_SteamID;

                try
                {
                    IsSpawningFromNetwork = true;
                    SetSpawningPrivateOrb(isPrivateSpawn);

                    var pickup = PickupManager.Instance.SpawnPickup((EPickup)pendingSpawn.EPickup, pendingSpawn.Position, pendingSpawn.Value, false, 0f);
                    if (!pickup)
                        continue;

                    RegisterPickupWithId(pendingSpawn.PickupId, pickup);
                    // Only sent to us, so it's our private orb.
                    if (isPrivateSpawn)
                        MarkPickupPrivate(pendingSpawn.PickupId);
                }
                catch (Exception ex)
                {
                    ModLogger.Error($"[PickupSpawnManager] Failed to process pickup spawn {pendingSpawn.PickupId}.", ex);
                }
                finally
                {
                    IsSpawningFromNetwork = false;
                    SetSpawningPrivateOrb(false);
                }
            }
        }

        #endregion

        #region Follow Synchronization

        private const float MaxClientPickupDistanceSqr = 100f * 100f;

        public bool TryStartFollowingFromClient(int pickupId, ulong collectorSteamId)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server
                || !TryGetValidRecord(pickupId, out var record)
                || record.IsPrivate)
                return false;

            var player = MatchContext.Current?.RemotePlayers.GetPlayer(new CSteamID(collectorSteamId));
            if (player == null || player.State.IsDead || player.ModelInstance == null)
                return false;

            if ((record.Pickup.transform.position - player.ModelInstance.transform.position).sqrMagnitude
                > MaxClientPickupDistanceSqr)
                return false;

            return TryStartFollowingAuthoritatively(pickupId, collectorSteamId, true);
        }

        public bool TryStartFollowingAuthoritatively(int pickupId, ulong collectorSteamId, bool broadcastToClients)
        {
            if (TryGetValidRecord(pickupId, out var existing)
                && existing.State == PickupLifecycleState.Following)
                return existing.OwnerSteamId == collectorSteamId;

            if (!TryMarkPickupFollowing(pickupId, collectorSteamId))
                return false;

            if (broadcastToClients && SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                PickupReplication.Queue(new PickupBatchMessage.Entry
                {
                    Kind = PickupBatchMessage.Kind.Following,
                    PickupId = pickupId,
                    PlayerId = collectorSteamId,
                }, CurrentSessionId, CurrentRoundId);
            }

            if (!TryBeginPickupFollowing(pickupId, collectorSteamId))
            {
                QueuePickupFollowing(pickupId, collectorSteamId);
            }

            return true;
        }

        internal void QueuePickupFollowing(PickupFollowingPlayerMessage msg)
        {
            QueuePickupFollowing(msg.PickupId, msg.CollectorSteamId);
        }

        public void ProcessPendingFollows()
        {
            if (_pendingFollows.Count == 0)
                return;

            int followCount = _pendingFollows.Count;
            for (int i = 0; i < followCount; i++)
            {
                if (!_pendingFollows.TryDequeue(out var pendingFollow))
                    break;

                if (_terminalPickupIds.Contains(pendingFollow.PickupId))
                    continue;

                if (TryBeginPickupFollowing(pendingFollow.PickupId, pendingFollow.CollectorSteamId))
                    continue;

                pendingFollow.Attempts++;
                if (pendingFollow.Attempts < MaxPendingFollowAttempts)
                {
                    _pendingFollows.Enqueue(pendingFollow);
                }
                else
                {
                    ModLogger.Warning($"[PickupSpawnManager] Dropped pending follow for pickup {pendingFollow.PickupId} after {pendingFollow.Attempts} attempts.");
                }
            }
        }

        internal void QueuePickupFollowing(int pickupId, ulong collectorSteamId)
        {
            _pendingFollows.Enqueue(new PendingPickupFollow
            {
                PickupId = pickupId,
                CollectorSteamId = collectorSteamId,
                Attempts = 0
            });
        }

        private bool TryMarkPickupFollowing(int pickupId, ulong collectorSteamId)
        {
            if (!TryGetValidRecord(pickupId, out var record))
            {
                ModLogger.Warning($"[PickupSpawnManager] Follow rejected for pickup {pickupId} (collector {collectorSteamId}): no valid record (unknown id or dead Pickup).");
                return false;
            }

            if (record.State == PickupLifecycleState.Following)
            {
                if (record.OwnerSteamId != collectorSteamId)
                    ModLogger.Msg($"[PickupSpawnManager] Follow rejected for pickup {pickupId}: already following owner {record.OwnerSteamId}, requester was {collectorSteamId} (collection race — expected).");
                return record.OwnerSteamId == collectorSteamId;
            }

            if (record.State == PickupLifecycleState.Applied || record.State == PickupLifecycleState.Despawned || record.Pickup.pickedUp)
            {
                ModLogger.Warning($"[PickupSpawnManager] Follow rejected for pickup {pickupId} (collector {collectorSteamId}): state={record.State}, pickedUp={record.Pickup.pickedUp} — host considers it already consumed.");
                return false;
            }

            record.OwnerSteamId = collectorSteamId;
            record.State = PickupLifecycleState.Following;
            return true;
        }

        private bool TryBeginPickupFollowing(int pickupId, ulong collectorSteamId)
        {
            if (!TryGetValidRecord(pickupId, out var record))
                return false;

            if (record.State == PickupLifecycleState.Applied || record.State == PickupLifecycleState.Despawned)
                return true;

            var target = GetPlayerTransform(collectorSteamId);
            if (target == null)
                return false;

            record.OwnerSteamId = collectorSteamId;
            record.State = PickupLifecycleState.Following;

            IsProcessingRemoteCollection = true;
            try
            {
                record.Pickup.StartFollowingPlayer(target);
            }
            finally
            {
                IsProcessingRemoteCollection = false;
            }

            return true;
        }

        #endregion

        #region Despawn Synchronization

        public bool TryConfirmPickupCollected(int pickupId, ulong collectorSteamId)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server
                || !TryGetValidRecord(pickupId, out var record)
                || record.IsPrivate
                || record.State != PickupLifecycleState.Following
                || record.Pickup.ePickup == EPickup.Time
                || record.Pickup.ePickup == EPickup.Magnet
                || record.OwnerSteamId != collectorSteamId)
                return false;

            BroadcastPickupDespawned(pickupId);
            ProcessPickupCollection(pickupId);
            return true;
        }

        private void BroadcastPickupDespawned(int pickupId, bool applyGlobalEffect = false)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server || !_terminalPickupIds.Add(pickupId))
                return;

            PickupReplication.Queue(new PickupBatchMessage.Entry
            {
                Kind = PickupBatchMessage.Kind.Despawned,
                PickupId = pickupId,
                ApplyGlobalEffect = applyGlobalEffect,
            }, CurrentSessionId, CurrentRoundId);
        }

        public void ProcessPickupCollection(int pickupId)
        {
            if (!TryGetValidRecord(pickupId, out var record))
            {
                if (!_terminalPickupIds.Contains(pickupId))
                    ModLogger.Warning($"[PickupSpawnManager] Could not find pickup ID {pickupId} for despawn.");
                return;
            }

            _terminalPickupIds.Add(pickupId);
            record.State = PickupLifecycleState.Despawned;
            record.Pickup.pickedUp = true;

            if (PickupManager.Instance)
            {
                IsProcessingNetworkDespawn = true;
                try
                {
                    PickupManager.Instance.DespawnPickup(record.Pickup);
                }
                finally
                {
                    IsProcessingNetworkDespawn = false;
                }
            }
            else
            {
                UnregisterPickup(pickupId);
                Object.Destroy(record.Pickup.gameObject);
            }
        }

        public void HandleLocalDespawn(Pickup pickup, bool broadcastToClients)
        {
            int pickupId = GetPickupId(pickup);
            if (pickupId == -1 || !_pickupRecords.TryGetValue(pickupId, out var record))
                return;

            record.State = PickupLifecycleState.Despawned;

            // Clients never knew about private orbs, so don't tell them it's gone.
            if (broadcastToClients && !record.IsPrivate && SteamNetworkManager.Mode == SteamNetworkMode.Server)
                BroadcastPickupDespawned(pickupId);

            _terminalPickupIds.Add(pickupId);
            UnregisterPickup(pickupId);
        }

        public void QueuePickupDespawn(int pickupId, bool applyGlobalEffect)
        {
            _pendingDespawns.Enqueue(new PendingPickupDespawn
            {
                PickupId = pickupId,
                ApplyGlobalEffect = applyGlobalEffect
            });
        }

        public void QueueRemotePickupDespawn(int pickupId, bool applyGlobalEffect)
        {
            _terminalPickupIds.Add(pickupId);
            QueuePickupDespawn(pickupId, applyGlobalEffect);
        }

        public void ProcessPendingDespawns()
        {
            if (PickupManager.Instance == null)
                return;

            while (_pendingDespawns.TryDequeue(out var pending))
            {
                if (pending.ApplyGlobalEffect
                    && TryGetValidRecord(pending.PickupId, out var record)
                    && (record.Pickup.ePickup == EPickup.Time || record.Pickup.ePickup == EPickup.Magnet))
                {
                    IsApplyingGlobalPickup = true;
                    try
                    {
                        record.Pickup.ApplyPickup();
                    }
                    catch (Exception ex)
                    {
                        ModLogger.Error($"[PickupSpawnManager] Failed to apply global pickup {pending.PickupId}: {ex}");
                    }
                    finally
                    {
                        IsApplyingGlobalPickup = false;
                    }
                }

                // PickupTriggered normally removes it. If that didn't run, remove it here.
                if (GetPickup(pending.PickupId))
                    ProcessPickupCollection(pending.PickupId);
            }
        }

        #endregion

        #region Helpers

        private bool TryGetValidRecord(int pickupId, out PickupRecord record)
        {
            if (!_pickupRecords.TryGetValue(pickupId, out record))
                return false;

            if (record.Pickup)
                return true;

            UnregisterPickup(pickupId);
            record = null;
            return false;
        }

        private static Transform GetPlayerTransform(ulong steamId)
        {
            ulong localSteamId = LocalSteamIdentity.UserId.m_SteamID;
            if (steamId == localSteamId)
            {
                return GameManager.Instance?.player?.transform;
            }

            var remotePlayer = MatchContext.Current?.RemotePlayers.GetPlayer(new CSteamID(steamId));
            return remotePlayer?.ModelInstance?.transform;
        }

        #endregion

        #region State Management

        public void Dispose()
        {
            // The scene can keep running after this, when only the lobby ended.
            ulong localSteamId = LocalSteamIdentity.UserId.m_SteamID;
            foreach (var record in _pickupRecords.Values)
            {
                if (record.OwnerSteamId != localSteamId)
                    ReleaseFollowing(record);
                Unpark(record);
            }
            _pickupRecords.Clear();
            _pickupIdByObject.Clear();
            _terminalPickupIds.Clear();
            _pendingSpawns.Clear();
            _pendingValueUpdates.Clear();
            _pendingFollows.Clear();
            _pendingDespawns.Clear();
            _nextPickupId = 0;
            _killSpawnStack.Clear();
            _currentKillSpawnKiller = 0;
            IsSpawningPrivateOrb = false;
            IsSpawningFromNetwork = false;
            IsProcessingNetworkDespawn = false;
            IsProcessingRemoteCollection = false;
            IsApplyingGlobalPickup = false;
        }

        #endregion
    }
}

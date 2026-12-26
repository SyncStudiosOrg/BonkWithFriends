using System;
using System.Collections.Generic;
using System.Diagnostics;
using Assets.Scripts.Actors.Enemies;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Steam;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Managers.Enemies;

public partial class RemoteEnemyManager
{
    private sealed class PendingSpawn
    {
        internal EnemySpawnedMessage Message;
        internal EnemyStateBatchMessage.EnemyState? Snapshot;
        internal float Hp;
    }

    // One entry per living enemy waiting to spawn. Removed right away when it's cancelled, so dead
    // enemies don't pile up.
    private readonly LinkedList<PendingSpawn> _spawnQueue = new();
    private readonly Dictionary<uint, LinkedListNode<PendingSpawn>> _pendingSpawns = new();
    private float _nextBacklogReport;

    internal void QueueSpawn(EnemySpawnedMessage message)
    {
        if (HasEnemy(message.EnemyId)) return;
        var pending = new PendingSpawn { Message = message, Hp = message.MaxHp };
        var node = _spawnQueue.AddLast(pending);
        _pendingSpawns.Add(message.EnemyId, node);

        var flags = (EEnemyFlag)message.Flags;
        // Boss setup and cinematics need the object right away.
        if (flags == EEnemyFlag.Boss || flags == EEnemyFlag.StageBoss
            || flags == EEnemyFlag.FinalBoss || flags == EEnemyFlag.SummonerMiniboss
            || flags == EEnemyFlag.AnyBoss)
            EnsureSpawned(message.EnemyId);
    }

    internal bool CancelPendingSpawn(uint id, int type, int flags)
    {
        if (!_pendingSpawns.TryGetValue(id, out var node)) return false;
        if (node.Value.Message.EnemyType != type || node.Value.Message.Flags != flags)
            return false;
        _pendingSpawns.Remove(id);
        _spawnQueue.Remove(node);
        EnemyTargetTracker.ClearEnemy(id);
        return true;
    }

    internal bool BufferDamage(uint id, int type, int flags, float hp)
    {
        if (!_pendingSpawns.TryGetValue(id, out var node)) return false;
        if (node.Value.Message.EnemyType != type || node.Value.Message.Flags != flags
            || !float.IsFinite(hp) || hp <= 0f) return false;
        node.Value.Hp = Mathf.Min(hp, node.Value.Message.MaxHp);
        return true;
    }

    internal void EnsureSpawned(uint id)
    {
        if (!_pendingSpawns.TryGetValue(id, out var node)) return;
        var pending = node.Value;
        _pendingSpawns.Remove(id);
        _spawnQueue.Remove(node);
        var msg = pending.Message;
        if (SteamNetworkManager.Mode != SteamNetworkMode.Client
            || !EnemyMessageStamp.IsCurrent(msg.SessionId, msg.RoundId)) return;

        // Use the newest position we got, not the old spawn position.
        if (pending.Snapshot is { } state)
        {
            msg.Position = new Vector3(Net.Quant.DPos(state.PosX), Net.Quant.DPos(state.PosY), Net.Quant.DPos(state.PosZ));
            msg.EulerAngles = new Vector3(0f, Net.Quant.DYaw(state.YawQuantized), 0f);
            msg.VelXZ = new Vector2(Net.Quant.DVel(state.VelX), Net.Quant.DVel(state.VelZ));
        }
        SpawnRemoteEnemy(id, msg.EnemyType, msg.Position, msg.EulerAngles, msg.VelXZ,
            msg.MaxHp, (EEnemyFlag)msg.Flags, msg.extraSizeMultiplier);
        ApplyTarget(id, msg.TargetSteamId);
        if (pending.Snapshot is { } snapshot)
            OnEnemyStateSnapshot(id, snapshot.PosX, snapshot.PosY, snapshot.PosZ,
                snapshot.YawQuantized, snapshot.VelX, snapshot.VelZ, snapshot.AngVelQuantized,
                snapshot.HpFraction, snapshot.ServerTime, snapshot.Seq);
        var enemy = GetEnemy(id);
        if (enemy)
        {
            enemy.hp = enemy.controlHp = enemy._hp_k__BackingField = pending.Hp;
        }
    }

    private void DrainSpawnQueue()
    {
        if (_spawnQueue.Count == 0 || SteamNetworkManager.Mode != SteamNetworkMode.Client) return;
        using var meter = Managers.Diagnostics.PerformanceDiagnostics.Measure("enemy.spawn-queue");
        int limit = Mathf.Clamp(Preferences.ClientEnemySpawnsPerFrame?.Value ?? 4, 1, 64);
        float milliseconds = Preferences.ClientEnemySpawnBudgetMs?.Value ?? 2f;
        if (!float.IsFinite(milliseconds)) milliseconds = 2f;
        milliseconds = Mathf.Clamp(milliseconds, 0.1f, 10f);
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < limit && _spawnQueue.First != null; i++)
        {
            uint id = _spawnQueue.First.Value.Message.EnemyId;
            try { EnsureSpawned(id); }
            catch (Exception ex) { ModLogger.Warning($"[SpawnBudget] Client could not instantiate queued enemy {id}.", ex); }
            // A single spawn can't be split up. Do at least one, then stop at the count or time
            // limit.
            if ((Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency >= milliseconds) break;
        }
        if (_spawnQueue.Count > 128 && Time.unscaledTime >= _nextBacklogReport)
        {
            _nextBacklogReport = Time.unscaledTime + 5f;
            ModLogger.Warning($"[SpawnBudget] Client enemy creation is behind the host: {_spawnQueue.Count} living enemies queued; limit={limit}/frame, budget={milliseconds:F1}ms. Incoming state is retained while waiting.");
        }
    }
}

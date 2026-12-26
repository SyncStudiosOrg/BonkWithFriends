using System;
using System.Collections.Generic;
using Megabonk.BonkWithFriends.Managers.Enemies;
using Megabonk.BonkWithFriends.Networking.Messages;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Networking.Messages.Client;
using Megabonk.BonkWithFriends.Networking.Steam;

namespace Megabonk.BonkWithFriends.Networking.Handlers;

// Collects enemy spawns, max HP changes, deaths and despawns into one message per frame. Any other
// message that can contain an enemy id flushes this first (FlushBefore), so an enemy is never
// mentioned before its spawn was sent.
//
// Main thread only. Messages sent from Steam's threads never mention enemies.
internal static class EnemyLifecycleReplication
{
    private static EnemyLifecycleBatchMessage _pending = new();
    private static EnemyLifecycleBatchMessage _spare = new();
    private static int _ownerThread = -1;

    // Where each enemy's spawn is in the list. Swarm enemies get more max HP right after InitEnemy,
    // and this lets us add that to the spawn.
    private static readonly Dictionary<uint, int> _pendingSpawnIndex = new();

    private static bool IsHost => SteamNetworkManager.Mode == SteamNetworkMode.Server;

    internal static void Queue(in EnemyLifecycleBatchMessage.Entry entry)
    {
        if (!IsHost) return;
        _ownerThread = Environment.CurrentManagedThreadId;

        ulong session = EnemyMessageStamp.SessionId;
        int round = EnemyMessageStamp.RoundId;
        if (_pending.Entries.Count > 0 && (_pending.SessionId != session || _pending.RoundId != round))
            Flush();
        _pending.SessionId = session;
        _pending.RoundId = round;

        _pending.Entries.Add(entry);
        if (entry.Kind == EnemyLifecycleBatchMessage.Kind.Spawned)
        {
            _pendingSpawnIndex[entry.EnemyId] = _pending.Entries.Count - 1;
        }
        else
        {
            // Something newer happened to this enemy, so don't change its spawn anymore.
            _pendingSpawnIndex.Remove(entry.EnemyId);
        }

        if (_pending.Entries.Count >= EnemyLifecycleBatchMessage.MaxEntries)
            Flush();
    }

    // Swarm enemies get more max HP right after InitEnemy. If the spawn hasn't been sent, change it
    // there instead of sending another event.
    internal static void QueueMaxHpUpdated(uint enemyId, int type, int flags, float maxHp, float hp)
    {
        if (!IsHost) return;

        if (hp >= maxHp
            && _pending.SessionId == EnemyMessageStamp.SessionId
            && _pending.RoundId == EnemyMessageStamp.RoundId
            && _pendingSpawnIndex.TryGetValue(enemyId, out int index)
            && index < _pending.Entries.Count)
        {
            var entry = _pending.Entries[index];
            if (entry.Kind == EnemyLifecycleBatchMessage.Kind.Spawned && entry.EnemyId == enemyId)
            {
                entry.MaxHp = maxHp;
                _pending.Entries[index] = entry;
                return;
            }
        }

        // The spawn was already sent or something newer happened, so send it separately.
        Queue(new EnemyLifecycleBatchMessage.Entry
        {
            Kind = EnemyLifecycleBatchMessage.Kind.MaxHpUpdated,
            EnemyId = enemyId,
            EnemyType = type,
            Flags = flags,
            MaxHp = maxHp,
            Hp = hp
        });
    }

    internal static void Flush()
    {
        if (_pending.Entries.Count == 0) return;
        using var meter = Managers.Diagnostics.PerformanceDiagnostics.Measure("enemy.lifecycle-flush");
        // Swap two buffers instead of allocating a new one. This runs at least once per frame.
        var batch = _pending;
        _pending = _spare;
        _spare = batch;
        _pending.Entries.Clear();
        _pendingSpawnIndex.Clear();

        if (!IsHost)
        {
            batch.Entries.Clear();
            return;
        }

        SteamNetworkServer.Instance?.BroadcastMessage(batch);
        // QueueBroadcast has already copied the entries.
        batch.Entries.Clear();
    }

    internal static void FlushBefore(MessageBase message)
    {
        if (_pending.Entries.Count == 0 || Environment.CurrentManagedThreadId != _ownerThread)
            return;
        if (message is EnemyLifecycleBatchMessage
            // These never contain an enemy id.
            or PickupSpawnedMessage or PickupValueUpdatedMessage or XpGainedMessage
            or GoldGainedMessage or EnemyStateBatchMessage or KeepAliveMessage
            or PlayerMovementMessage or PlayerStateMessage or AnimationStateMessage)
            return;
        Flush();
    }

    internal static void Clear()
    {
        _pending.Entries.Clear();
        _spare.Entries.Clear();
        _pendingSpawnIndex.Clear();
    }
}

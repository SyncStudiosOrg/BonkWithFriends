using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Models;
using Megabonk.BonkWithFriends.Networking.Steam;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Managers.Enemies;

// Targets, ids and tracking for the final boss orbs. Targets are queued so every machine agrees on
// them.
public class FinalBossOrbManager : IDisposable
{
    private class OrbInfo
    {
        public uint OrbId { get; set; }
        public ulong TargetId { get; set; }
        public GameObject GameObject { get; set; }
    }

    private readonly Dictionary<ulong, OrbInfo> _orbsById = new();
    // GameObject instance id -> orb id. The Object.Destroy prefix checks this for every destroyed
    // object, so it has to be fast and not allocate. Instance ids avoid Unity's slow ==.
    private readonly Dictionary<int, ulong> _orbIdByInstanceId = new();
    private readonly Queue<ulong> _queuedTargetIds = new();
    private readonly Queue<(ulong targetId, uint orbId)> _pendingOrbCreation = new();
    private readonly FinalBossOrbsUpdateMessage _orbUpdateMessage = new();
    private const float OrbUpdateInterval = 0.05f;
    private uint _nextOrbId = 0;
    private float _nextOrbUpdateTime;

    public void QueueNextTarget(ulong targetId)
    {
        _queuedTargetIds.Enqueue(targetId);
    }

    public void ClearQueueNextTarget()
    {
        _queuedTargetIds.Clear();
    }

    // Reserves the next target. Can be called several times before GetNextTargetAndOrbId.
    public (ulong targetId, uint orbId)? PeekNextTarget()
    {
        if (!_queuedTargetIds.TryPeek(out var targetId))
            return null;

        var orbId = ++_nextOrbId;
        _pendingOrbCreation.Enqueue((targetId, orbId));
        return (targetId, orbId);
    }

    public (ulong targetId, uint orbId)? GetNextTargetAndOrbId()
    {
        if (_pendingOrbCreation.TryDequeue(out var pending))
        {
            return pending;
        }

        return null;
    }

    public void SetOrbTarget(ulong targetId, GameObject target, uint orbId)
    {
        // This id was used before, so remove the old GameObject's entry.
        if (_orbsById.TryGetValue(orbId, out var previous) && previous.GameObject != null)
            _orbIdByInstanceId.Remove(previous.GameObject.GetInstanceID());

        _orbsById[orbId] = new OrbInfo
        {
            OrbId = orbId,
            TargetId = targetId,
            GameObject = target
        };

        if (target != null)
            _orbIdByInstanceId[target.GetInstanceID()] = orbId;
    }

    public void Dispose()
    {
        _orbsById.Clear();
        _orbIdByInstanceId.Clear();
        _queuedTargetIds.Clear();
        _pendingOrbCreation.Clear();
        _orbUpdateMessage.Orbs.Clear();
        _nextOrbId = 0;
        _nextOrbUpdateTime = 0f;
    }

    public bool ContainsOrb(GameObject go)
    {
        return go != null && _orbIdByInstanceId.ContainsKey(go.GetInstanceID());
    }

    public IEnumerable<BossOrbModel> GetAllOrbs()
    {
        return _orbsById.Values
            .Where(orb => orb.GameObject != null)
            .Select(orb => new BossOrbModel
            {
                Id = orb.OrbId,
                Position = orb.GameObject.transform.position
            });
    }

    public GameObject GetOrbById(uint id)
    {
        return _orbsById.TryGetValue(id, out var orb) ? orb.GameObject : null;
    }

    public ulong? RemoveOrb(GameObject go)
    {
        if (go == null)
            return null;

        int instanceId = go.GetInstanceID();
        if (!_orbIdByInstanceId.TryGetValue(instanceId, out ulong orbId))
            return null;

        _orbIdByInstanceId.Remove(instanceId);
        _orbsById.Remove(orbId);
        return orbId;
    }

    public ulong? GetTargetIdByReference(GameObject go)
    {
        if (go == null)
            return null;

        if (!_orbIdByInstanceId.TryGetValue(go.GetInstanceID(), out ulong orbId))
            return null;

        return _orbsById.TryGetValue(orbId, out var orb) ? orb.TargetId : null;
    }

    public void SendOrbUpdates()
    {
        if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
            return;

        if (_orbsById.Count == 0)
            return;

        float now = Time.unscaledTime;
        if (now < _nextOrbUpdateTime)
            return;
        _nextOrbUpdateTime = now + OrbUpdateInterval;

        var message = _orbUpdateMessage;
        message.Orbs.Clear();

        foreach (var orbInfo in _orbsById.Values)
        {
            if (orbInfo.GameObject != null)
            {
                message.Orbs.Add(new BossOrbModel
                {
                    Id = orbInfo.OrbId,
                    Position = orbInfo.GameObject.transform.position
                });
            }
        }

        if (message.Orbs.Count == 0)
            return;

        SteamNetworkServer.Instance?.BroadcastMessage(message);
    }
}

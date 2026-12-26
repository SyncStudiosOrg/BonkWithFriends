using System;
using System.Collections.Generic;
using Megabonk.BonkWithFriends.Networking.Messages;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Steamworks;

namespace Megabonk.BonkWithFriends.Networking.Steam;

// One queue per connection, so a slow player doesn't hold up the others.
internal sealed class NetworkSendQueue
{
    private sealed class Peer
    {
        internal readonly LinkedList<SteamNetworkMessage> Reliable = new();
        internal readonly Queue<(SteamNetworkMessage Message, long Time)> Realtime = new();
        internal readonly Dictionary<uint, (EnemyStateBatchMessage.EnemyState State, long Time)> States = new();
        internal CSteamID User;
        internal HSteamNetConnection Connection;
        internal ulong Session;
        internal int Round;
        internal long Bytes;
        internal long RetryAt;
        internal long BlockedSince;
        internal bool Closed;
    }

    private readonly object _gate = new();
    private readonly Dictionary<HSteamNetConnection, Peer> _peers = new();
    private readonly List<Peer> _rotation = new();
    private readonly List<uint> _stateIds = new(64);
    private int _cursor;
    private SteamNetworkMessage _cachedSnapshot;
    private readonly EnemyStateBatchMessage _cachedBatch = new();
    private readonly EnemyStateBatchMessage _buildBatch = new();
    // Fill packets by size, since a state is 9 to 16 bytes. Leaves room for the header and larger
    // id gaps, so it fits in one ~1.2 KB packet.
    private const int StateBytesPerPacket = 1050;
    private const int MaxStatesPerPacket = 128;
    // Most old entries to skip per packet, so a backlog can't cause a hitch.
    private const int MaxStatesVisitedPerPacket = 256;
    // The default 600 bytes would have to grow for these.
    private const int StatePacketBufferSize = 1200;
    private const long MaxReliableBytes = 4 * 1024 * 1024;
    // High enough that the byte limit counts first. A big swarm queues thousands of small messages.
    private const int MaxReliableMessages = 32768;
    // Connections we gave up on. Steam has no callback for closing our own side, so the owner has
    // to pick these up and clean up.
    private readonly Queue<(CSteamID User, HSteamNetConnection Connection)> _failed = new();

    private Peer GetPeer(CSteamID user, HSteamNetConnection connection)
    {
        if (_peers.TryGetValue(connection, out var peer)) return peer;
        peer = new Peer { User = user, Connection = connection };
        _peers.Add(connection, peer); _rotation.Add(peer);
        return peer;
    }

    internal void Enqueue(SteamNetworkMessage message)
    {
        lock (_gate)
        {
            var peer = GetPeer(message.SteamUserId, message.SteamNetConnectionHandle);
            if (peer.Closed) { message.Dispose(); return; }
            if ((message.SendFlags & MessageSendFlags.Reliable) != 0)
            {
                if (peer.Bytes + message.GetLength() > MaxReliableBytes || peer.Reliable.Count >= MaxReliableMessages)
                {
                    message.Dispose(); Fail(peer, "reliable queue exceeded its bounded capacity"); return;
                }
                peer.Reliable.AddLast(message); peer.Bytes += message.GetLength();
            }
            else
            {
                if (peer.Realtime.Count >= 64) peer.Realtime.Dequeue().Message.Dispose();
                peer.Realtime.Enqueue((message, Environment.TickCount64));
            }
        }
    }

    internal void EnqueueSnapshot(EnemyStateBatchMessage batch, CSteamID user, HSteamNetConnection connection)
    {
        lock (_gate)
        {
            var peer = GetPeer(user, connection);
            if (peer.Closed) return;
            if (peer.Session != batch.SessionId || peer.Round != batch.RoundId)
            {
                peer.States.Clear(); peer.Session = batch.SessionId; peer.Round = batch.RoundId;
            }
            long now = Environment.TickCount64;
            foreach (var state in batch.States)
                if (peer.States.Count < 32768 || peer.States.ContainsKey(state.EnemyId))
                    peer.States[state.EnemyId] = (state, now);
        }
    }

    internal bool TryDequeue(out SteamNetworkMessage message)
    {
        lock (_gate)
        {
            message = null;
            long now = Environment.TickCount64;
            for (int i = 0; i < _rotation.Count; i++)
            {
                if (_cursor >= _rotation.Count) _cursor = 0;
                var peer = _rotation[_cursor++];
                if (peer.Closed || now < peer.RetryAt) continue;
                if (peer.Reliable.First != null)
                {
                    message = peer.Reliable.First.Value; peer.Reliable.RemoveFirst();
                    peer.Bytes -= message.GetLength(); return true;
                }
                while (peer.Realtime.Count > 0)
                {
                    var entry = peer.Realtime.Dequeue();
                    if (now - entry.Time > 250) { entry.Message.Dispose(); continue; }
                    message = entry.Message; return true;
                }
                if (peer.States.Count == 0) continue;
                var batch = _buildBatch;
                batch.States.Clear();
                batch.SessionId = peer.Session;
                batch.RoundId = peer.Round;
                _stateIds.Clear();
                int stateBytes = 0;
                foreach (var entry in peer.States)
                {
                    if (now - entry.Value.Time <= 500)
                    {
                        // Doesn't fit, so it stays for the next packet.
                        int size = EnemyStateBatchMessage.EstimateSize(entry.Value.State);
                        if (batch.States.Count > 0 && stateBytes + size > StateBytesPerPacket) break;
                        stateBytes += size;
                        batch.States.Add(entry.Value.State);
                    }
                    _stateIds.Add(entry.Key);
                    if (batch.States.Count >= MaxStatesPerPacket || _stateIds.Count >= MaxStatesVisitedPerPacket) break;
                }
                foreach (uint id in _stateIds) peer.States.Remove(id);
                if (batch.States.Count == 0) continue;
                // The format needs id order. It also means players with the same states can share
                // the same bytes.
                batch.SortStates();
                // Players usually get the same states, so reuse the serialized bytes. A slow player
                // with other states gets their own.
                bool matches = _cachedSnapshot != null && _cachedBatch.SessionId == batch.SessionId
                    && _cachedBatch.RoundId == batch.RoundId && _cachedBatch.States.Count == batch.States.Count;
                for (int j = 0; matches && j < batch.States.Count; j++)
                    matches = _cachedBatch.States[j].EnemyId == batch.States[j].EnemyId
                        && _cachedBatch.States[j].ServerTime == batch.States[j].ServerTime;
                if (!matches)
                {
                    using var meter = Managers.Diagnostics.PerformanceDiagnostics.Measure("enemy.state-serialize");
                    _cachedSnapshot?.Dispose(); _cachedSnapshot = null;
                    var serialized = SteamNetworkMessage.Rent(peer.User, peer.Connection,
                        MessageType.EnemyStateBatch, MessageSendFlags.UnreliableNoDelay, StatePacketBufferSize);
                    try { serialized.Serialize(batch); }
                    catch { serialized.Dispose(); throw; }
                    _cachedSnapshot = serialized;
                    _cachedBatch.SessionId = batch.SessionId; _cachedBatch.RoundId = batch.RoundId;
                    _cachedBatch.States.Clear(); _cachedBatch.States.AddRange(batch.States);
                }
                message = _cachedSnapshot.CreateForRecipient(peer.User, peer.Connection);
                return true;
            }
            return false;
        }
    }

    // Only when Steam refused the message.
    internal void Retry(SteamNetworkMessage message)
    {
        lock (_gate)
        {
            var peer = GetPeer(message.SteamUserId, message.SteamNetConnectionHandle);
            long now = Environment.TickCount64;
            if (peer.Closed) { message.Dispose(); return; }
            if (peer.BlockedSince == 0)
            {
                peer.BlockedSince = now;
                ModLogger.Warning($"[NetworkBackpressure] Transport congested for {peer.User}; type={message.Type}, reliableBytes={peer.Bytes}, reliableMessages={peer.Reliable.Count}. Reliable messages remain ordered and retry after 50 ms; obsolete motion is replaced.");
            }
            if (now - peer.BlockedSince >= 5000)
            {
                message.Dispose(); Fail(peer, "transport remained congested for five seconds"); return;
            }
            peer.RetryAt = now + 50;
            if ((message.SendFlags & MessageSendFlags.Reliable) != 0)
            {
                peer.Reliable.AddFirst(message); peer.Bytes += message.GetLength();
            }
            else message.Dispose(); // newer data is coming, so don't resend this
        }
    }

    internal void Accepted(SteamNetworkMessage message)
    {
        lock (_gate)
            if (_peers.TryGetValue(message.SteamNetConnectionHandle, out var peer))
                peer.BlockedSince = peer.RetryAt = 0;
    }

    private static void Release(Peer peer)
    {
        foreach (var message in peer.Reliable) message.Dispose();
        peer.Reliable.Clear(); peer.Bytes = 0;
        while (peer.Realtime.Count > 0) peer.Realtime.Dequeue().Message.Dispose();
        peer.States.Clear();
    }

    private void Fail(Peer peer, string reason)
    {
        if (peer.Closed) return;
        peer.Closed = true; Release(peer);
        ModLogger.Error($"[NetworkBackpressure] Closing connection to {peer.User}: {reason}. Reliable events were not silently discarded while continuing the session.");
        SteamNetworkingSockets.CloseConnection(peer.Connection, 0, "Network failure: " + reason, false);
        _failed.Enqueue((peer.User, peer.Connection));
    }

    // A reliable message couldn't be sent, so the two sides would no longer agree.
    internal void FailConnection(SteamNetworkMessage message, string reason)
    {
        lock (_gate)
            Fail(GetPeer(message.SteamUserId, message.SteamNetConnectionHandle), reason);
    }

    // Call it outside the send loop, since the cleanup destroys the client.
    internal bool TryTakeFailed(out CSteamID user, out HSteamNetConnection connection)
    {
        lock (_gate)
        {
            bool found = _failed.TryDequeue(out var failed);
            user = failed.User;
            connection = failed.Connection;
            return found;
        }
    }

    internal void RemoveConnection(HSteamNetConnection connection)
    {
        lock (_gate)
        {
            if (!_peers.Remove(connection, out var peer)) return;
            peer.Closed = true; Release(peer);
            int index = _rotation.IndexOf(peer);
            _rotation.RemoveAt(index);
            if (index < _cursor) _cursor--;
        }
    }

    internal void Clear()
    {
        lock (_gate)
        {
            foreach (var peer in _rotation) Release(peer);
            _peers.Clear(); _rotation.Clear(); _failed.Clear(); _cursor = 0;
            _cachedSnapshot?.Dispose(); _cachedSnapshot = null; _cachedBatch.States.Clear();
            _buildBatch.States.Clear();
        }
    }
}

using System;
using Megabonk.BonkWithFriends.Networking.Messages;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Messages.Client;
using Megabonk.BonkWithFriends.Networking.Steam;
using Steamworks;

namespace Megabonk.BonkWithFriends.Networking.Handlers;

// Pickup messages waiting to be sent. Main thread. Sent early when the receiver changes, so private
// XP stays private.
internal static class PickupReplication
{
    private static PickupBatchMessage _pending = new(), _spare = new();
    private static ulong _recipient;
    private static SteamNetworkMode _role;
    private static int _ownerThread;

    internal static void Queue(in PickupBatchMessage.Entry entry, ulong sessionId, int roundId, ulong recipient = 0)
    {
        var role = SteamNetworkManager.Mode;
        if (role == SteamNetworkMode.None || sessionId == 0 || roundId <= 0) return;
        if (_pending.Entries.Count > 0 && (_recipient != recipient || _role != role
            || _pending.SessionId != sessionId || _pending.RoundId != roundId)) Flush();
        _ownerThread = Environment.CurrentManagedThreadId;
        _recipient = recipient;
        _role = role;
        _pending.SessionId = sessionId;
        _pending.RoundId = roundId;
        _pending.Entries.Add(entry);
        if (_pending.Entries.Count == PickupBatchMessage.MaxEntries) Flush();
    }
    internal static void Flush()
    {
        if (_pending.Entries.Count == 0) return;
        var batch = _pending;
        _pending = _spare;
        _spare = batch;
        _pending.Entries.Clear();
        try
        {
            if (_role != SteamNetworkManager.Mode) return;
            if (_role == SteamNetworkMode.Server)
            {
                if (_recipient == 0) SteamNetworkServer.Instance?.BroadcastMessage(batch);
                else SteamNetworkServer.Instance?.SendMessage(batch, new CSteamID(_recipient));
            }
            else if (_role == SteamNetworkMode.Client) SteamNetworkClient.Instance?.SendMessage(batch);
        }
        finally { batch.Entries.Clear(); }
    }
    internal static void FlushBefore(MessageBase message)
    {
        if (_pending.Entries.Count == 0 || Environment.CurrentManagedThreadId != _ownerThread) return;
        // These don't depend on pickups, so they don't need to wait for them.
        if (message is PickupBatchMessage or EnemyLifecycleBatchMessage or EnemyDamageBatchMessage
            or EnemyStateBatchMessage or XpGainedMessage or GoldGainedMessage or KeepAliveMessage
            or PlayerMovementMessage or PlayerStateMessage or AnimationStateMessage) return;
        Flush();
    }
    internal static void Clear()
    {
        _pending.Entries.Clear();
        _spare.Entries.Clear();
        _recipient = 0;
        _role = SteamNetworkMode.None;
        _ownerThread = 0;
    }
}

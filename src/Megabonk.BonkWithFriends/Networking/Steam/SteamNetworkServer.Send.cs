using System;
using Megabonk.BonkWithFriends.Networking.Messages;
using Steamworks;
using Megabonk.BonkWithFriends.Networking.Messages.Server;

namespace Megabonk.BonkWithFriends.Networking.Steam;

internal sealed partial class SteamNetworkServer {
    private bool CanQueueMessages => IsListening &&
        _steamListenSocketHandle != HSteamListenSocket.Invalid &&
        _steamNetPollGroupHandle != HSteamNetPollGroup.Invalid;

    internal void SendMessage<TMsg>(TMsg tMsg, CSteamID steamUserId,
        HSteamNetConnection steamNetConnectionHandle = default) where TMsg : MessageBase {
        Handlers.EnemyLifecycleReplication.FlushBefore(tMsg);
        Handlers.PickupReplication.FlushBefore(tMsg);
        lock (_syncRoot) {
            if (!CanQueueMessages || steamUserId == CSteamID.Nil) return;
            if (steamNetConnectionHandle == HSteamNetConnection.Invalid &&
                !_connections.TryGetValue(steamUserId, out steamNetConnectionHandle)) return;

            var (type, flags) = _networkMessageDispatcher.GetMessageTypeAndSendFlags(tMsg.GetType());
            SteamNetworkMessage queued = null;
            try {
                queued = SteamNetworkMessage.Rent(steamUserId, steamNetConnectionHandle, type, flags);
                queued.Serialize(tMsg);
                _steamNetworkMessageSendQueue.Enqueue(queued);
                queued = null; // the queue disposes it
            } catch (Exception ex) {
                ModLogger.Error($"[SendMessage] Failed to queue {typeof(TMsg).Name}.", ex);
            } finally {
                queued?.Dispose();
            }
        }
    }

    internal void BroadcastMessage<TMsg>(TMsg tMsg) where TMsg : MessageBase {
        QueueBroadcast(tMsg, false, default, default);
    }

    internal void BroadcastMessageExcept<TMsg>(TMsg tMsg, CSteamID excludedSteamUserId,
        HSteamNetConnection excludedSteamNetConnectionHandle = default) where TMsg : MessageBase {
        QueueBroadcast(tMsg, true, excludedSteamUserId, excludedSteamNetConnectionHandle);
    }

    private void QueueBroadcast<TMsg>(TMsg message, bool excludePeer, CSteamID excludedUser,
        HSteamNetConnection excludedConnection) where TMsg : MessageBase {
        // Enemy spawns and deaths have to go out before anything that mentions them.
        Handlers.EnemyLifecycleReplication.FlushBefore(message);
        Handlers.PickupReplication.FlushBefore(message);
        lock (_syncRoot) {
            if (!CanQueueMessages || _connections.Count == 0) return;
            if (excludePeer) {
                if (excludedUser == CSteamID.Nil) return;
                if (excludedConnection == HSteamNetConnection.Invalid &&
                    !_connections.TryGetValue(excludedUser, out excludedConnection)) return;
            }

            if (message is EnemyStateBatchMessage snapshot) {
                foreach (var peer in _connections) {
                    if (excludePeer && (peer.Key == excludedUser || peer.Value == excludedConnection)) continue;
                    _steamNetworkMessageSendQueue.EnqueueSnapshot(snapshot, peer.Key, peer.Value);
                }
                return;
            }
            var (type, flags) = _networkMessageDispatcher.GetMessageTypeAndSendFlags(message.GetType());
            SteamNetworkMessage serialized = null;
            try {
                foreach (var peer in _connections) {
                    if (excludePeer && (peer.Key == excludedUser || peer.Value == excludedConnection))
                        continue;

                    // Only serialize if someone gets it. Finish before queueing, so an error can't
                    // leave it sent to only some players.
                    if (serialized == null) {
                        serialized = SteamNetworkMessage.Rent(peer.Key, peer.Value, type, flags);
                        serialized.Serialize(message);
                    }

                    SteamNetworkMessage queued = null;
                    try {
                        queued = serialized.CreateForRecipient(peer.Key, peer.Value);
                        _steamNetworkMessageSendQueue.Enqueue(queued);
                        queued = null;
                    } catch (Exception ex) {
                        ModLogger.Error($"[QueueBroadcast] Failed to queue {typeof(TMsg).Name} for {peer.Key}.", ex);
                    } finally {
                        queued?.Dispose();
                    }
                }
            } catch (Exception ex) {
                ModLogger.Error($"[QueueBroadcast] Failed to serialize {typeof(TMsg).Name}.", ex);
            } finally {
                // The receivers keep the bytes alive after this.
                serialized?.Dispose();
            }
        }
    }

    private void ClearPendingMessages() {
        lock (_syncRoot) {
            // Senders use the same lock, so nothing can be queued after this.
            IsListening = false;
            _steamNetworkMessageSendQueue.Clear();
            ReleasePendingReceives();
        }
    }
}

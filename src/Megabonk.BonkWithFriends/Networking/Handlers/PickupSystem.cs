using Megabonk.BonkWithFriends.Managers;
using Megabonk.BonkWithFriends.Networking.Messages;
using Megabonk.BonkWithFriends.Networking.Messages.Client;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Networking.Steam;

namespace Megabonk.BonkWithFriends.Systems
{
    public static class PickupSystem
    {
        // Reused. The handlers copy what they need, so nobody keeps these.
        private static readonly PickupSpawnedMessage _spawnedScratch = new();
        private static readonly PickupValueUpdatedMessage _valueScratch = new();
        private static readonly WantToStartFollowingPickupMessage _followRequestScratch = new();
        private static readonly PickupCollectedMessage _collectedScratch = new();
        private static readonly PickupFollowingPlayerMessage _followingScratch = new();
        private static readonly PickupDespawnedMessage _despawnedScratch = new();
        private static readonly PickupBatchMessage _batchScratch = new();

        [NetworkMessageHandler(MessageType.PickupBatch)]
        private static void HandlePickupBatch(SteamNetworkMessage message)
        {
            var role = SteamNetworkManager.Mode;
            if (role == SteamNetworkMode.None) return;
            var batch = _batchScratch;
            message.Deserialize(batch);
            var pickups = MatchContext.Current?.Pickups;
            if (pickups?.IsCurrentRound(batch.SessionId, batch.RoundId) != true) return;
            // Check the whole batch first. Clients may only send requests, not spawns, collectors,
            // values or effects.
            foreach (var entry in batch.Entries)
            {
                bool request = entry.Kind is PickupBatchMessage.Kind.Collected or PickupBatchMessage.Kind.FollowRequested;
                if (request != (role == SteamNetworkMode.Server)) return;
            }
            foreach (var entry in batch.Entries)
            {
                switch (entry.Kind)
                {
                    case PickupBatchMessage.Kind.Spawned:
                        pickups.QueuePickupSpawn(entry.PickupId, entry.EPickup, entry.Position, entry.Value, entry.PlayerId); break;
                    case PickupBatchMessage.Kind.ValueUpdated:
                        pickups.QueuePickupValueUpdated(entry.PickupId, entry.Value); break;
                    case PickupBatchMessage.Kind.Following:
                        pickups.QueuePickupFollowing(entry.PickupId, entry.PlayerId); break;
                    case PickupBatchMessage.Kind.Despawned:
                        pickups.QueueRemotePickupDespawn(entry.PickupId, entry.ApplyGlobalEffect); break;
                    case PickupBatchMessage.Kind.Collected:
                        pickups.TryConfirmPickupCollected(entry.PickupId, message.SteamUserId.m_SteamID); break;
                    case PickupBatchMessage.Kind.FollowRequested:
                        if (!pickups.TryStartFollowingFromClient(entry.PickupId, message.SteamUserId.m_SteamID))
                            ModLogger.Msg($"[PickupSystem] Rejected follow request for pickup {entry.PickupId} from {message.SteamUserId}");
                        break;
                }
            }
        }

        [NetworkMessageHandler(MessageType.PickupSpawned)]
        private static void HandlePickupSpawned(SteamNetworkMessage message)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
                return;

            var msg = _spawnedScratch;
            message.Deserialize(msg);
            var pickups = MatchContext.Current?.Pickups;
            if (pickups?.IsCurrentRound(msg.SessionId, msg.RoundId) == true)
                pickups.HandlePickupSpawn(msg);
        }

        [NetworkMessageHandler(MessageType.PickupValueUpdated)]
        private static void HandlePickupValueUpdated(SteamNetworkMessage message)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
                return;

            var msg = _valueScratch;
            message.Deserialize(msg);
            var pickups = MatchContext.Current?.Pickups;
            if (pickups?.IsCurrentRound(msg.SessionId, msg.RoundId) == true)
                pickups.QueuePickupValueUpdated(msg);
        }

        [NetworkMessageHandler(MessageType.WantToStartFollowingPickup)]
        private static void HandleWantToStartFollowingPickup(SteamNetworkMessage message)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return;

            var msg = _followRequestScratch;
            message.Deserialize(msg);
            ulong collectorSteamId = message.SteamUserId.m_SteamID;

            var pickups = MatchContext.Current?.Pickups;
            bool approved = pickups?.IsCurrentRound(msg.SessionId, msg.RoundId) == true
                && pickups.TryStartFollowingFromClient(msg.PickupId, collectorSteamId);
            if (!approved)
            {
                ModLogger.Msg($"[PickupSystem] Rejected follow request for pickup {msg.PickupId} from {collectorSteamId}");
            }
        }

        [NetworkMessageHandler(MessageType.PickupCollected)]
        private static void HandlePickupCollected(SteamNetworkMessage message)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return;

            var msg = _collectedScratch;
            message.Deserialize(msg);
            var pickups = MatchContext.Current?.Pickups;
            if (pickups?.IsCurrentRound(msg.SessionId, msg.RoundId) == true)
                pickups.TryConfirmPickupCollected(msg.PickupId, message.SteamUserId.m_SteamID);
        }

        [NetworkMessageHandler(MessageType.PickupFollowingPlayer)]
        private static void HandlePickupFollowingPlayer(SteamNetworkMessage message)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
                return;

            var msg = _followingScratch;
            message.Deserialize(msg);
            var pickups = MatchContext.Current?.Pickups;
            if (pickups?.IsCurrentRound(msg.SessionId, msg.RoundId) == true)
                pickups.QueuePickupFollowing(msg);
        }

        [NetworkMessageHandler(MessageType.PickupDespawned)]
        private static void HandlePickupDespawned(SteamNetworkMessage message)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
                return;

            var msg = _despawnedScratch;
            message.Deserialize(msg);
            var pickups = MatchContext.Current?.Pickups;
            if (pickups?.IsCurrentRound(msg.SessionId, msg.RoundId) == true)
                pickups.QueueRemotePickupDespawn(msg.PickupId, msg.ApplyGlobalEffect);
        }
    }
}

using Megabonk.BonkWithFriends.Managers;
using Megabonk.BonkWithFriends.Networking.Messages;
using Megabonk.BonkWithFriends.Networking.Messages.Client;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Steam;

namespace Megabonk.BonkWithFriends.Networking.Handlers
{
    public static class SpawnSyncSystem
    {
        [NetworkMessageHandler(MessageType.PlayerReadyForSpawn)]
        private static void HandlePlayerReady(SteamNetworkMessage message)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return;

            var msg = message.Deserialize<PlayerReadyForSpawnMessage>();
            MatchContext.Current?.SpawnSync.OnClientReadyForSpawn(message.SteamUserId.m_SteamID, msg.SessionId, msg.RoundId);
        }

        [NetworkMessageHandler(MessageType.AllPlayersReadyForSpawn)]
        private static void HandleAllPlayersReady(SteamNetworkMessage message)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
                return;

            var msg = message.Deserialize<AllPlayersReadyForSpawnMessage>();
            MatchContext.Current?.SpawnSync.OnAllPlayersReadyReceived(msg.SessionId, msg.RoundId);
        }

        [NetworkMessageHandler(MessageType.ServerReadyForSpawnSync)]
        private static void HandleServerSyncStart(SteamNetworkMessage message)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
                return;

            var msg = message.Deserialize<ServerReadyForSpawnSyncMessage>();
            MatchContext.Current?.SpawnSync.OnServerSyncStartReceived(msg.SessionId, msg.RoundId);
        }
    }
}

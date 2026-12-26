using Megabonk.BonkWithFriends.Networking.Messages;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Networking.Steam;
using Megabonk.BonkWithFriends.Managers;
using Megabonk.BonkWithFriends.Managers.Server;
using Megabonk.BonkWithFriends.Networking.Messages.Client;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Systems
{
    public static class NetworkTimeSystem
    {
        [NetworkMessageHandler(MessageType.TimeSyncRequest)]
        private static void HandleTimeSyncRequest(SteamNetworkMessage message)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server) return;

            var req = message.Deserialize<TimeSyncRequestMessage>();

            var response = new TimeSyncResponseMessage
            {
                ClientSendTime = req.ClientSendTime,
                ServerReceiveTime = Time.unscaledTime
            };

            SteamNetworkServer.Instance.SendMessage(response, message.SteamUserId);
        }

        [NetworkMessageHandler(MessageType.TimeSyncResponse)]
        private static void HandleTimeSyncResponse(SteamNetworkMessage message)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client) return;

            var resp = message.Deserialize<TimeSyncResponseMessage>();

            Managers.MatchContext.Current?.TimeSync.ProcessTimeSyncResponse(resp.ServerReceiveTime, resp.ClientSendTime);
        }
    }
}

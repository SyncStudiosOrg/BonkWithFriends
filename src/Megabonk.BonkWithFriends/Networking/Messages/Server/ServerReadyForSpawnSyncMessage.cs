using Megabonk.BonkWithFriends.IO;
using Megabonk.BonkWithFriends.Networking.Messages;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server
{
    // The server is waiting for this round. Clients only send PlayerReadyForSpawn after this.
    [NetworkMessage(MessageType.ServerReadyForSpawnSync, MessageSendFlags.ReliableNoNagle)]
    internal sealed class ServerReadyForSpawnSyncMessage : MessageBase
    {
        public ulong SessionId { get; set; }
        public int RoundId { get; set; }

        public override void Serialize(NetworkWriter writer)
        {
            writer.Write(SessionId);
            writer.Write(RoundId);
        }

        public override void Deserialize(NetworkReader reader)
        {
            SessionId = reader.ReadUInt64();
            RoundId = reader.ReadInt32();
        }
    }
}

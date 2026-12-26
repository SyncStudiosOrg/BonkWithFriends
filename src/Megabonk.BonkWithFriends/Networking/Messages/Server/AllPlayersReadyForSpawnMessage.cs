using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

[NetworkMessage(MessageType.AllPlayersReadyForSpawn, MessageSendFlags.ReliableNoNagle)]
internal sealed class AllPlayersReadyForSpawnMessage : MessageBase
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

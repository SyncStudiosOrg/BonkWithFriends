using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Client;

[NetworkMessage(MessageType.FinalBossStateRequest, MessageSendFlags.ReliableNoNagle)]
internal sealed class FinalBossStateRequestMessage : MessageBase
{
    internal ulong SessionId;
    internal int RoundId;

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

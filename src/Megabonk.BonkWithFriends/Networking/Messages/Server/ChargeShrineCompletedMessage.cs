using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

[NetworkMessage(MessageType.ChargeShrineCompleted, MessageSendFlags.ReliableNoNagle)]
internal sealed class ChargeShrineCompletedMessage : MessageBase
{
    internal ulong SessionId;
    internal int RoundId, ShrineId;
    internal bool Golden;

    public override void Serialize(NetworkWriter writer)
    {
        writer.Write(SessionId); writer.Write(RoundId); writer.Write(ShrineId); writer.Write(Golden);
    }

    public override void Deserialize(NetworkReader reader)
    {
        SessionId = reader.ReadUInt64(); RoundId = reader.ReadInt32();
        ShrineId = reader.ReadInt32(); Golden = reader.ReadBoolean();
    }
}

using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Shared;

[NetworkMessage(MessageType.GoldGained, MessageSendFlags.ReliableNoNagle)]
internal sealed class GoldGainedMessage : MessageBase
{
    internal ulong SessionId { get; set; }
    internal int RoundId { get; set; }
    internal ulong Origin { get; set; }
    internal ulong Sequence { get; set; }
    internal float Amount { get; set; }

    public override void Serialize(NetworkWriter writer)
    {
        writer.Write(SessionId);
        writer.Write(RoundId);
        writer.Write(Origin);
        writer.Write(Sequence);
        writer.Write(Amount);
    }

    public override void Deserialize(NetworkReader reader)
    {
        SessionId = reader.ReadUInt64();
        RoundId = reader.ReadInt32();
        Origin = reader.ReadUInt64();
        Sequence = reader.ReadUInt64();
        Amount = reader.ReadSingle();
    }
}

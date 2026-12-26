using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

[NetworkMessage(MessageType.PickupValueUpdated, MessageSendFlags.ReliableNoNagle)]
internal sealed class PickupValueUpdatedMessage : MessageBase
{
    internal int PickupId { get; set; }
    internal int Value { get; set; }
    internal ulong SessionId { get; set; }
    internal int RoundId { get; set; }

    public override void Serialize(NetworkWriter writer)
    {
        writer.Write(PickupId);
        writer.Write(Value);
        writer.Write(SessionId);
        writer.Write(RoundId);
    }

    public override void Deserialize(NetworkReader reader)
    {
        PickupId = reader.ReadInt32();
        Value = reader.ReadInt32();
        SessionId = reader.ReadUInt64();
        RoundId = reader.ReadInt32();
    }
}

using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

[NetworkMessage(MessageType.PickupFollowingPlayer, MessageSendFlags.ReliableNoNagle)]
internal sealed class PickupFollowingPlayerMessage : MessageBase {
    internal int PickupId { get; set; }
    internal ulong CollectorSteamId { get; set; }
    internal ulong SessionId { get; set; }
    internal int RoundId { get; set; }

    public override void Serialize(NetworkWriter writer) {
        writer.Write(PickupId);
        writer.Write(CollectorSteamId);
        writer.Write(SessionId);
        writer.Write(RoundId);
    }

    public override void Deserialize(NetworkReader reader) {
        PickupId = reader.ReadInt32();
        CollectorSteamId = reader.ReadUInt64();
        SessionId = reader.ReadUInt64();
        RoundId = reader.ReadInt32();
    }
}

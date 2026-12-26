using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

[NetworkMessage(MessageType.PickupDespawned, MessageSendFlags.ReliableNoNagle)]
internal sealed class PickupDespawnedMessage : MessageBase {
    internal int PickupId { get; set; }
    internal bool ApplyGlobalEffect { get; set; }
    internal ulong SessionId { get; set; }
    internal int RoundId { get; set; }

    public override void Serialize(NetworkWriter writer) {
        writer.Write(PickupId);
        writer.Write(ApplyGlobalEffect);
        writer.Write(SessionId);
        writer.Write(RoundId);
    }
    public override void Deserialize(NetworkReader reader) {
        PickupId = reader.ReadInt32();
        ApplyGlobalEffect = reader.ReadBoolean();
        SessionId = reader.ReadUInt64();
        RoundId = reader.ReadInt32();
    }
}

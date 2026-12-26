using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Shared;

// What kind of portal was used. Sent with the id, so a client that never registered the object can
// still find it (SpawnedObjectManager.ResolveFinalInteractable). Only works for the final boss
// teleport and the win portal, the others are just for logging.
internal enum PortalKind : byte
{
    None = 0,
    Portal,
    PortalFinal,
    GhostBossLeave,
    BossSpawnerFinal
}

[NetworkMessage(MessageType.InteractableUsed, MessageSendFlags.ReliableNoNagle)]
internal sealed class InteractableUsedMessage : MessageBase {
    internal ulong PlayerSteamId { get; set; }

    internal int ObjectId { get; set; }

    // None for normal interactables. The sender already knows this, so the receiver doesn't need
    // the object.
    internal PortalKind Kind { get; set; }

    public override void Serialize(NetworkWriter writer) {
        writer.Write(PlayerSteamId);
        writer.Write(ObjectId);
        writer.Write((byte)Kind);
    }

    public override void Deserialize(NetworkReader reader) {
        PlayerSteamId = reader.ReadUInt64();
        ObjectId = reader.ReadInt32();
        Kind = (PortalKind)reader.ReadByte();
    }
}

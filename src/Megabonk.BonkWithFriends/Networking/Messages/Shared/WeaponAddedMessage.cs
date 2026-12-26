using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Shared;

// A player got a new weapon. Only needed for auras: projectile weapons show up with their first
// attack, but auras never attack. A client sends its own id, 0 means it's the host's own.
[NetworkMessage(MessageType.WeaponAdded, MessageSendFlags.ReliableNoNagle)]
internal sealed class WeaponAddedMessage : MessageBase {
    internal ulong SteamUserId { get; set; }
    internal int WeaponType { get; set; }
    // The owner's final aura size. It depends on their stats, so we can't calculate it here.
    internal float AuraScale { get; set; }
    // Aegis only: the owner's max shields, 0 = not sent.
    internal int ShieldCount { get; set; }

    public override void Serialize(NetworkWriter writer) {
        writer.Write(SteamUserId);
        writer.Write(WeaponType);
        writer.Write(AuraScale);
        writer.Write(ShieldCount);
    }

    public override void Deserialize(NetworkReader reader) {
        SteamUserId = reader.ReadUInt64();
        WeaponType = reader.ReadInt32();
        AuraScale = reader.ReadSingle();
        ShieldCount = reader.ReadInt32();
    }
}

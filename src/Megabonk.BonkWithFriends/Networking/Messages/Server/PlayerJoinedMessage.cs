using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

[NetworkMessage(MessageType.PlayerJoined, MessageSendFlags.ReliableNoNagle)]
internal sealed class PlayerJoinedMessage : MessageBase {
    internal ulong SteamUserId { get; set; }
    internal int Character { get; set; }

    public override void Serialize(NetworkWriter writer) {
        writer.Write(SteamUserId);
        writer.Write(Character);
    }

    public override void Deserialize(NetworkReader reader) {
        SteamUserId = reader.ReadUInt64();
        Character = reader.ReadInt32();
    }
}
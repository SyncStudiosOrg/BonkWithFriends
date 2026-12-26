using Megabonk.BonkWithFriends.IO;

using System.Collections.Generic;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

[NetworkMessage(MessageType.HostWelcome, MessageSendFlags.ReliableNoNagle)]
internal sealed class HostWelcomeMessage : MessageBase {
    internal struct PlayerInfo {
        internal ulong SteamUserId;
        internal int Character;
    }

    internal List<PlayerInfo> ExistingPlayers { get; set; } = new();

    public override void Serialize(NetworkWriter writer) {
        writer.Write((ushort)ExistingPlayers.Count);
        foreach (var player in ExistingPlayers) {
            writer.Write(player.SteamUserId);
            writer.Write(player.Character);
        }
    }

    public override void Deserialize(NetworkReader reader) {
        ExistingPlayers.Clear();
        var count = reader.ReadUInt16();
        for (int i = 0; i < count; i++) {
            ExistingPlayers.Add(new PlayerInfo {
                SteamUserId = reader.ReadUInt64(),
                Character = reader.ReadInt32()
            });
        }
    }
}
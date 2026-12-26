using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

// The host starts the match with exactly these settings. They used to come from the lobby data,
// which could arrive after the ready signal, and then clients started on the wrong tier.
[NetworkMessage(MessageType.GameStarted, MessageSendFlags.ReliableNoNagle)]
internal sealed class GameStartedMessage : MessageBase {
    internal int Map { get; set; }
    internal int Tier { get; set; }
    internal int Seed { get; set; }
    internal string ChallengeName { get; set; }
    // Host settings for the whole match, see Managers.ChestSharing.
    internal bool SharedChests { get; set; }
    internal float ChestPricePerExtraPlayer { get; set; }

    public override void Serialize(NetworkWriter writer) {
        writer.Write(Map);
        writer.Write(Tier);
        writer.Write(Seed);
        writer.Write(ChallengeName ?? string.Empty);
        writer.Write(SharedChests);
        writer.Write(ChestPricePerExtraPlayer);
    }

    public override void Deserialize(NetworkReader reader) {
        Map = reader.ReadInt32();
        Tier = reader.ReadInt32();
        Seed = reader.ReadInt32();
        ChallengeName = reader.ReadString();
        SharedChests = reader.ReadBoolean();
        ChestPricePerExtraPlayer = reader.ReadSingle();
    }
}

using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Client;

// Shared XP. Gain is what the sender earned since the last message, with its own multiplier. Xp is
// its new total. Goes to the host, which passes it on. Receivers add Gain, then raise their total
// to Xp if they're still behind. See PlayerPatches and PlayerSystem.HandleXpGained.
[NetworkMessage(MessageType.XpGained, MessageSendFlags.ReliableNoNagle)]
internal sealed class XpGainedMessage : MessageBase {
    internal int Gain { get; set; }
    internal int Xp { get; set; }

    public override void Serialize(NetworkWriter writer) {
        writer.Write(Gain);
        writer.Write(Xp);
    }

    public override void Deserialize(NetworkReader reader) {
        Gain = reader.ReadInt32();
        Xp = reader.ReadInt32();
    }
}

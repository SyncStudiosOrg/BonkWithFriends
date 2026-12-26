using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

[NetworkMessage(MessageType.DesertStormState, MessageSendFlags.ReliableNoNagle)]
internal sealed class DesertStormStateMessage : MessageBase {
    internal bool IsStart { get; set; }

    public override void Serialize(NetworkWriter writer) => writer.Write(IsStart);
    public override void Deserialize(NetworkReader reader) => IsStart = reader.ReadBoolean();
}

using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Shared;

[NetworkMessage(MessageType.DungeonTimerStarted, MessageSendFlags.ReliableNoNagle)]
internal sealed class DungeonTimerStartedMessage : MessageBase {
    public override void Serialize(NetworkWriter writer) { }
    public override void Deserialize(NetworkReader reader) { }
}

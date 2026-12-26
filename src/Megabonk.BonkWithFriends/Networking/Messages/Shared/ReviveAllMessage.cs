using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Shared;

// Sent when a portal is used. A client asks the host, the host tells everyone. Each player revives
// themselves and sends their new state.
[NetworkMessage(MessageType.ReviveAll, MessageSendFlags.ReliableNoNagle)]
internal sealed class ReviveAllMessage : MessageBase
{
    public override void Serialize(NetworkWriter writer) { }
    public override void Deserialize(NetworkReader reader) { }
}

using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

[NetworkMessage(MessageType.BossPortalUnlocked, MessageSendFlags.ReliableNoNagle)]
internal sealed class BossPortalUnlockedMessage : MessageBase
{
    internal int PortalObjectId { get; set; }

    public override void Serialize(NetworkWriter writer) => writer.Write(PortalObjectId);

    public override void Deserialize(NetworkReader reader) => PortalObjectId = reader.ReadInt32();
}

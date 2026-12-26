using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

[NetworkMessage(MessageType.BossPylonCharge, MessageSendFlags.ReliableNoNagle)]
internal sealed class BossPylonChargeMessage : MessageBase
{
    internal int PylonId { get; set; }
    internal bool IsStarting { get; set; }

    public override void Serialize(NetworkWriter writer)
    {
        writer.Write(PylonId);
        writer.Write(IsStarting);
    }

    public override void Deserialize(NetworkReader reader)
    {
        PylonId = reader.ReadInt32();
        IsStarting = reader.ReadBoolean();
    }
}

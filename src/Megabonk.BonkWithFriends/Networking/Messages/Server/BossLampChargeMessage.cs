using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

[NetworkMessage(MessageType.BossLampCharge, MessageSendFlags.ReliableNoNagle)]
internal sealed class BossLampChargeMessage : MessageBase
{
    internal int LampId { get; set; }
    internal bool IsStarting { get; set; }

    public override void Serialize(NetworkWriter writer)
    {
        writer.Write(LampId);
        writer.Write(IsStarting);
    }

    public override void Deserialize(NetworkReader reader)
    {
        LampId = reader.ReadInt32();
        IsStarting = reader.ReadBoolean();
    }
}

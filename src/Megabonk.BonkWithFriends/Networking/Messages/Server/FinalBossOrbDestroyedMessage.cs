using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

[NetworkMessage(MessageType.FinalBossOrbDestroyed, MessageSendFlags.ReliableNoNagle)]
internal sealed class FinalBossOrbDestroyedMessage : MessageBase
{
    internal uint OrbId { get; set; }

    public override void Serialize(NetworkWriter writer)
    {
        writer.Write(OrbId);
    }

    public override void Deserialize(NetworkReader reader)
    {
        OrbId = reader.ReadUInt32();
    }
}

using Megabonk.BonkWithFriends.IO;
using Megabonk.BonkWithFriends.Networking.Models;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

[NetworkMessage(MessageType.FinalBossOrbSpawned, MessageSendFlags.ReliableNoNagle)]
internal sealed class FinalBossOrbSpawnedMessage : MessageBase
{
    internal OrbType OrbType { get; set; }
    internal ulong TargetId { get; set; }
    internal uint OrbId { get; set; }

    public override void Serialize(NetworkWriter writer)
    {
        writer.Write((byte)OrbType);
        writer.Write(TargetId);
        writer.Write(OrbId);
    }

    public override void Deserialize(NetworkReader reader)
    {
        OrbType = (OrbType)reader.ReadByte();
        TargetId = reader.ReadUInt64();
        OrbId = reader.ReadUInt32();
    }
}

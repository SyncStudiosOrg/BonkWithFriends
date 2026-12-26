using Megabonk.BonkWithFriends.IO;
using Megabonk.BonkWithFriends.Networking.Models;
using System.Collections.Generic;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

[NetworkMessage(MessageType.FinalBossOrbsUpdate, MessageSendFlags.UnreliableNoDelay)]
internal sealed class FinalBossOrbsUpdateMessage : MessageBase
{
    internal List<BossOrbModel> Orbs { get; set; } = new();

    public override void Serialize(NetworkWriter writer)
    {
        writer.Write((ushort)Orbs.Count);
        foreach (var orb in Orbs)
        {
            writer.Write(orb.Id);
            writer.WriteVector3(orb.Position);
        }
    }

    public override void Deserialize(NetworkReader reader)
    {
        int count = reader.ReadUInt16();
        Orbs = new List<BossOrbModel>(count);

        for (int i = 0; i < count; i++)
        {
            Orbs.Add(new BossOrbModel
            {
                Id = reader.ReadUInt32(),
                Position = reader.ReadVector3()
            });
        }
    }
}

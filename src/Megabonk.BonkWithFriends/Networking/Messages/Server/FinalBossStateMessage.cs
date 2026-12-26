using System.Collections.Generic;
using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

[NetworkMessage(MessageType.FinalBossState, MessageSendFlags.ReliableNoNagle)]
internal sealed class FinalBossStateMessage : MessageBase
{
    internal ulong SessionId;
    internal int RoundId;
    internal int Revision;
    internal int PylonGeneration;
    internal int Phase;
    internal EnemySpawnedMessage Boss = new();
    internal float BossHp;
    internal int PylonCount;
    internal List<int> ActivePylons = new();

    public override void Serialize(NetworkWriter writer)
    {
        writer.Write(SessionId);
        writer.Write(RoundId);
        writer.Write(Revision);
        writer.Write(PylonGeneration);
        writer.Write(Phase);
        Boss.Serialize(writer);
        writer.Write(BossHp);
        writer.Write(PylonCount);
        writer.Write(ActivePylons.Count);
        foreach (int index in ActivePylons)
            writer.Write(index);
    }

    public override void Deserialize(NetworkReader reader)
    {
        SessionId = reader.ReadUInt64();
        RoundId = reader.ReadInt32();
        Revision = reader.ReadInt32();
        PylonGeneration = reader.ReadInt32();
        Phase = reader.ReadInt32();
        Boss.Deserialize(reader);
        BossHp = reader.ReadSingle();
        PylonCount = reader.ReadInt32();
        int count = reader.ReadInt32();
        if (PylonCount < 0 || PylonCount > 256 || count < 0 || count > PylonCount)
            throw new System.IO.InvalidDataException("Invalid final boss pylon count");
        ActivePylons.Clear();
        for (int i = 0; i < count; i++)
        {
            int index = reader.ReadInt32();
            if (index < 0 || index >= PylonCount || ActivePylons.Contains(index))
                throw new System.IO.InvalidDataException("Invalid final boss pylon index");
            ActivePylons.Add(index);
        }
    }
}

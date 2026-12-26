using System.Collections.Generic;
using Megabonk.BonkWithFriends.IO;
using Megabonk.BonkWithFriends.Managers.Items;
using Megabonk.BonkWithFriends.Managers.World;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

// Objects for clients to spawn. Uses prefab names, because the objects differ per map.
[NetworkMessage(MessageType.SpawnedObjectBatch, MessageSendFlags.ReliableNoNagle)]
internal sealed class SpawnedObjectBatchMessage  : MessageBase
{
    internal List<SpawnedObjectData> Spawns { get; set; } = new List<SpawnedObjectData>();

    // 0 is a normal batch. Above 0 it's the complete world for that round, and the client can
    // report ready once it's applied.
    internal int SnapshotSyncId { get; set; }

    public override void Serialize(NetworkWriter writer)
    {
        writer.Write(SnapshotSyncId);
        writer.Write(Spawns.Count);

        foreach (var spawn in Spawns)
        {
            writer.Write(spawn.Id);
            writer.Write(spawn.PrefabName);        // like "Interactable_ShrineGreed(Clone)"
            writer.WriteVector3(spawn.Position);
            writer.WriteQuaternion(spawn.Rotation);
            writer.WriteVector3(spawn.Scale);
            writer.Write(spawn.SubType);           // golden shrine, or ShadyGuy/Microwave rarity
        }
    }

    public override void Deserialize(NetworkReader reader)
    {
        Spawns.Clear();
        SnapshotSyncId = reader.ReadInt32();
        int count = reader.ReadInt32();

        for (int i = 0; i < count; i++)
        {
            Spawns.Add(new SpawnedObjectData
            {
                Id = reader.ReadInt32(),
                PrefabName = reader.ReadString(),
                Position = reader.ReadVector3(),
                Rotation = reader.ReadQuaternion(),
                Scale = reader.ReadVector3(),
                SubType = reader.ReadInt32()
            });
        }
    }
}

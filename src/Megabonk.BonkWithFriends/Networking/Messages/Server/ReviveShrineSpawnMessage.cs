using Megabonk.BonkWithFriends.IO;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

[NetworkMessage(MessageType.ReviveShrineSpawn, MessageSendFlags.ReliableNoNagle)]
internal sealed class ReviveShrineSpawnMessage : MessageBase
{
    internal ulong DeadPlayerSteamId { get; set; }
    internal string DeadPlayerName { get; set; }
    internal Vector3 SpawnPosition { get; set; }

    public override void Serialize(NetworkWriter writer)
    {
        writer.Write(DeadPlayerSteamId);
        writer.Write(DeadPlayerName ?? string.Empty);
        writer.WriteVector3(SpawnPosition);
    }

    public override void Deserialize(NetworkReader reader)
    {
        DeadPlayerSteamId = reader.ReadUInt64();
        DeadPlayerName = reader.ReadString();
        SpawnPosition = reader.ReadVector3();
    }
}

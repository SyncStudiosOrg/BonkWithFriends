using Megabonk.BonkWithFriends.IO;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

// Host: a stage boss spawns after CountdownSeconds. Anyone farther than MinDistance from
// SpawnerPosition can teleport there. The host sends both values so everyone uses the same.
[NetworkMessage(MessageType.BossRally, MessageSendFlags.ReliableNoNagle)]
internal sealed class BossRallyMessage : MessageBase
{
    internal int ObjectId { get; set; }
    internal ulong SummonerSteamId { get; set; }
    internal Vector3 SpawnerPosition { get; set; }
    internal float CountdownSeconds { get; set; }
    internal float MinDistance { get; set; }
    internal float InvincibilitySeconds { get; set; }

    public override void Serialize(NetworkWriter writer)
    {
        writer.Write(ObjectId);
        writer.Write(SummonerSteamId);
        writer.WriteVector3(SpawnerPosition);
        writer.Write(CountdownSeconds);
        writer.Write(MinDistance);
        writer.Write(InvincibilitySeconds);
    }

    public override void Deserialize(NetworkReader reader)
    {
        ObjectId = reader.ReadInt32();
        SummonerSteamId = reader.ReadUInt64();
        SpawnerPosition = reader.ReadVector3();
        CountdownSeconds = reader.ReadSingle();
        MinDistance = reader.ReadSingle();
        InvincibilitySeconds = reader.ReadSingle();
    }
}

using Megabonk.BonkWithFriends.IO;

using UnityEngine;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

[NetworkMessage(MessageType.EnemySpawned, MessageSendFlags.ReliableNoNagle)]
internal sealed class EnemySpawnedMessage : MessageBase {
    internal ulong SessionId { get; set; }
    internal int RoundId { get; set; }
    internal uint EnemyId { get; set; }
    internal int EnemyType { get; set; }
    internal Vector3 Position { get; set; }
    internal Vector3 EulerAngles { get; set; }
    internal Vector2 VelXZ { get; set; }
    internal float MaxHp { get; set; }
    internal int Flags { get; set; }
    internal ulong TargetSteamId { get; set; }

    internal float extraSizeMultiplier { get; set; }

    public override void Serialize(NetworkWriter writer) {
        writer.Write(SessionId);
        writer.Write(RoundId);
        writer.Write(EnemyId);
        writer.Write(EnemyType);
        writer.WriteVector3(Position);
        writer.WriteVector3(EulerAngles);
        writer.WriteVector2(VelXZ);
        writer.Write(MaxHp);
        writer.Write(Flags);
        writer.Write(TargetSteamId);
        writer.Write(extraSizeMultiplier);
    }

    public override void Deserialize(NetworkReader reader) {
        SessionId = reader.ReadUInt64();
        RoundId = reader.ReadInt32();
        EnemyId = reader.ReadUInt32();
        EnemyType = reader.ReadInt32();
        Position = reader.ReadVector3();
        EulerAngles = reader.ReadVector3();
        VelXZ = reader.ReadVector2();
        MaxHp = reader.ReadSingle();
        Flags = reader.ReadInt32();
        TargetSteamId = reader.ReadUInt64();
        extraSizeMultiplier = reader.ReadSingle();
    }
}

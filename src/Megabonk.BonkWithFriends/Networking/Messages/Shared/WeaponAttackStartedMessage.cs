using Megabonk.BonkWithFriends.IO;

using UnityEngine;

namespace Megabonk.BonkWithFriends.Networking.Messages.Shared;

[NetworkMessage(MessageType.WeaponAttackStarted, MessageSendFlags.ReliableNoNagle)]
internal sealed class WeaponAttackStartedMessage : MessageBase {
    // 0 = the sender, otherwise relayed for this player.
    internal ulong SteamUserId { get; set; }

    internal int WeaponType { get; set; }
    internal int ProjectileCount { get; set; }
    internal float BurstInterval { get; set; }
    internal float ProjectileSize { get; set; }
    internal Vector3 SpawnPosition { get; set; }
    internal Quaternion SpawnRotation { get; set; }
    internal uint AttackId { get; set; }

    public override void Serialize(NetworkWriter writer) {
        writer.Write(SteamUserId);
        writer.Write7BitEncodedInt(WeaponType);
        writer.Write7BitEncodedInt(ProjectileCount);
        writer.Write(BurstInterval);
        writer.Write(ProjectileSize);
        writer.WriteVector3(SpawnPosition);
        writer.WriteQuaternionCompressed(SpawnRotation);
        writer.WriteVarUInt(AttackId);
    }

    public override void Deserialize(NetworkReader reader) {
        SteamUserId = reader.ReadUInt64();
        WeaponType = reader.Read7BitEncodedInt();
        ProjectileCount = reader.Read7BitEncodedInt();
        BurstInterval = reader.ReadSingle();
        ProjectileSize = reader.ReadSingle();
        SpawnPosition = reader.ReadVector3();
        SpawnRotation = reader.ReadQuaternionCompressed();
        AttackId = reader.ReadVarUInt();
    }
}
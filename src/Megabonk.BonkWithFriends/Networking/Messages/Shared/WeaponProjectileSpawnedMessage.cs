using Megabonk.BonkWithFriends.IO;

using UnityEngine;

namespace Megabonk.BonkWithFriends.Networking.Messages.Shared;

// A weapon fired a projectile. Sent reliably, remote projectiles are only created from this.
[NetworkMessage(MessageType.WeaponProjectileSpawned, MessageSendFlags.ReliableNoNagle)]
internal sealed class WeaponProjectileSpawnedMessage : MessageBase {
    internal uint AttackId { get; set; }

    internal uint ProjectileId { get; set; }

    internal ulong OwnerSteamId { get; set; }

    internal int WeaponType { get; set; }

    internal int ProjectileIndex { get; set; }

    internal Vector3 Position { get; set; }

    internal Quaternion Rotation { get; set; }

    internal float Size { get; set; }

    // Extra data for some weapons, null if none.
    internal byte[] WeaponSpecificPayload { get; set; }

    public override void Serialize(NetworkWriter writer) {
        writer.WriteVarUInt(AttackId);
        writer.WriteVarUInt(ProjectileId);
        writer.Write(OwnerSteamId);
        writer.Write7BitEncodedInt(WeaponType);
        writer.Write7BitEncodedInt(ProjectileIndex);
        writer.WriteVector3(Position);
        writer.WriteQuaternionCompressed(Rotation);
        writer.Write(Size);

        bool hasPayload = WeaponSpecificPayload != null && WeaponSpecificPayload.Length > 0;
        writer.Write(hasPayload);
        if (hasPayload)
        {
            writer.Write7BitEncodedInt(WeaponSpecificPayload.Length);
            writer.Write(WeaponSpecificPayload);
        }
    }

    public override void Deserialize(NetworkReader reader) {
        AttackId = reader.ReadVarUInt();
        ProjectileId = reader.ReadVarUInt();
        OwnerSteamId = reader.ReadUInt64();
        WeaponType = reader.Read7BitEncodedInt();
        ProjectileIndex = reader.Read7BitEncodedInt();
        Position = reader.ReadVector3();
        Rotation = reader.ReadQuaternionCompressed();
        Size = reader.ReadSingle();

        bool hasPayload = reader.ReadBoolean();
        if (hasPayload)
        {
            int length = reader.Read7BitEncodedInt();
            if (length < 0 || length > 4096)
                throw new System.InvalidOperationException("Invalid projectile payload length.");
            WeaponSpecificPayload = reader.ReadBytes(length);
        }
    }
}

using Megabonk.BonkWithFriends.IO;

using UnityEngine;

namespace Megabonk.BonkWithFriends.Networking.Messages.Shared;

[NetworkMessage(MessageType.PlayerMovement, MessageSendFlags.UnreliableNoDelay)]
internal sealed class PlayerMovementMessage : MessageBase {
    // 0 = the sender, otherwise relayed for this player.
    internal ulong SteamUserId { get; set; }

    internal Vector3 Position { get; set; }
    internal Quaternion Rotation { get; set; }
    internal Vector3 Velocity { get; set; }
    internal float ServerTime { get; set; }

    public override void Serialize(NetworkWriter writer) {
        writer.Write(SteamUserId);
        writer.WriteVector3(Position);
        writer.WriteQuaternionCompressed(Rotation);
        writer.WriteVector3(Velocity);
        writer.Write(ServerTime);
    }

    public override void Deserialize(NetworkReader reader) {
        SteamUserId = reader.ReadUInt64();
        Position = reader.ReadVector3();
        Rotation = reader.ReadQuaternionCompressed();
        Velocity = reader.ReadVector3();
        ServerTime = reader.ReadSingle();
    }
}

using Megabonk.BonkWithFriends.IO;

using UnityEngine;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

[NetworkMessage(MessageType.TumbleWeedState, MessageSendFlags.UnreliableNoDelay)]
internal sealed class TumbleWeedStateMessage : MessageBase {
    internal int ObjectId { get; set; }
    internal Vector3 Position { get; set; }
    internal Vector3 Velocity { get; set; }

    public override void Serialize(NetworkWriter writer) {
        writer.Write(ObjectId);
        writer.WriteVector3(Position);
        writer.WriteVector3(Velocity);
    }

    public override void Deserialize(NetworkReader reader) {
        ObjectId = reader.ReadInt32();
        Position = reader.ReadVector3();
        Velocity = reader.ReadVector3();
    }
}

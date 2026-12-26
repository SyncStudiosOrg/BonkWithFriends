using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

[NetworkMessage(MessageType.SpawnedObjectDespawned, MessageSendFlags.ReliableNoNagle)]
internal sealed class SpawnedObjectDespawnedMessage : MessageBase {
    internal int ObjectId { get; set; }

    public override void Serialize(NetworkWriter writer) => writer.Write(ObjectId);
    public override void Deserialize(NetworkReader reader) => ObjectId = reader.ReadInt32();
}

using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

// An enemy is gone but didn't die (timed despawn, or fell off the map). Both call
// Enemy.ReleaseToPool and never EnemyDied. Clients put it back in the pool without effects, drops
// or kill credit.
[NetworkMessage(MessageType.EnemyDespawned, MessageSendFlags.ReliableNoNagle)]
internal sealed class EnemyDespawnedMessage : MessageBase {
    internal ulong SessionId { get; set; }
    internal int RoundId { get; set; }
    internal uint EnemyId { get; set; }
    internal int EnemyType { get; set; }
    internal int EnemyFlag { get; set; }

    public override void Serialize(NetworkWriter writer) {
        writer.Write(SessionId);
        writer.Write(RoundId);
        writer.Write(EnemyId);
        writer.Write(EnemyType);
        writer.Write(EnemyFlag);
    }

    public override void Deserialize(NetworkReader reader) {
        SessionId = reader.ReadUInt64();
        RoundId = reader.ReadInt32();
        EnemyId = reader.ReadUInt32();
        EnemyType = reader.ReadInt32();
        EnemyFlag = reader.ReadInt32();
    }
}

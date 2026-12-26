using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

[NetworkMessage(MessageType.EnemyDied, MessageSendFlags.ReliableNoNagle)]
internal sealed class EnemyDiedMessage : MessageBase {
    internal ulong SessionId { get; set; }
    internal int RoundId { get; set; }
    internal uint EnemyId { get; set; }
    internal int EnemyType { get; set; }
    internal int EnemyFlag { get; set; }

    // Who landed the killing blow. Clients replay the death with a new container that has no owner,
    // so this is how they know who gets the money and stats.
    internal ulong KillerSteamId { get; set; }

    public override void Serialize(NetworkWriter writer) {
        writer.Write(SessionId);
        writer.Write(RoundId);
        writer.Write(EnemyId);
        writer.Write(EnemyType);
        writer.Write(EnemyFlag);
        writer.Write(KillerSteamId);
    }

    public override void Deserialize(NetworkReader reader) {
        SessionId = reader.ReadUInt64();
        RoundId = reader.ReadInt32();
        EnemyId = reader.ReadUInt32();
        EnemyType = reader.ReadInt32();
        EnemyFlag = reader.ReadInt32();
        KillerSteamId = reader.ReadUInt64();
    }
}

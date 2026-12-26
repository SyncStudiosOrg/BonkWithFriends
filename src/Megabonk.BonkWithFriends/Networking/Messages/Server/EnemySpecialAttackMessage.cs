using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

[NetworkMessage(MessageType.EnemySpecialAttack, MessageSendFlags.ReliableNoNagle)]
internal sealed class EnemySpecialAttackMessage : MessageBase
{
    internal ulong SessionId { get; set; }
    internal int RoundId { get; set; }

    // The host's enemy id. The client's own id can be different.
    internal uint EnemyId { get; set; }

    // Same as EnemySpecialAttack.attackName.
    internal string AttackName { get; set; } = string.Empty;

    internal ulong TargetSteamId { get; set; }

    public override void Serialize(NetworkWriter writer)
    {
        writer.Write(SessionId);
        writer.Write(RoundId);
        writer.Write(EnemyId);
        writer.Write(AttackName ?? string.Empty);
        writer.Write(TargetSteamId);
    }

    public override void Deserialize(NetworkReader reader)
    {
        SessionId = reader.ReadUInt64();
        RoundId = reader.ReadInt32();
        EnemyId = reader.ReadUInt32();
        AttackName = reader.ReadString();
        TargetSteamId = reader.ReadUInt64();
    }
}

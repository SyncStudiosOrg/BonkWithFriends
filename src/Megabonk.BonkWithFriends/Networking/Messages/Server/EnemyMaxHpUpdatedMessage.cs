using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

// Vanilla can raise an enemy's max HP after InitEnemy, when the spawn message already has the old
// value.
[NetworkMessage(MessageType.EnemyMaxHpUpdated, MessageSendFlags.ReliableNoNagle)]
internal sealed class EnemyMaxHpUpdatedMessage : MessageBase
{
    internal ulong SessionId { get; set; }
    internal int RoundId { get; set; }
    internal uint EnemyId { get; set; }
    internal float MaxHp { get; set; }
    internal float Hp { get; set; }

    public override void Serialize(NetworkWriter writer)
    {
        writer.Write(SessionId);
        writer.Write(RoundId);
        writer.Write(EnemyId);
        writer.Write(MaxHp);
        writer.Write(Hp);
    }

    public override void Deserialize(NetworkReader reader)
    {
        SessionId = reader.ReadUInt64();
        RoundId = reader.ReadInt32();
        EnemyId = reader.ReadUInt32();
        MaxHp = reader.ReadSingle();
        Hp = reader.ReadSingle();
    }
}

using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

[NetworkMessage(MessageType.EnemyDamaged, MessageSendFlags.ReliableNoNagle)]
internal sealed class EnemyDamagedMessage : MessageBase {
    internal ulong SessionId { get; set; }
    internal int RoundId { get; set; }
    internal uint EnemyId { get; set; }
    internal int EnemyType { get; set; }
    internal int EnemyFlag { get; set; }

    internal float Damage { get; set; }

    internal int DamageEffect { get; set; }

    internal int DamageBlockedByArmor { get; set; }

    internal string DamageSource { get; set; }

    internal float DamageProcCoefficient { get; set; }

    internal int DamageElement { get; set; }

    internal int DamageFlags { get; set; }

    internal float DamageKnockback { get; set; }

    internal bool DamageIsCrit { get; set; }

    internal ulong AttackerId { get; set; }

    // The host's HP after this hit. Not set when a client sends it.
    internal float ResultHp { get; set; }

    // Adds a later hit by the same player to this one. Damage adds up, the looks (effect, source,
    // element, flags) come from the later hit, and it's a crit if either was.
    internal void Absorb(float damage, int damageBlockedByArmor, bool isCrit, float knockback,
        int damageEffect, string damageSource, float procCoefficient, int element, int flags, float resultHp) {
        Damage += damage;
        DamageBlockedByArmor += damageBlockedByArmor;
        DamageIsCrit |= isCrit;
        if (knockback > DamageKnockback) DamageKnockback = knockback;
        DamageEffect = damageEffect;
        DamageSource = damageSource ?? string.Empty;
        DamageProcCoefficient = procCoefficient;
        DamageElement = element;
        DamageFlags = flags;
        ResultHp = resultHp;
    }

    internal void Absorb(EnemyDamagedMessage later) =>
        Absorb(later.Damage, later.DamageBlockedByArmor, later.DamageIsCrit, later.DamageKnockback,
            later.DamageEffect, later.DamageSource, later.DamageProcCoefficient, later.DamageElement,
            later.DamageFlags, later.ResultHp);

    public override void Serialize(NetworkWriter writer) {
        writer.Write(SessionId);
        writer.Write(RoundId);
        writer.Write(EnemyId);
        writer.Write(EnemyType);
        writer.Write(EnemyFlag);
        writer.Write(Damage);
        writer.Write(DamageEffect);
        writer.Write(DamageBlockedByArmor);
        writer.Write(DamageSource ?? string.Empty);
        writer.Write(DamageProcCoefficient);
        writer.Write(DamageElement);
        writer.Write(DamageFlags);
        writer.Write(DamageKnockback);
        writer.Write(DamageIsCrit);
        writer.Write(AttackerId);
        writer.Write(ResultHp);
    }

    public override void Deserialize(NetworkReader reader) {
        SessionId = reader.ReadUInt64();
        RoundId = reader.ReadInt32();
        EnemyId = reader.ReadUInt32();
        EnemyType = reader.ReadInt32();
        EnemyFlag = reader.ReadInt32();
        Damage = reader.ReadSingle();
        DamageEffect = reader.ReadInt32();
        DamageBlockedByArmor = reader.ReadInt32();
        DamageSource = reader.ReadString();
        DamageProcCoefficient = reader.ReadSingle();
        DamageElement = reader.ReadInt32();
        DamageFlags = reader.ReadInt32();
        DamageKnockback = reader.ReadSingle();
        DamageIsCrit = reader.ReadBoolean();
        AttackerId = reader.ReadUInt64();
        ResultHp = reader.ReadSingle();
    }
}

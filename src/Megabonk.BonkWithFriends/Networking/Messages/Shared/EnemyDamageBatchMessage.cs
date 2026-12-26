using System;
using System.Collections.Generic;
using Megabonk.BonkWithFriends.IO;
using Megabonk.BonkWithFriends.Networking.Messages.Server;

namespace Megabonk.BonkWithFriends.Networking.Messages.Shared;

// Hits on enemies. Clients send every single hit, the host only the latest per enemy for display.
//
// To save space the session/round is written once, sources and attackers are stored in lists, and
// small numbers are 7-bit encoded. All hits in a batch must be from the same round (SharesStamp),
// so send the batch before adding one that isn't.
[NetworkMessage(MessageType.EnemyDamageBatch, MessageSendFlags.ReliableNoNagle)]
internal sealed class EnemyDamageBatchMessage : MessageBase
{
    internal const int MaxEntries = 16;
    internal readonly List<EnemyDamagedMessage> Hits = new(MaxEntries);
    private readonly List<string> _sources = new(MaxEntries);
    private readonly List<ulong> _attackers = new(4);

    internal bool SharesStamp(EnemyDamagedMessage hit)
        => Hits.Count == 0 || (Hits[0].SessionId == hit.SessionId && Hits[0].RoundId == hit.RoundId);

    public override void Serialize(NetworkWriter writer)
    {
        writer.Write7BitEncodedInt(Hits.Count);
        if (Hits.Count == 0) return;

        var first = Hits[0];
        writer.Write(first.SessionId);
        writer.Write(first.RoundId);

        _sources.Clear();
        _attackers.Clear();
        for (int i = 0; i < Hits.Count; i++)
        {
            var hit = Hits[i];
            if (hit.SessionId != first.SessionId || hit.RoundId != first.RoundId)
                throw new InvalidOperationException("Enemy damage batch mixes session stamps.");
            string source = hit.DamageSource ?? string.Empty;
            if (!_sources.Contains(source)) _sources.Add(source);
            if (!_attackers.Contains(hit.AttackerId)) _attackers.Add(hit.AttackerId);
        }

        writer.Write7BitEncodedInt(_sources.Count);
        for (int i = 0; i < _sources.Count; i++) writer.Write(_sources[i]);
        writer.Write7BitEncodedInt(_attackers.Count);
        for (int i = 0; i < _attackers.Count; i++) writer.Write(_attackers[i]);

        for (int i = 0; i < Hits.Count; i++)
        {
            var hit = Hits[i];
            writer.Write7BitEncodedInt((int)hit.EnemyId);
            writer.Write7BitEncodedInt(hit.EnemyType);
            writer.Write7BitEncodedInt(hit.EnemyFlag);
            writer.Write(hit.Damage);
            writer.Write7BitEncodedInt(hit.DamageEffect);
            writer.Write7BitEncodedInt(hit.DamageBlockedByArmor);
            writer.Write7BitEncodedInt(_sources.IndexOf(hit.DamageSource ?? string.Empty));
            writer.Write(hit.DamageProcCoefficient);
            writer.Write7BitEncodedInt(hit.DamageElement);
            writer.Write7BitEncodedInt(hit.DamageFlags);
            writer.Write(hit.DamageKnockback);
            writer.Write(hit.DamageIsCrit);
            writer.Write7BitEncodedInt(_attackers.IndexOf(hit.AttackerId));
            writer.Write(hit.ResultHp);
        }
    }

    public override void Deserialize(NetworkReader reader)
    {
        int count = reader.Read7BitEncodedInt();
        if (count < 0 || count > MaxEntries) throw new InvalidOperationException("Invalid enemy damage batch size.");
        Hits.Clear();
        if (count == 0) return;

        ulong sessionId = reader.ReadUInt64();
        int roundId = reader.ReadInt32();

        _sources.Clear();
        int sourceCount = reader.Read7BitEncodedInt();
        if (sourceCount < 1 || sourceCount > count) throw new InvalidOperationException("Invalid enemy damage source table.");
        for (int i = 0; i < sourceCount; i++) _sources.Add(reader.ReadString());

        _attackers.Clear();
        int attackerCount = reader.Read7BitEncodedInt();
        if (attackerCount < 1 || attackerCount > count) throw new InvalidOperationException("Invalid enemy damage attacker table.");
        for (int i = 0; i < attackerCount; i++) _attackers.Add(reader.ReadUInt64());

        for (int i = 0; i < count; i++)
        {
            var hit = new EnemyDamagedMessage
            {
                SessionId = sessionId,
                RoundId = roundId,
                EnemyId = (uint)reader.Read7BitEncodedInt(),
                EnemyType = reader.Read7BitEncodedInt(),
                EnemyFlag = reader.Read7BitEncodedInt(),
                Damage = reader.ReadSingle(),
                DamageEffect = reader.Read7BitEncodedInt(),
                DamageBlockedByArmor = reader.Read7BitEncodedInt(),
                DamageSource = _sources[ReadIndex(reader, sourceCount)],
                DamageProcCoefficient = reader.ReadSingle(),
                DamageElement = reader.Read7BitEncodedInt(),
                DamageFlags = reader.Read7BitEncodedInt(),
                DamageKnockback = reader.ReadSingle(),
                DamageIsCrit = reader.ReadBoolean(),
                AttackerId = _attackers[ReadIndex(reader, attackerCount)],
                ResultHp = reader.ReadSingle(),
            };
            Hits.Add(hit);
        }
    }

    private static int ReadIndex(NetworkReader reader, int tableCount)
    {
        int index = reader.Read7BitEncodedInt();
        if ((uint)index >= (uint)tableCount) throw new InvalidOperationException("Invalid enemy damage table index.");
        return index;
    }
}

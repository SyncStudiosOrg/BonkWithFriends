using Megabonk.BonkWithFriends.IO;
using System.Collections.Generic;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

// The host changed enemy targets (timer, player death or spawn). Clients set EnemyTargetTracker and
// enemy.target. Sent reliably, or an enemy could keep attacking the wrong player.
[NetworkMessage(MessageType.EnemyRetargetBatch, MessageSendFlags.ReliableNoNagle)]
internal sealed class EnemyRetargetBatchMessage : MessageBase
{
    internal ulong SessionId { get; set; }
    internal int RoundId { get; set; }
    internal struct Entry
    {
        internal uint EnemyId;
        internal ulong TargetSteamId;
    }

    // Reused when receiving. 64 is the sender's normal batch size.
    internal List<Entry> Entries { get; set; } = new(64);

    internal const int MaxEntries = 32768;
    // Each entry stores one byte into this list instead of a full Steam id.
    private readonly List<ulong> _players = new(8);

    public override void Serialize(NetworkWriter writer)
    {
        writer.Write(SessionId);
        writer.Write(RoundId);
        writer.Write7BitEncodedInt(Entries.Count);

        _players.Clear();
        foreach (var e in Entries)
            if (!_players.Contains(e.TargetSteamId)) _players.Add(e.TargetSteamId);
        writer.Write7BitEncodedInt(_players.Count);
        foreach (ulong player in _players) writer.Write(player);

        foreach (var e in Entries)
        {
            writer.WriteVarUInt(e.EnemyId);
            writer.Write7BitEncodedInt(_players.IndexOf(e.TargetSteamId));
        }
    }

    public override void Deserialize(NetworkReader reader)
    {
        SessionId = reader.ReadUInt64();
        RoundId = reader.ReadInt32();
        Entries.Clear();
        int count = reader.Read7BitEncodedInt();
        if (count < 0 || count > MaxEntries) throw new System.InvalidOperationException("Invalid enemy retarget batch size.");

        _players.Clear();
        int playerCount = reader.Read7BitEncodedInt();
        if (playerCount < 0 || playerCount > count) throw new System.InvalidOperationException("Invalid enemy retarget player table.");
        for (int i = 0; i < playerCount; i++) _players.Add(reader.ReadUInt64());

        for (int i = 0; i < count; i++)
        {
            uint enemyId = reader.ReadVarUInt();
            int index = reader.Read7BitEncodedInt();
            if ((uint)index >= (uint)playerCount) throw new System.InvalidOperationException("Invalid enemy retarget player index.");
            Entries.Add(new Entry { EnemyId = enemyId, TargetSteamId = _players[index] });
        }
    }
}

using Megabonk.BonkWithFriends.IO;
using Megabonk.BonkWithFriends.Managers.Party;

namespace Megabonk.BonkWithFriends.Networking.Messages.Shared;

// A player's totals for the run so far. The host passes it on and sets SteamUserId from the real
// sender.
[NetworkMessage(MessageType.PlayerRunStats, MessageSendFlags.ReliableNoNagle)]
internal sealed class PlayerRunStatsMessage : MessageBase
{
    internal ulong SessionId { get; set; }
    internal int RoundId { get; set; }
    internal ulong SteamUserId { get; set; }
    internal float Damage { get; set; }
    internal int Kills { get; set; }
    internal int Revives { get; set; }
    // For the team quests, in the order of TeamStats.QuestStats.
    internal int[] QuestStats { get; set; } = new int[TeamStats.QuestStats.Length];

    public override void Serialize(NetworkWriter writer)
    {
        writer.Write(SessionId);
        writer.Write(RoundId);
        writer.Write(SteamUserId);
        writer.Write(Damage);
        writer.Write(Kills);
        writer.Write(Revives);
        foreach (int value in QuestStats)
            writer.Write(value);
    }

    public override void Deserialize(NetworkReader reader)
    {
        SessionId = reader.ReadUInt64();
        RoundId = reader.ReadInt32();
        SteamUserId = reader.ReadUInt64();
        Damage = reader.ReadSingle();
        Kills = reader.ReadInt32();
        Revives = reader.ReadInt32();
        for (int i = 0; i < QuestStats.Length; i++)
            QuestStats[i] = reader.ReadInt32();
    }
}

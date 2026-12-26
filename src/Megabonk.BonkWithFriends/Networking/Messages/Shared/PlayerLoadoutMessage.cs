using System.Collections.Generic;
using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Shared;

// A player's level, weapons and tomes for the party HUD. The host passes it on. SteamUserId 0 means
// it's the host's own.
[NetworkMessage(MessageType.PlayerLoadout, MessageSendFlags.ReliableNoNagle)]
internal sealed class PlayerLoadoutMessage : MessageBase {
    internal struct Entry {
        internal byte Type;
        internal byte Level;
    }

    internal ulong SteamUserId { get; set; }
    internal ushort Level { get; set; }
    // This player's own Difficulty, for the host's average.
    internal float Difficulty { get; set; }
    internal List<Entry> Weapons { get; } = new(8);
    internal List<Entry> Tomes { get; } = new(8);

    public override void Serialize(NetworkWriter writer) {
        writer.Write(SteamUserId);
        writer.Write(Level);
        writer.Write(Difficulty);
        WriteEntries(writer, Weapons);
        WriteEntries(writer, Tomes);
    }

    public override void Deserialize(NetworkReader reader) {
        SteamUserId = reader.ReadUInt64();
        Level = reader.ReadUInt16();
        Difficulty = reader.ReadSingle();
        ReadEntries(reader, Weapons);
        ReadEntries(reader, Tomes);
    }

    private static void WriteEntries(NetworkWriter writer, List<Entry> entries) {
        int count = entries.Count > byte.MaxValue ? byte.MaxValue : entries.Count;
        writer.Write((byte)count);
        for (int i = 0; i < count; i++) {
            writer.Write(entries[i].Type);
            writer.Write(entries[i].Level);
        }
    }

    // Reuses the list, since this arrives every 500 ms.
    private static void ReadEntries(NetworkReader reader, List<Entry> entries) {
        int count = reader.ReadByte();
        entries.Clear();
        for (int i = 0; i < count; i++)
            entries.Add(new Entry { Type = reader.ReadByte(), Level = reader.ReadByte() });
    }
}

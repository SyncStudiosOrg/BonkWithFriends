using System.Collections.Generic;
using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

// The host's ping to each client. Clients are only connected to the host, so they add this to their
// own ping to get the ping to other players.
[NetworkMessage(MessageType.PartyPing, MessageSendFlags.UnreliableNoNagle)]
internal sealed class PartyPingMessage : MessageBase {
    internal struct Entry {
        internal ulong SteamUserId;
        internal ushort Ping;
    }

    internal List<Entry> Entries { get; set; } = new(8);

    public override void Serialize(NetworkWriter writer) {
        int count = Entries.Count > byte.MaxValue ? byte.MaxValue : Entries.Count;
        writer.Write((byte)count);
        for (int i = 0; i < count; i++) {
            writer.Write(Entries[i].SteamUserId);
            writer.Write(Entries[i].Ping);
        }
    }

    public override void Deserialize(NetworkReader reader) {
        int count = reader.ReadByte();
        Entries.Clear();
        for (int i = 0; i < count; i++)
            Entries.Add(new Entry { SteamUserId = reader.ReadUInt64(), Ping = reader.ReadUInt16() });
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Shared;

internal enum ContentKind : byte
{
    Item,
    Weapon,
    Tome,
    Character,
    Enemy,
    Map
}

// Everything a player's game has loaded. The host sends it to a joining player, who only answers
// with their own if something is different.
[NetworkMessage(MessageType.ContentManifest, MessageSendFlags.ReliableNoNagle)]
internal sealed class ContentManifestMessage : MessageBase
{
    private const int MaxEntries = 4096;
    private const int MaxPlugins = 512;

    internal struct Entry
    {
        internal ContentKind Kind;
        internal int Id;
        // Covers the name and the values that matter for gameplay.
        internal uint Hash;
        internal string Name;
    }

    // Changes with every build, so it also catches two builds with the same version.
    internal Guid Build { get; set; }
    internal List<Entry> Entries { get; } = new();
    // Installed plugins as "name version". Only shown to explain a difference.
    internal List<string> Plugins { get; } = new();

    public override void Serialize(NetworkWriter writer)
    {
        writer.Write(Build.ToString("N"));
        writer.Write((ushort)Entries.Count);
        foreach (var entry in Entries)
        {
            writer.Write((byte)entry.Kind);
            writer.Write(entry.Id);
            writer.Write(entry.Hash);
            writer.Write(entry.Name);
        }
        writer.Write((ushort)Plugins.Count);
        foreach (string plugin in Plugins)
            writer.Write(plugin);
    }

    public override void Deserialize(NetworkReader reader)
    {
        Build = Guid.TryParseExact(reader.ReadString(), "N", out var build) ? build : Guid.Empty;

        Entries.Clear();
        int count = reader.ReadUInt16();
        if (count > MaxEntries)
            throw new InvalidDataException($"Too many content entries: {count}");
        for (int i = 0; i < count; i++)
            Entries.Add(new Entry
            {
                Kind = (ContentKind)reader.ReadByte(),
                Id = reader.ReadInt32(),
                Hash = reader.ReadUInt32(),
                Name = reader.ReadString()
            });

        Plugins.Clear();
        count = reader.ReadUInt16();
        if (count > MaxPlugins)
            throw new InvalidDataException($"Too many plugins: {count}");
        for (int i = 0; i < count; i++)
            Plugins.Add(reader.ReadString());
    }
}

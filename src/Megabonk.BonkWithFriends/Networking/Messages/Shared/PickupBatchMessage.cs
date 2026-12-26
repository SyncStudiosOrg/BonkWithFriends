using System;
using System.Collections.Generic;
using System.IO;
using Megabonk.BonkWithFriends.IO;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Networking.Messages.Shared;

// Pickup events in order, for one round and one set of receivers.
[NetworkMessage(MessageType.PickupBatch, MessageSendFlags.ReliableNoNagle)]
internal sealed class PickupBatchMessage : MessageBase
{
    internal const int MaxEntries = 32;
    internal enum Kind : byte { Spawned, ValueUpdated, Following, Despawned, Collected, FollowRequested }
    internal struct Entry
    {
        internal Kind Kind;
        internal int PickupId;
        internal int EPickup, Value;
        internal Vector3 Position;
        internal ulong PlayerId; // killer for spawn, collector for following. Never trust it from a client.
        internal bool ApplyGlobalEffect;
    }
    internal ulong SessionId;
    internal int RoundId;
    internal readonly List<Entry> Entries = new(MaxEntries);

    public override void Serialize(NetworkWriter writer)
    {
        if (Entries.Count > MaxEntries) throw new InvalidDataException("Too many pickup events.");
        writer.Write(SessionId);
        writer.Write(RoundId);
        writer.Write((byte)Entries.Count);
        foreach (var entry in Entries)
        {
            writer.Write((byte)entry.Kind);
            writer.Write(entry.PickupId);
            switch (entry.Kind)
            {
                case Kind.Spawned:
                    writer.Write(entry.EPickup); writer.WriteVector3(entry.Position);
                    writer.Write(entry.Value); writer.Write(entry.PlayerId); break;
                case Kind.ValueUpdated: writer.Write(entry.Value); break;
                case Kind.Following: writer.Write(entry.PlayerId); break;
                case Kind.Despawned: writer.Write(entry.ApplyGlobalEffect); break;
                case Kind.Collected: case Kind.FollowRequested: break;
                default: throw new InvalidDataException("Unknown pickup event.");
            }
        }
    }
    public override void Deserialize(NetworkReader reader)
    {
        Entries.Clear();
        SessionId = reader.ReadUInt64();
        RoundId = reader.ReadInt32();
        int count = reader.ReadByte();
        if (count > MaxEntries) throw new InvalidDataException("Too many pickup events.");
        for (int i = 0; i < count; i++)
        {
            var entry = new Entry { Kind = (Kind)reader.ReadByte(), PickupId = reader.ReadInt32() };
            switch (entry.Kind)
            {
                case Kind.Spawned:
                    entry.EPickup = reader.ReadInt32();
                    entry.Position = new Vector3 { x = reader.ReadSingle(), y = reader.ReadSingle(), z = reader.ReadSingle() };
                    entry.Value = reader.ReadInt32(); entry.PlayerId = reader.ReadUInt64(); break;
                case Kind.ValueUpdated: entry.Value = reader.ReadInt32(); break;
                case Kind.Following: entry.PlayerId = reader.ReadUInt64(); break;
                case Kind.Despawned: entry.ApplyGlobalEffect = reader.ReadBoolean(); break;
                case Kind.Collected: case Kind.FollowRequested: break;
                default: throw new InvalidDataException("Unknown pickup event.");
            }
            Entries.Add(entry);
        }
    }
}

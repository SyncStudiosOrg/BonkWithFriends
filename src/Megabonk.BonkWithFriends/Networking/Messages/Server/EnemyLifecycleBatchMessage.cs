using System;
using System.Collections.Generic;
using Megabonk.BonkWithFriends.IO;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

// Enemy spawns, max HP changes, deaths and despawns from the host, in order. Big waves and area
// hits cause dozens per frame, so they share a packet.
[NetworkMessage(MessageType.EnemyLifecycleBatch, MessageSendFlags.ReliableNoNagle)]
internal sealed class EnemyLifecycleBatchMessage : MessageBase
{
    internal const int MaxEntries = 64;

    internal enum Kind : byte
    {
        Spawned,
        MaxHpUpdated,
        Died,
        Despawned
    }

    internal struct Entry
    {
        internal Kind Kind;
        internal uint EnemyId;
        internal int EnemyType;
        internal int Flags;

        // Spawned
        internal Vector3 Position;
        internal float Yaw; // enemies only sync yaw
        internal Vector2 VelXZ;
        internal ulong TargetSteamId;
        internal float ExtraSizeMultiplier;

        // Spawned, MaxHpUpdated
        internal float MaxHp;

        // MaxHpUpdated
        internal float Hp;

        // Died
        internal ulong KillerSteamId;
    }

    internal ulong SessionId;
    internal int RoundId;
    internal readonly List<Entry> Entries = new(MaxEntries);

    // A batch only has a few different players, so each entry stores one byte into this list
    // instead of a full Steam id.
    private readonly List<ulong> _players = new(8);

    private int PlayerIndex(ulong steamId)
    {
        int index = _players.IndexOf(steamId);
        if (index >= 0) return index;
        _players.Add(steamId);
        return _players.Count - 1;
    }

    public override void Serialize(NetworkWriter writer)
    {
        writer.Write(SessionId);
        writer.Write(RoundId);
        writer.Write7BitEncodedInt(Entries.Count);

        _players.Clear();
        foreach (var e in Entries)
        {
            if (e.Kind == Kind.Spawned) PlayerIndex(e.TargetSteamId);
            else if (e.Kind == Kind.Died) PlayerIndex(e.KillerSteamId);
        }
        writer.Write7BitEncodedInt(_players.Count);
        foreach (ulong player in _players) writer.Write(player);

        foreach (var e in Entries)
        {
            writer.Write((byte)e.Kind);
            writer.WriteVarUInt(e.EnemyId);
            writer.Write7BitEncodedInt(e.EnemyType);
            writer.Write7BitEncodedInt(e.Flags);
            switch (e.Kind)
            {
                case Kind.Spawned:
                    writer.WriteVector3(e.Position);
                    writer.Write(e.Yaw);
                    writer.WriteVector2(e.VelXZ);
                    writer.Write(e.MaxHp);
                    writer.Write7BitEncodedInt(_players.IndexOf(e.TargetSteamId));
                    writer.Write(e.ExtraSizeMultiplier);
                    break;
                case Kind.MaxHpUpdated:
                    writer.Write(e.MaxHp);
                    writer.Write(e.Hp);
                    break;
                case Kind.Died:
                    writer.Write7BitEncodedInt(_players.IndexOf(e.KillerSteamId));
                    break;
            }
        }
    }

    public override void Deserialize(NetworkReader reader)
    {
        SessionId = reader.ReadUInt64();
        RoundId = reader.ReadInt32();
        int count = reader.Read7BitEncodedInt();
        if (count < 0 || count > MaxEntries) throw new InvalidOperationException("Invalid enemy lifecycle batch size.");
        Entries.Clear();

        _players.Clear();
        int playerCount = reader.Read7BitEncodedInt();
        if (playerCount < 0 || playerCount > count) throw new InvalidOperationException("Invalid enemy lifecycle player table.");
        for (int i = 0; i < playerCount; i++) _players.Add(reader.ReadUInt64());

        for (int i = 0; i < count; i++)
        {
            var e = new Entry
            {
                Kind = (Kind)reader.ReadByte(),
                EnemyId = reader.ReadVarUInt(),
                EnemyType = reader.Read7BitEncodedInt(),
                Flags = reader.Read7BitEncodedInt()
            };
            switch (e.Kind)
            {
                case Kind.Spawned:
                    e.Position = reader.ReadVector3();
                    e.Yaw = reader.ReadSingle();
                    e.VelXZ = reader.ReadVector2();
                    e.MaxHp = reader.ReadSingle();
                    e.TargetSteamId = ReadPlayer(reader);
                    e.ExtraSizeMultiplier = reader.ReadSingle();
                    break;
                case Kind.MaxHpUpdated:
                    e.MaxHp = reader.ReadSingle();
                    e.Hp = reader.ReadSingle();
                    break;
                case Kind.Died:
                    e.KillerSteamId = ReadPlayer(reader);
                    break;
                case Kind.Despawned:
                    break;
                default:
                    throw new InvalidOperationException($"Invalid enemy lifecycle entry kind {(byte)e.Kind}.");
            }
            Entries.Add(e);
        }
    }

    private ulong ReadPlayer(NetworkReader reader)
    {
        int index = reader.Read7BitEncodedInt();
        if ((uint)index >= (uint)_players.Count) throw new InvalidOperationException("Invalid enemy lifecycle player index.");
        return _players[index];
    }
}

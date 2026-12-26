

using Megabonk.BonkWithFriends.IO;

using System;
using System.Collections.Generic;

using UnityEngine;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

// Positions and health of many enemies, sent regularly by the server.
//
// Each state stands on its own. Packets can get lost and players don't all get the same ones, so we
// can't send differences. Sorted by enemy id, each state is:
// - 1 byte: field mask (low 3 bits) and id gap to the previous one (high 5 bits, 1-31, 0 means the
//   gap follows as a varint)
// - 3 x int16 position, 1 byte yaw
// - 2 bytes velocity, if not zero
// - 1 byte turn speed, if not zero
// - 2 bytes HP fraction, if below full
// - varint: ms after the packet's earliest sample
//
// 11 bytes for a walking enemy with full HP, 9 for one standing still.
[NetworkMessage(MessageType.EnemyStateBatch, MessageSendFlags.UnreliableNoDelay)]
internal sealed class EnemyStateBatchMessage : MessageBase {
    // Estimates for the host's stats, the real size varies.
    internal const int SerializedHeaderSize = sizeof(ushort) + sizeof(ulong) + sizeof(int) + 2 + sizeof(float);
    internal const int SerializedStateSize = 12;

    internal ulong SessionId { get; set; }
    internal int RoundId { get; set; }

    private const byte HasVelocity = 1 << 0;
    private const byte HasAngularVelocity = 1 << 1;
    private const byte HasHp = 1 << 2;
    private const int IdGapShift = 3;
    private const uint MaxInlineIdGap = 31;

    internal const ushort FullHp = ushort.MaxValue;

    // Times are in ms after the packet's earliest sample. States older than 500 ms are dropped
    // before sending, so two varint bytes (16.4 s) are always enough.
    private const double TimeUnitsPerSecond = 1000.0;
    private const int MaxTimeDelta = 16383;

    // One enemy, rounded to save space.
    internal struct EnemyState {
        internal uint EnemyId;
        internal short PosX;
        internal short PosY;
        internal short PosZ;
        internal byte YawQuantized;
        internal sbyte VelX;
        internal sbyte VelZ;
        internal sbyte AngVelQuantized;
        // 0..65535 = 0..100% of maxHp, so bosses with a lot of HP fit too. The client calculates hp
        // = (HpFraction/65535) * maxHp with the latest maxHp from the host.
        internal ushort HpFraction;
        internal float ServerTime;
        // Only when receiving: the sample time in ms, to skip states older than the one we have. An
        // enemy is sampled at most every 0.1 s, so newer is always larger. Not sent.
        internal uint Seq;
    }

    // Most we accept when reading. Real packets have far fewer (see NetworkSendQueue).
    internal const int MaxStates = 1024;

    internal List<EnemyState> States { get; set; } = new(128);

    internal static readonly Comparison<EnemyState> ById = static (a, b) => a.EnemyId.CompareTo(b.EnemyId);

    // Expected size of one state. Assumes a one-byte id gap and a two-byte time, so a full packet
    // is at most about one byte per state over.
    internal static int EstimateSize(in EnemyState state) {
        int size = 1 + 1 + (3 * sizeof(short)) + sizeof(byte) + 2;
        if ((state.VelX | state.VelZ) != 0) size += 2;
        if (state.AngVelQuantized != 0) size += 1;
        if (state.HpFraction != FullHp) size += 2;
        return size;
    }

    // The id gaps need this order.
    internal void SortStates() {
        var states = States;
        for (int i = 1; i < states.Count; i++) {
            if (states[i].EnemyId >= states[i - 1].EnemyId) continue;
            states.Sort(ById);
            return;
        }
    }

    public override void Serialize(NetworkWriter writer) {
        writer.Write(SessionId);
        writer.Write(RoundId);
        writer.Write7BitEncodedInt(States.Count);
        if (States.Count == 0) return;

        SortStates();

        float baseTime = States[0].ServerTime;
        for (int i = 1; i < States.Count; i++)
            if (States[i].ServerTime < baseTime) baseTime = States[i].ServerTime;
        writer.Write(baseTime);

        uint previousId = 0;
        foreach (var state in States) {
            uint gap = state.EnemyId - previousId;
            previousId = state.EnemyId;
            bool inlineGap = gap >= 1 && gap <= MaxInlineIdGap;

            byte head = inlineGap ? (byte)(gap << IdGapShift) : (byte)0;
            bool hasVelocity = (state.VelX | state.VelZ) != 0;
            bool hasAngularVelocity = state.AngVelQuantized != 0;
            bool hasHp = state.HpFraction != FullHp;
            if (hasVelocity) head |= HasVelocity;
            if (hasAngularVelocity) head |= HasAngularVelocity;
            if (hasHp) head |= HasHp;

            writer.Write(head);
            if (!inlineGap) writer.WriteVarUInt(gap);
            writer.Write(state.PosX);
            writer.Write(state.PosY);
            writer.Write(state.PosZ);
            writer.Write(state.YawQuantized);
            if (hasVelocity) {
                writer.Write(state.VelX);
                writer.Write(state.VelZ);
            }
            if (hasAngularVelocity) writer.Write(state.AngVelQuantized);
            if (hasHp) writer.Write(state.HpFraction);

            double delta = Math.Round((state.ServerTime - (double)baseTime) * TimeUnitsPerSecond);
            writer.Write7BitEncodedInt((int)Math.Clamp(delta, 0.0, MaxTimeDelta));
        }
    }

    public override void Deserialize(NetworkReader reader) {
        SessionId = reader.ReadUInt64();
        RoundId = reader.ReadInt32();
        States.Clear();
        int count = reader.Read7BitEncodedInt();
        if (count < 0 || count > MaxStates)
            throw new InvalidOperationException("Invalid enemy state batch size.");
        if (count == 0) return;
        float baseTime = reader.ReadSingle();

        uint previousId = 0;
        for (int i = 0; i < count; i++) {
            byte head = reader.ReadByte();
            uint gap = (uint)(head >> IdGapShift);
            if (gap == 0) gap = reader.ReadVarUInt();
            previousId += gap;

            var state = new EnemyState {
                EnemyId = previousId,
                PosX = reader.ReadInt16(),
                PosY = reader.ReadInt16(),
                PosZ = reader.ReadInt16(),
                YawQuantized = reader.ReadByte(),
                HpFraction = FullHp
            };
            if ((head & HasVelocity) != 0) {
                state.VelX = reader.ReadSByte();
                state.VelZ = reader.ReadSByte();
            }
            if ((head & HasAngularVelocity) != 0) state.AngVelQuantized = reader.ReadSByte();
            if ((head & HasHp) != 0) state.HpFraction = reader.ReadUInt16();

            double time = baseTime + (uint)reader.Read7BitEncodedInt() / TimeUnitsPerSecond;
            state.ServerTime = (float)time;
            state.Seq = ToSequence(time);
            States.Add(state);
        }
    }

    // 0 means no state yet, so never return less than 1. Written so that NaN and negative times
    // become 1 too.
    private static uint ToSequence(double timeSeconds) {
        double milliseconds = timeSeconds * TimeUnitsPerSecond;
        if (!(milliseconds >= 1.0)) return 1;
        return milliseconds < uint.MaxValue ? (uint)milliseconds : uint.MaxValue;
    }
}

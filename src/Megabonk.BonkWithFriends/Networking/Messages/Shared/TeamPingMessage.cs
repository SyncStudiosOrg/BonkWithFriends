using Megabonk.BonkWithFriends.IO;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Networking.Messages.Shared;

internal enum TeamPingTarget : byte
{
    Spot,
    Enemy,
    Object
}

// A player marked a spot, enemy or object. The host passes it on and sets SteamUserId from the real sender.
[NetworkMessage(MessageType.TeamPing, MessageSendFlags.ReliableNoNagle)]
internal sealed class TeamPingMessage : MessageBase
{
    internal ulong SessionId { get; set; }
    internal int RoundId { get; set; }
    internal ulong SteamUserId { get; set; }
    internal Vector3 Position { get; set; }
    internal TeamPingTarget Target { get; set; }
    // Network id of the enemy or object.
    internal uint TargetId { get; set; }

    public override void Serialize(NetworkWriter writer)
    {
        writer.Write(SessionId);
        writer.Write(RoundId);
        writer.Write(SteamUserId);
        writer.WriteVector3(Position);
        writer.Write((byte)Target);
        writer.Write(TargetId);
    }

    public override void Deserialize(NetworkReader reader)
    {
        SessionId = reader.ReadUInt64();
        RoundId = reader.ReadInt32();
        SteamUserId = reader.ReadUInt64();
        Position = reader.ReadVector3();
        Target = (TeamPingTarget)reader.ReadByte();
        TargetId = reader.ReadUInt32();
    }
}

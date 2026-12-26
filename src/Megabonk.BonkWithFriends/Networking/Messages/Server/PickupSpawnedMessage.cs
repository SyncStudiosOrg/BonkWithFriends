using Megabonk.BonkWithFriends.IO;

using UnityEngine;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

[NetworkMessage(MessageType.PickupSpawned, MessageSendFlags.ReliableNoNagle)]
internal sealed class PickupSpawnedMessage : MessageBase {
    internal int PickupId { get; set; }
    internal int EPickup { get; set; }
    internal Vector3 Position { get; set; }
    internal int Value { get; set; }

    // Who got the kill, if this is a private XP orb. 0 for shared drops. Private orbs are only sent
    // to that player.
    internal ulong KillerSteamId { get; set; }
    internal ulong SessionId { get; set; }
    internal int RoundId { get; set; }

    public override void Serialize(NetworkWriter writer) {
        writer.Write(PickupId);
        writer.Write(EPickup);
        writer.WriteVector3(Position);
        writer.Write(Value);
        writer.Write(KillerSteamId);
        writer.Write(SessionId);
        writer.Write(RoundId);
    }

    public override void Deserialize(NetworkReader reader) {
        PickupId = reader.ReadInt32();
        EPickup = reader.ReadInt32();
        Position = reader.ReadVector3();
        Value = reader.ReadInt32();
        KillerSteamId = reader.ReadUInt64();
        SessionId = reader.ReadUInt64();
        RoundId = reader.ReadInt32();
    }
}

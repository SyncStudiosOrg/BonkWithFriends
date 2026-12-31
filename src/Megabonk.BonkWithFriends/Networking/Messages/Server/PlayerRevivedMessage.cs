using Megabonk.BonkWithFriends.IO;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

[NetworkMessage(MessageType.PlayerRevived, MessageSendFlags.ReliableNoNagle)]
internal sealed class PlayerRevivedMessage : MessageBase
{
    internal ulong PlayerSteamId { get; set; }
    internal ulong ReviverSteamId { get; set; }
    internal Vector3 RevivePosition { get; set; }

    public override void Serialize(NetworkWriter writer)
    {
        writer.Write(PlayerSteamId);
        writer.Write(ReviverSteamId);
        writer.WriteVector3(RevivePosition);
    }

    public override void Deserialize(NetworkReader reader)
    {
        PlayerSteamId = reader.ReadUInt64();
        ReviverSteamId = reader.ReadUInt64();
        RevivePosition = reader.ReadVector3();
    }
}

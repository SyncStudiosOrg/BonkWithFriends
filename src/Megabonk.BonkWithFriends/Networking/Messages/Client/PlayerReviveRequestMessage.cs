using Megabonk.BonkWithFriends.IO;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Networking.Messages.Client;

[NetworkMessage(MessageType.PlayerReviveRequest, MessageSendFlags.ReliableNoNagle)]
internal sealed class PlayerReviveRequestMessage : MessageBase
{
    internal ulong DeadPlayerSteamId { get; set; }
    internal Vector3 RevivePosition { get; set; }

    public override void Serialize(NetworkWriter writer)
    {
        writer.Write(DeadPlayerSteamId);
        writer.WriteVector3(RevivePosition);
    }

    public override void Deserialize(NetworkReader reader)
    {
        DeadPlayerSteamId = reader.ReadUInt64();
        RevivePosition = reader.ReadVector3();
    }
}

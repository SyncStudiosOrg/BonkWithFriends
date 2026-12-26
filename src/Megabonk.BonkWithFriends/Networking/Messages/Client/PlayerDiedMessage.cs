using Megabonk.BonkWithFriends.IO;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Networking.Messages.Client;

[NetworkMessage(MessageType.PlayerDied, MessageSendFlags.ReliableNoNagle)]
internal sealed class PlayerDiedMessage : MessageBase
{
    internal ulong SteamUserId { get; set; }
    internal Vector3 DeathPosition { get; set; }
    internal string PlayerName { get; set; }

    public override void Serialize(NetworkWriter writer)
    {
        writer.Write(SteamUserId);
        writer.WriteVector3(DeathPosition);
        writer.Write(PlayerName ?? string.Empty);
    }

    public override void Deserialize(NetworkReader reader)
    {
        SteamUserId = reader.ReadUInt64();
        DeathPosition = reader.ReadVector3();
        PlayerName = reader.ReadString();
    }
}

using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Shared;

[NetworkMessage(MessageType.StartChargingShrine, MessageSendFlags.ReliableNoNagle)]
internal sealed class StartChargingShrineMessage : MessageBase
{
    internal int ShrineObjectId { get; set; }
    internal ulong PlayerSteamId { get; set; }

    public override void Serialize(NetworkWriter writer)
    {
        writer.Write(ShrineObjectId);
        writer.Write(PlayerSteamId);
    }

    public override void Deserialize(NetworkReader reader)
    {
        ShrineObjectId = reader.ReadInt32();
        PlayerSteamId = reader.ReadUInt64();
    }
}
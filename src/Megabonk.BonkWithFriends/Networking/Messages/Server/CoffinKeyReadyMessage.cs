using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

// The host cleared a coffin. Clients show its key.
[NetworkMessage(MessageType.CoffinKeyReady, MessageSendFlags.ReliableNoNagle)]
internal sealed class CoffinKeyReadyMessage : MessageBase
{
    internal ulong SessionId;
    internal int RoundId, CoffinId;

    public override void Serialize(NetworkWriter writer)
    {
        writer.Write(SessionId); writer.Write(RoundId); writer.Write(CoffinId);
    }

    public override void Deserialize(NetworkReader reader)
    {
        SessionId = reader.ReadUInt64(); RoundId = reader.ReadInt32(); CoffinId = reader.ReadInt32();
    }
}

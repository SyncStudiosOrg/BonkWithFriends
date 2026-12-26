using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Shared;

// Someone took a coffin key, so everyone gets one. The host passes it on.
[NetworkMessage(MessageType.CoffinKeyTaken, MessageSendFlags.ReliableNoNagle)]
internal sealed class CoffinKeyTakenMessage : MessageBase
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

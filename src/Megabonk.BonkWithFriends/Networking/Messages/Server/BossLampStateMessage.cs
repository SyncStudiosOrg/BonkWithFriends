using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

[NetworkMessage(MessageType.BossLampState, MessageSendFlags.ReliableNoNagle)]
internal sealed class BossLampStateMessage : MessageBase
{
    internal ulong SessionId { get; set; }
    internal int RoundId { get; set; }
    internal int LampId { get; set; }
    internal bool IsTurnedOn { get; set; }

    public override void Serialize(NetworkWriter writer)
    {
        writer.Write(SessionId);
        writer.Write(RoundId);
        writer.Write(LampId);
        writer.Write(IsTurnedOn);
    }

    public override void Deserialize(NetworkReader reader)
    {
        SessionId = reader.ReadUInt64();
        RoundId = reader.ReadInt32();
        LampId = reader.ReadInt32();
        IsTurnedOn = reader.ReadBoolean();
    }
}

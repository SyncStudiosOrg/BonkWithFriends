using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

[NetworkMessage(MessageType.WaveFinalCue, MessageSendFlags.ReliableNoNagle)]
internal sealed class WaveFinalCueMessage : MessageBase {
    internal ulong SessionId { get; set; }
    internal int RoundId { get; set; }
    internal float StageTimer { get; set; }
    internal float FinalSwarmTimer { get; set; }

    public override void Serialize(NetworkWriter writer) {
        writer.Write(SessionId);
        writer.Write(RoundId);
        writer.Write(StageTimer);
        writer.Write(FinalSwarmTimer);
    }
    public override void Deserialize(NetworkReader reader) {
        SessionId = reader.ReadUInt64();
        RoundId = reader.ReadInt32();
        StageTimer = reader.ReadSingle();
        FinalSwarmTimer = reader.ReadSingle();
    }
}

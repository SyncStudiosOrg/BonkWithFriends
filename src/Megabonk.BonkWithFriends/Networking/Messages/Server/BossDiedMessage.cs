using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Server;

[NetworkMessage(MessageType.BossDied, MessageSendFlags.ReliableNoNagle)]
internal sealed class BossDiedMessage : MessageBase {
    // OnBossDied calls this isLastStage, but A_BossDefeated passes CanSpawnPortal().
    internal bool IsOpeningPortal { get; set; }
    internal float HostTime { get; set; }
    internal ulong SessionId { get; set; }
    internal int RoundId { get; set; }
    internal float StageTimer { get; set; }

    public override void Serialize(NetworkWriter writer) {
        writer.Write(IsOpeningPortal);
        writer.Write(HostTime);
        writer.Write(SessionId);
        writer.Write(RoundId);
        writer.Write(StageTimer);
    }

    public override void Deserialize(NetworkReader reader) {
        IsOpeningPortal = reader.ReadBoolean();
        HostTime = reader.ReadSingle();
        SessionId = reader.ReadUInt64();
        RoundId = reader.ReadInt32();
        StageTimer = reader.ReadSingle();
    }
}

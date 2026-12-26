using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Shared;

[NetworkMessage(MessageType.PlayerState, MessageSendFlags.ReliableNoNagle)]
internal sealed class PlayerStateMessage : MessageBase {
    // 0 = the sender, otherwise relayed for this player.
    internal ulong SteamUserId { get; set; }

    internal int Hp { get; set; }
    internal int MaxHp { get; set; }
    internal float Shield { get; set; }
    internal float MaxShield { get; set; }
    internal bool IsDead { get; set; }

    public override void Serialize(NetworkWriter writer) {
        writer.Write(SteamUserId);
        writer.Write(Hp);
        writer.Write(MaxHp);
        writer.Write(Shield);
        writer.Write(MaxShield);
        writer.Write(IsDead);
    }

    public override void Deserialize(NetworkReader reader) {
        SteamUserId = reader.ReadUInt64();
        Hp = reader.ReadInt32();
        MaxHp = reader.ReadInt32();
        Shield = reader.ReadSingle();
        MaxShield = reader.ReadSingle();
        IsDead = reader.ReadBoolean();
    }
}
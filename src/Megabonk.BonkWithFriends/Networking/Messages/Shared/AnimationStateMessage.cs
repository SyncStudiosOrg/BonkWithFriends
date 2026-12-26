using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Shared;

[NetworkMessage(MessageType.AnimationState, MessageSendFlags.UnreliableNoDelay)]
internal sealed class AnimationStateMessage : MessageBase {
    // 0 = the sender, otherwise relayed for this player.
    internal ulong SteamUserId { get; set; }

    // With bit 7 set these are five animator bools, otherwise an old movement state.
    internal byte StateFlags { get; set; }

    public override void Serialize(NetworkWriter writer) {
        writer.Write(SteamUserId);
        writer.Write(StateFlags);
    }

    public override void Deserialize(NetworkReader reader) {
        SteamUserId = reader.ReadUInt64();
        StateFlags = reader.ReadByte();
    }
}

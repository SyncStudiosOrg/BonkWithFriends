using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Shared;

[NetworkMessage(MessageType.PauseState, MessageSendFlags.ReliableNoNagle)]
internal sealed class PauseStateMessage : MessageBase
{
    internal ulong SteamUserId { get; set; }
    internal bool IsPaused { get; set; }

    public override void Serialize(NetworkWriter writer)
    {
        writer.Write(SteamUserId);
        writer.Write(IsPaused);
    }

    public override void Deserialize(NetworkReader reader)
    {
        SteamUserId = reader.ReadUInt64();
        IsPaused = reader.ReadBoolean();
    }
}

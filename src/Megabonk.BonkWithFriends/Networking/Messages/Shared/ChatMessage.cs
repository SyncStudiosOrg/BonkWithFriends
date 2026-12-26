using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Shared;

[NetworkMessage(MessageType.Chat, MessageSendFlags.ReliableNoNagle)]
internal sealed class ChatMessage : MessageBase
{
    // Set by the server. Ignored when a client sends it.
    public ulong SenderSteamId { get; set; }

    public string Text { get; set; } = string.Empty;

    public ChatMessage() { }

    public ChatMessage(string text)
    {
        Text = text;
    }

    public override void Serialize(NetworkWriter writer)
    {
        writer.Write(SenderSteamId);
        writer.Write(Text ?? string.Empty);
    }

    public override void Deserialize(NetworkReader reader)
    {
        SenderSteamId = reader.ReadUInt64();
        Text = reader.ReadString();
    }
}

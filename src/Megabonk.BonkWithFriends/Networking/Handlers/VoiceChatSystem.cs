using Megabonk.BonkWithFriends.Managers.Voice;
using Megabonk.BonkWithFriends.Networking.Messages;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Networking.Steam;

namespace Megabonk.BonkWithFriends.Networking.Handlers;

// Static handler, so it runs on the host and on clients. The host plays the voice and passes it on
// to everyone but the speaker, clients just play it. Same idea as chat.
internal static class VoiceChatSystem {
    // Reused. Relayed and decoded before the next message comes in.
    private static readonly VoiceDataMessage _voiceScratch = new();

    [NetworkMessageHandler(MessageType.Voice)]
    internal static void HandleVoice(SteamNetworkMessage steamNetworkMessage) {
        var msg = _voiceScratch;
        steamNetworkMessage.Deserialize(msg);
        try {
            // VoiceDataMessage.Deserialize leaves bad or oversized data empty.
            if (msg.Data == null || msg.DataLength <= 0 || msg.DataLength > VoiceDataMessage.MaxDataBytes)
                return;

            // Use the real sender, not the id in the message.
            var senderSteamId = steamNetworkMessage.SteamUserId;
            ulong speakerId = senderSteamId.m_SteamID;

            if (SteamNetworkServer.Instance != null) {
                msg.SenderSteamId = senderSteamId.m_SteamID;
                SteamNetworkServer.Instance.BroadcastMessageExcept(msg, senderSteamId);
            } else if (msg.SenderSteamId != 0) {
                // Client: everything comes from the host, so use the speaker id it wrote. Otherwise
                // every player would sound like the host.
                speakerId = msg.SenderSteamId;
            }

            // The speaker isn't in the relay above, so this is never our own voice.
            VoiceChatManager.Instance?.EnqueuePlayback(speakerId, msg.Data, msg.DataLength);
        } finally {
            msg.ReturnPooledData();
        }
    }
}

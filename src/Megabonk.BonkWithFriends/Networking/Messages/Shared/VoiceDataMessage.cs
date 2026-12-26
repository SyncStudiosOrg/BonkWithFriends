using System;
using System.Buffers;

using Megabonk.BonkWithFriends.IO;

namespace Megabonk.BonkWithFriends.Networking.Messages.Shared;

// A bit of voice from one speaker. The host passes it on to everyone else. Sent unreliable and
// without delay, since a missing 20-100 ms is hard to hear but late audio is worse.
[NetworkMessage(MessageType.Voice, MessageSendFlags.UnreliableNoDelay)]
internal sealed class VoiceDataMessage : MessageBase {
    // Largest chunk we accept. Same as VoiceChatManager's buffer, and keeps a bad length from
    // allocating a huge array.
    internal const int MaxDataBytes = 8192;

    // Rented when receiving, so we don't allocate per packet. This message owns it until
    // ReturnPooledData.
    private byte[] _rentedData;

    // Set by the host. Ignored when a client sends it, the host uses the real sender.
    public ulong SenderSteamId { get; set; }

    // Only the first DataLength bytes are valid, the array can be bigger.
    public byte[] Data { get; set; }

    public int DataLength { get; set; }

    public VoiceDataMessage() { }

    public override void Serialize(NetworkWriter writer) {
        writer.Write(SenderSteamId);

        int length = Data != null ? DataLength : 0;
        if (length < 0 || length > MaxDataBytes || Data == null)
            length = 0;
        else if (length > Data.Length)
            length = Data.Length;
        writer.Write(length);
        if (length > 0)
            writer.Write(Data, 0, length);
    }

    public override void Deserialize(NetworkReader reader) {
        ReturnPooledData();
        SenderSteamId = reader.ReadUInt64();

        int length = reader.ReadInt32();
        DataLength = 0;
        Data = Array.Empty<byte>();

        // Bad or too big, so don't read it. The rest of the packet is dropped with the message.
        if (length <= 0 || length > MaxDataBytes || !HasRemainingBytes(reader, length))
            return;

        byte[] rented = ArrayPool<byte>.Shared.Rent(length);
        try {
            int offset = 0;
            while (offset < length) {
                int read = reader.Read(rented, offset, length - offset);
                if (read <= 0)
                    return;
                offset += read;
            }

            _rentedData = rented;
            Data = rented;
            DataLength = length;
            rented = null; // ReturnPooledData gives it back
        } finally {
            if (rented != null)
                ArrayPool<byte>.Shared.Return(rented);
        }
    }

    // Call after relaying and decoding. Does nothing for messages we send, they use the capture
    // buffer.
    internal void ReturnPooledData() {
        if (_rentedData != null) {
            ArrayPool<byte>.Shared.Return(_rentedData);
            _rentedData = null;
        }

        Data = Array.Empty<byte>();
        DataLength = 0;
    }

    private static bool HasRemainingBytes(NetworkReader reader, int length) {
        try {
            var stream = reader.BaseStream;
            return !stream.CanSeek || stream.Length - stream.Position >= length;
        } catch {
            // We can't check the length, so don't trust it.
            return false;
        }
    }
}

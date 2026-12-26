using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Megabonk.BonkWithFriends.IO;
using Steamworks;

namespace Megabonk.BonkWithFriends.Networking.Messages;

// Owned by one queue or handler until Dispose. Messages to several players share the same bytes,
// and the buffer goes back to the pool when the last one is done.
internal sealed class SteamNetworkMessage : IDisposable
{
    private static readonly Stack<SteamNetworkMessage> Pool = new();
    private readonly PacketStream _stream = new();
    private readonly NetworkWriter _writer;
    private readonly NetworkReader _reader;
    private bool _disposed = true;
    private bool _received;
    private bool _sharedForSending;
    private bool _reusable;

    internal MessageType Type;
    internal MessageSendFlags SendFlags;
    internal CSteamID SteamUserId;
    internal HSteamNetConnection SteamNetConnectionHandle;

    private SteamNetworkMessage()
    {
        _writer = new NetworkWriter(_stream, Encoding.UTF8, leaveOpen: true);
        _reader = new NetworkReader(_stream, new UTF8Encoding(false, throwOnInvalidBytes: true), leaveOpen: true);
    }

    private static SteamNetworkMessage Take()
    {
        SteamNetworkMessage frame;
        lock (Pool) frame = Pool.Count > 0 ? Pool.Pop() : new SteamNetworkMessage();
        frame._disposed = false;
        frame._reusable = true;
        return frame;
    }
    private static void Validate(CSteamID user, HSteamNetConnection connection, MessageType type)
    {
        if (user == CSteamID.Nil) throw new ArgumentNullException(nameof(user));
        if (connection == HSteamNetConnection.Invalid) throw new ArgumentNullException(nameof(connection));
        if (type == MessageType.None) throw new ArgumentOutOfRangeException(nameof(type));
    }
    internal static SteamNetworkMessage Rent(CSteamID user, HSteamNetConnection connection,
        MessageType type, MessageSendFlags flags, int initialCapacity = 256)
    {
        Validate(user, connection, type);
        var frame = Take();
        try
        {
            frame.SteamUserId = user;
            frame.SteamNetConnectionHandle = connection;
            frame.Type = type;
            frame.SendFlags = flags;
            frame._stream.Initialize(initialCapacity);
            return frame;
        }
        catch { frame.Dispose(); throw; }
    }
    internal static SteamNetworkMessage Rent(SteamNetworkingMessage_t message, bool safeReadingAndWriting)
    {
        if (message.m_pData == IntPtr.Zero) throw new ArgumentNullException(nameof(message.m_pData));
        if (message.m_cbSize < sizeof(MessageType)) throw new ArgumentOutOfRangeException(nameof(message.m_cbSize));
        var frame = Take();
        try
        {
            frame._received = true;
            frame._stream.Initialize(message.m_pData, message.m_cbSize, safeReadingAndWriting);
            frame.Type = frame._reader.ReadMessageType();
            var identity = message.m_identityPeer;
            frame.SteamUserId = identity.GetSteamID();
            frame.SteamNetConnectionHandle = message.m_conn;
            Validate(frame.SteamUserId, frame.SteamNetConnectionHandle, frame.Type);
            return frame;
        }
        catch { frame.Dispose(); throw; }
    }
    internal TMsg Deserialize<TMsg>() where TMsg : MessageBase, new()
    {
        var payload = new TMsg();
        Deserialize(payload);
        return payload;
    }
    internal void Deserialize<TMsg>(TMsg payload) where TMsg : MessageBase
    {
        if (_disposed) throw new ObjectDisposedException(nameof(SteamNetworkMessage));
        if (!_received) throw new InvalidOperationException("Only received messages can be deserialized.");
        try { payload.Deserialize(_reader); }
        catch
        {
            // After a bad string the BinaryReader can keep broken UTF-8 state.
            _reusable = false;
            throw;
        }
    }
    internal void Serialize<TMsg>(TMsg payload) where TMsg : MessageBase
    {
        if (_disposed) throw new ObjectDisposedException(nameof(SteamNetworkMessage));
        if (_received || _sharedForSending) throw new InvalidOperationException("A shared or received payload cannot be modified.");
        if (payload == null) throw new ArgumentNullException(nameof(payload));
        try
        {
            _stream.SetLength(0);
            _stream.Position = 0;
            _writer.WriteMessageType(Type);
            payload.Serialize(_writer);
        }
        catch { _reusable = false; throw; }
    }
    internal SteamNetworkMessage CreateForRecipient(CSteamID user, HSteamNetConnection connection)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(SteamNetworkMessage));
        if (_received || _stream.Length < sizeof(MessageType)) throw new InvalidOperationException("Only completed send payloads can be shared.");
        Validate(user, connection, Type);
        var frame = Take();
        try
        {
            frame.SteamUserId = user;
            frame.SteamNetConnectionHandle = connection;
            frame.Type = Type;
            frame.SendFlags = SendFlags;
            frame._stream.ShareFrom(_stream);
            frame._sharedForSending = _sharedForSending = true;
            return frame;
        }
        catch { frame.Dispose(); throw; }
    }
    internal byte[] ToArray() => _stream.Buffer?.AsSpan(0, checked((int)_stream.Length)).ToArray();
    internal byte[] GetBuffer() => _stream.Buffer;
    internal bool TryGetBuffer(out ArraySegment<byte> buffer)
    {
        buffer = _stream.Buffer == null ? default : new ArraySegment<byte>(_stream.Buffer, 0, checked((int)_stream.Length));
        return buffer.Array != null;
    }
    internal long GetLength() => _stream.Length;
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _stream.Reset();
        _received = _sharedForSending = false;
        Type = MessageType.None;
        SendFlags = default;
        SteamUserId = default;
        SteamNetConnectionHandle = default;
        if (_reusable) lock (Pool) if (Pool.Count < 512) Pool.Push(this);
    }
}

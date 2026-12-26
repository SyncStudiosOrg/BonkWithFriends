using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace Megabonk.BonkWithFriends.IO;

// Reusable stream for packets. Sent messages share a pooled, ref-counted buffer.
internal sealed class PacketStream : Stream
{
    private sealed class BufferLease
    {
        private static readonly Stack<BufferLease> Pool = new();
        internal byte[] Bytes;
        private int _references;

        internal static BufferLease Rent(int capacity)
        {
            BufferLease lease;
            lock (Pool) lease = Pool.Count > 0 ? Pool.Pop() : new BufferLease();
            lease.Bytes = ArrayPool<byte>.Shared.Rent(Math.Max(64, capacity));
            lease._references = 1;
            return lease;
        }
        internal void Retain() => Interlocked.Increment(ref _references);
        internal void Release()
        {
            if (Interlocked.Decrement(ref _references) != 0) return;
            ArrayPool<byte>.Shared.Return(Bytes);
            Bytes = null;
            lock (Pool) if (Pool.Count < 512) Pool.Push(this);
        }
    }

    private BufferLease _lease;
    private IntPtr _borrowed;
    private int _length, _position;
    private bool _readOnly;
    internal byte[] Buffer => _lease?.Bytes;

    internal void Initialize(int capacity)
    {
        Reset();
        _lease = BufferLease.Rent(capacity);
    }
    internal void Initialize(IntPtr source, int length, bool copy)
    {
        Reset();
        if (copy)
        {
            _lease = BufferLease.Rent(length);
            Marshal.Copy(source, _lease.Bytes, 0, length);
        }
        else _borrowed = source;
        _length = length;
        _readOnly = true;
    }
    internal void ShareFrom(PacketStream source)
    {
        if (source._lease == null) throw new InvalidOperationException("Borrowed receive buffers cannot be shared.");
        Reset();
        source._readOnly = true;
        _readOnly = true;
        _lease = source._lease;
        _lease.Retain();
        _length = source._length;
    }
    internal void Reset()
    {
        _lease?.Release();
        _lease = null;
        _borrowed = IntPtr.Zero;
        _length = _position = 0;
        _readOnly = false;
    }
    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => !_readOnly;
    public override long Length => _length;
    public override long Position
    {
        get => _position;
        set => _position = value >= 0 && value <= int.MaxValue ? (int)value : throw new ArgumentOutOfRangeException(nameof(value));
    }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin)
    {
        Position = checked(offset + (origin switch { SeekOrigin.Begin => 0, SeekOrigin.Current => _position,
            SeekOrigin.End => _length, _ => throw new ArgumentOutOfRangeException(nameof(origin)) }));
        return Position;
    }
    private void EnsureCapacity(int capacity)
    {
        if (_readOnly) throw new InvalidOperationException("A shared or received packet is read-only.");
        if (_lease != null && capacity <= _lease.Bytes.Length) return;
        var replacement = BufferLease.Rent(Math.Max(capacity, _lease?.Bytes.Length * 2 ?? 64));
        if (_length > 0) _lease.Bytes.AsSpan(0, _length).CopyTo(replacement.Bytes);
        _lease?.Release();
        _lease = replacement;
    }
    public override void SetLength(long value)
    {
        if (value < 0 || value > int.MaxValue) throw new ArgumentOutOfRangeException(nameof(value));
        int length = (int)value;
        EnsureCapacity(length);
        if (length > _length) Array.Clear(_lease.Bytes, _length, length - _length);
        _length = length;
        if (_position > length) _position = length;
    }
    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
    public override unsafe int Read(Span<byte> buffer)
    {
        int count = Math.Min(buffer.Length, Math.Max(0, _length - _position));
        if (count == 0) return 0;
        if (_lease != null) _lease.Bytes.AsSpan(_position, count).CopyTo(buffer);
        else new ReadOnlySpan<byte>((byte*)_borrowed + _position, count).CopyTo(buffer);
        _position += count;
        return count;
    }
    public override int ReadByte()
    {
        Span<byte> value = stackalloc byte[1];
        return Read(value) == 0 ? -1 : value[0];
    }
    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
    public override void Write(ReadOnlySpan<byte> buffer)
    {
        int end = checked(_position + buffer.Length);
        EnsureCapacity(end);
        if (_position > _length) Array.Clear(_lease.Bytes, _length, _position - _length);
        buffer.CopyTo(_lease.Bytes.AsSpan(_position));
        _position = end;
        _length = Math.Max(_length, end);
    }
    public override void WriteByte(byte value)
    {
        Span<byte> bytes = stackalloc byte[1];
        bytes[0] = value;
        Write(bytes);
    }
}

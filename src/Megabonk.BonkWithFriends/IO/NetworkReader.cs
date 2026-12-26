using Megabonk.BonkWithFriends.Networking.Messages;

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

using UnityEngine;

namespace Megabonk.BonkWithFriends.IO;

internal sealed class NetworkReader : BinaryReader {
    internal NetworkReader(Stream input) : base(input) {

    }

    internal NetworkReader(Stream input, Encoding encoding) : base(input, encoding) {

    }

    internal NetworkReader(Stream input, Encoding encoding, bool leaveOpen) : base(input, encoding, leaveOpen) {

    }

    internal Vector2 ReadVector2() {
        return new Vector2(ReadSingle(), ReadSingle());
    }

    internal Vector3 ReadVector3() {
        return new Vector3(ReadSingle(), ReadSingle(), ReadSingle());
    }

    internal Vector3 ReadVector3Fast() {
        Span<byte> buffer = stackalloc byte[sizeof(float) * 3];
        var bytesRead = Read(buffer);
        return new Vector3(BinaryPrimitives.ReadSingleLittleEndian(buffer.Slice(0, sizeof(float))), BinaryPrimitives.ReadSingleLittleEndian(buffer.Slice(sizeof(float), sizeof(float) * 2)), BinaryPrimitives.ReadSingleLittleEndian(buffer.Slice(sizeof(float) * 2, sizeof(float) * 3)));
    }

    internal Vector4 ReadVector4() {
        return new Vector4(ReadSingle(), ReadSingle(), ReadSingle(), ReadSingle());
    }

    internal Quaternion ReadQuaternion() {
        return new Quaternion(ReadSingle(), ReadSingle(), ReadSingle(), ReadSingle());
    }

    internal Quaternion ReadQuaternionFast() {
        Span<byte> buffer = stackalloc byte[sizeof(float) * 4];
        var bytesRead = Read(buffer);
        return new Quaternion(BinaryPrimitives.ReadSingleLittleEndian(buffer.Slice(0, sizeof(float))), BinaryPrimitives.ReadSingleLittleEndian(buffer.Slice(sizeof(float), sizeof(float) * 2)), BinaryPrimitives.ReadSingleLittleEndian(buffer.Slice(sizeof(float) * 2, sizeof(float) * 3)), BinaryPrimitives.ReadSingleLittleEndian(buffer.Slice(sizeof(float) * 3, sizeof(float) * 4)));
    }

    internal uint ReadVarUInt() => (uint)Read7BitEncodedInt();

    internal Quaternion ReadQuaternionCompressed() {
        int largest = ReadByte();
        if (largest > 3)
            throw new InvalidDataException("Invalid compressed quaternion.");
        float a = ReadInt16() / NetworkWriter.QuaternionComponentScale;
        float b = ReadInt16() / NetworkWriter.QuaternionComponentScale;
        float c = ReadInt16() / NetworkWriter.QuaternionComponentScale;
        float dropped = MathF.Sqrt(MathF.Max(0f, 1f - a * a - b * b - c * c));
        return largest switch {
            0 => new Quaternion(dropped, a, b, c),
            1 => new Quaternion(a, dropped, b, c),
            2 => new Quaternion(a, b, dropped, c),
            _ => new Quaternion(a, b, c, dropped),
        };
    }

    internal (Quaternion rotation, Vector3 position) ReadTransform() {
        return (ReadQuaternion(), ReadVector3());
    }

    internal Ray ReadRay() {
        return new Ray(ReadVector3(), ReadVector3());
    }

    internal Rect ReadRect() {
        return new Rect(ReadSingle(), ReadSingle(), ReadSingle(), ReadSingle());
    }

    internal Matrix4x4 ReadMatrix4x4() {
        return new Matrix4x4(ReadVector4(), ReadVector4(), ReadVector4(), ReadVector4());
    }

    internal Color ReadColor() {
        return new Color(ReadSingle(), ReadSingle(), ReadSingle(), ReadSingle());
    }

    internal Color32 ReadColor32() {
        return new Color32(ReadByte(), ReadByte(), ReadByte(), ReadByte());
    }

    internal MessageType ReadMessageType() {
        return (MessageType)ReadUInt16();
    }
}

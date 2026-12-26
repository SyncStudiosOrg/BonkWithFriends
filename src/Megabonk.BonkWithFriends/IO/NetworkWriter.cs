using Megabonk.BonkWithFriends.Networking.Messages;

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using UnityEngine;

namespace Megabonk.BonkWithFriends.IO;

internal sealed class NetworkWriter : BinaryWriter {
    internal NetworkWriter(Stream output) : base(output) {

    }

    internal NetworkWriter(Stream output, Encoding encoding) : base(output, encoding) {

    }

    internal NetworkWriter(Stream output, Encoding encoding, bool leaveOpen) : base(output, encoding, leaveOpen) {

    }

    internal void WriteVector2(Vector2 vector2) {
        Write(vector2.x);
        Write(vector2.y);
    }

    internal void WriteVector3(Vector3 vector3) {
        Write(vector3.x);
        Write(vector3.y);
        Write(vector3.z);
    }

    internal void WriteVector3Fast(Vector3 vector3) {
        Span<byte> buffer = stackalloc byte[sizeof(float) * 3];
        BinaryPrimitives.WriteSingleLittleEndian(buffer, vector3.x);
        BinaryPrimitives.WriteSingleLittleEndian(buffer, vector3.y);
        BinaryPrimitives.WriteSingleLittleEndian(buffer, vector3.z);
        OutStream.Write(buffer);
    }

    internal void WriteVector4(Vector4 vector4) {
        Write(vector4.x);
        Write(vector4.y);
        Write(vector4.z);
        Write(vector4.w);
    }

    internal void WriteQuaternion(Quaternion quaternion) {
        Write(quaternion.x);
        Write(quaternion.y);
        Write(quaternion.z);
        Write(quaternion.w);
    }

    internal void WriteQuaternionFast(Quaternion quaternion) {
        Span<byte> buffer = stackalloc byte[sizeof(float) * 4];
        BinaryPrimitives.WriteSingleLittleEndian(buffer, quaternion.x);
        BinaryPrimitives.WriteSingleLittleEndian(buffer, quaternion.y);
        BinaryPrimitives.WriteSingleLittleEndian(buffer, quaternion.z);
        BinaryPrimitives.WriteSingleLittleEndian(buffer, quaternion.w);
        OutStream.Write(buffer);
    }

    internal void WriteVarUInt(uint value) => Write7BitEncodedInt((int)value);

    // Smallest-three: leave out the largest component and rebuild it from the unit length. The
    // other three fit in [-1/sqrt2, 1/sqrt2] and are sent as 16-bit ints (7 bytes instead of 16).
    internal const float QuaternionComponentScale = 32767f / 0.70710677f;

    internal void WriteQuaternionCompressed(Quaternion q) {
        float x = q.x, y = q.y, z = q.z, w = q.w;
        float magnitude = MathF.Sqrt(x * x + y * y + z * z + w * w);
        if (!(magnitude > 1e-6f) || !float.IsFinite(magnitude)) {
            x = y = z = 0f; w = 1f; magnitude = 1f;
        }
        x /= magnitude; y /= magnitude; z /= magnitude; w /= magnitude;

        byte largest = 0;
        float max = MathF.Abs(x);
        if (MathF.Abs(y) > max) { largest = 1; max = MathF.Abs(y); }
        if (MathF.Abs(z) > max) { largest = 2; max = MathF.Abs(z); }
        if (MathF.Abs(w) > max) largest = 3;

        float a, b, c, dropped;
        switch (largest) {
            case 0: dropped = x; a = y; b = z; c = w; break;
            case 1: dropped = y; a = x; b = z; c = w; break;
            case 2: dropped = z; a = x; b = y; c = w; break;
            default: dropped = w; a = x; b = y; c = z; break;
        }
        // q and -q are the same rotation. Flip it so the missing component is positive.
        if (dropped < 0f) { a = -a; b = -b; c = -c; }

        Write(largest);
        Write(QuantizeQuaternionComponent(a));
        Write(QuantizeQuaternionComponent(b));
        Write(QuantizeQuaternionComponent(c));
    }

    private static short QuantizeQuaternionComponent(float value)
        => (short)Math.Clamp((int)MathF.Round(value * QuaternionComponentScale), -32767, 32767);

    internal void WriteTransform(Transform transform) {
        WriteQuaternion(transform.rotation);
        WriteVector3(transform.position);
    }

    internal void WriteRay(Ray ray) {
        WriteVector3(ray.origin);
        WriteVector3(ray.direction);
    }

    internal void WriteRect(Rect rect) {
        Write(rect.x);
        Write(rect.y);
        Write(rect.width);
        Write(rect.height);
    }

    internal void WriteMatrix4x4(Matrix4x4 matrix) {
        Write(matrix.m00);
        Write(matrix.m01);
        Write(matrix.m02);
        Write(matrix.m03);
        Write(matrix.m10);
        Write(matrix.m11);
        Write(matrix.m12);
        Write(matrix.m13);
        Write(matrix.m20);
        Write(matrix.m21);
        Write(matrix.m22);
        Write(matrix.m23);
        Write(matrix.m30);
        Write(matrix.m31);
        Write(matrix.m32);
        Write(matrix.m33);
    }

    internal void WriteColor(Color color) {
        Write(color.r);
        Write(color.g);
        Write(color.b);
        Write(color.a);
    }

    internal void WriteColor32(Color32 color32) {
        Write(color32.r);
        Write(color32.g);
        Write(color32.b);
        Write(color32.a);
    }

    internal void WriteMessageType(MessageType messageType) {
        Write((ushort)messageType);
    }
}

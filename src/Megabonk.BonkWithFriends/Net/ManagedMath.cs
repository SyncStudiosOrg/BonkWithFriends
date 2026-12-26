using System;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Net;

// Unity's own operators and Mathf call into IL2CPP and allocate. These only use the plain fields.
internal static class ManagedMath
{
    internal const float Rad2Deg = 180f / MathF.PI;
    internal const float Deg2Rad = MathF.PI / 180f;
    internal static Vector3 Vec(float x, float y, float z) => new() { x = x, y = y, z = z };
    internal static Vector2 Vec2(float x, float y) => new() { x = x, y = y };
    internal static Quaternion Quat(float x, float y, float z, float w) => new() { x = x, y = y, z = z, w = w };
    internal static Vector3 Add(Vector3 a, Vector3 b) => Vec(a.x + b.x, a.y + b.y, a.z + b.z);
    internal static Vector3 Scale(Vector3 v, float s) => Vec(v.x * s, v.y * s, v.z * s);
    internal static float DistanceSq(Vector3 a, Vector3 b)
    {
        float x = a.x - b.x, y = a.y - b.y, z = a.z - b.z;
        return x * x + y * y + z * z;
    }
    internal static float Lerp(float a, float b, float t) => a + (b - a) * Math.Clamp(t, 0f, 1f);
    internal static Vector3 Lerp(Vector3 a, Vector3 b, float xz, float y) =>
        Vec(Lerp(a.x, b.x, xz), Lerp(a.y, b.y, y), Lerp(a.z, b.z, xz));
    internal static float DeltaAngle(float current, float target)
    {
        float delta = Repeat(target - current, 360f);
        return delta > 180f ? delta - 360f : delta;
    }
    internal static float Repeat(float value, float length) =>
        Math.Clamp(value - MathF.Floor(value / length) * length, 0f, length);
    internal static Quaternion YawRotation(float degrees)
    {
        float half = degrees * (MathF.PI / 360f);
        return Quat(0f, MathF.Sin(half), 0f, MathF.Cos(half));
    }
    // Unity uses Z-X-Y order. Looking straight up or down, Y is zero and Z takes over. From
    // Unity.Mathematics math.EulerZXY.
    internal static float Yaw(Quaternion q)
    {
        float sinPitch = 2f * (q.w * q.x - q.y * q.z);
        const float cutoff = (1f - 2e-6f) * (1f - 2e-6f);
        float yaw = sinPitch * sinPitch < cutoff
            ? MathF.Atan2(2f * (q.x * q.z + q.w * q.y), q.z * q.z + q.w * q.w - q.x * q.x - q.y * q.y)
            : 0f;
        float degrees = yaw * Rad2Deg;
        // Same tolerance as Unity's Internal_MakePositive.
        if (degrees < -0.0001f * Rad2Deg) degrees += 360f;
        if (degrees > 360f - 0.0001f * Rad2Deg) degrees -= 360f;
        return degrees;
    }
    internal static Quaternion Slerp(Quaternion a, Quaternion b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        float dot = a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w;
        if (dot < 0f)
        {
            dot = -dot;
            b = Quat(-b.x, -b.y, -b.z, -b.w);
        }
        float left, right;
        if (dot < 0.9995f)
        {
            float angle = MathF.Acos(Math.Clamp(dot, -1f, 1f));
            float invSin = 1f / MathF.Sin(angle);
            left = MathF.Sin((1f - t) * angle) * invSin;
            right = MathF.Sin(t * angle) * invSin;
        }
        else
        {
            left = 1f - t;
            right = t;
        }
        var q = Quat(left * a.x + right * b.x, left * a.y + right * b.y,
            left * a.z + right * b.z, left * a.w + right * b.w);
        float lengthSq = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
        if (lengthSq < 1e-12f) return Quat(0f, 0f, 0f, 1f);
        float invLength = 1f / MathF.Sqrt(lengthSq);
        return Quat(q.x * invLength, q.y * invLength, q.z * invLength, q.w * invLength);
    }
}

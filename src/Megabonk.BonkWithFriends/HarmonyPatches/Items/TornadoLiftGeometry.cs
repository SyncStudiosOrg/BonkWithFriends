using System;
using System.Numerics;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Items;

internal static class TornadoLiftGeometry
{
    // Squared distance between two capsule axes. Also handles parallel axes and capsules flattened
    // to a sphere.
    internal static bool Overlaps(Vector3 a0, Vector3 a1, float aRadius,
        Vector3 b0, Vector3 b1, float bRadius)
    {
        Vector3 u = a1 - a0, v = b1 - b0, w = a0 - b0;
        float a = Vector3.Dot(u, u), b = Vector3.Dot(u, v), c = Vector3.Dot(v, v);
        float d = Vector3.Dot(u, w), e = Vector3.Dot(v, w);
        const float epsilon = 1e-8f;
        float s, t;
        if (a <= epsilon)
        {
            s = 0f;
            t = c <= epsilon ? 0f : Math.Clamp(e / c, 0f, 1f);
        }
        else if (c <= epsilon)
        {
            t = 0f;
            s = Math.Clamp(-d / a, 0f, 1f);
        }
        else
        {
            float denominator = a * c - b * b;
            s = denominator > epsilon * a * c
                ? Math.Clamp((b * e - c * d) / denominator, 0f, 1f) : 0f;
            t = (b * s + e) / c;
            if (t < 0f) { t = 0f; s = Math.Clamp(-d / a, 0f, 1f); }
            else if (t > 1f) { t = 1f; s = Math.Clamp((b - d) / a, 0f, 1f); }
        }
        float radius = aRadius + bRadius;
        return Vector3.DistanceSquared(a0 + s * u, b0 + t * v) <= radius * radius;
    }
}

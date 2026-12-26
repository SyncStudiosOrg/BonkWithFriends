using System;

namespace Megabonk.BonkWithFriends.Net
{
    public static class Quant
    {
        // 0.25 gives a short a range of +/-8191 units. Crypts are around 5000 and the graveyard
        // boss room around 7500, and enemies past the limit would freeze at the edge. The client's
        // interpolation hides the 25 cm steps.
        //
        // Rounds ties to even, like Unity's RoundToInt. Clamp before casting.
        private static float Round(float value) => MathF.Round(value, MidpointRounding.ToEven);

        public const float POS_UNIT = 0.25f;
        public static short QPos(float v)  => (short)Math.Clamp(Round(v / POS_UNIT), short.MinValue, short.MaxValue);
        public static float DPos(short q)  => q * POS_UNIT;

        public const float VEL_UNIT = 0.16f;
        public static sbyte QVel(float v)  => (sbyte)Math.Clamp(Round(v / VEL_UNIT), sbyte.MinValue, sbyte.MaxValue);
        public static float DVel(sbyte q)  => q * VEL_UNIT;

        public static byte QYaw(float deg) => (byte)Math.Clamp(Round((deg % 360f + 360f) % 360f * (255f / 360f)), 0, 255);
        public static float DYaw(byte q)  => (q * (360f / 255f));

        public const float AVEL_UNIT = 3.0f;
        public static sbyte QAngVel(float degPerSec) => (sbyte)Math.Clamp(Round(degPerSec / AVEL_UNIT), sbyte.MinValue, sbyte.MaxValue);
        public static float DAngVel(sbyte q) => q * AVEL_UNIT;
    }
}

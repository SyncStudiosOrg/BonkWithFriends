using System;
using Megabonk.BonkWithFriends.Net;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Managers.Enemies
{
    // Decides when the host sends an enemy's state. The host predicts from the last state it sent,
    // the same way clients do, and only sends a new one when the real enemy is too far off or a
    // keep-alive is due. Farther from players, more error is allowed.
    //
    // Plain math without engine calls, so it can be tested outside the game.
    internal static class EnemySendPolicy
    {
        // The last state clients got, as they decoded it.
        internal struct SentState
        {
            internal Vector3 Pos;
            internal float YawDeg;
            internal Vector2 VelXZ;
            internal float AngVelDeg;
            internal float ServerTime;
        }

        // How far off a client's copy may be before we send again.
        internal readonly struct Tier
        {
            internal readonly float PositionToleranceSq;
            internal readonly float YawToleranceDeg;
            internal readonly float VelocityChangeSq;
            internal readonly float AngularVelocityChange;
            internal readonly float StationaryKeepAliveSec;

            internal Tier(float positionError, float yawToleranceDeg, float velocityChange,
                float angularVelocityChange, float stationaryKeepAliveSec)
            {
                // Rounding alone can be off by half a cell per axis. Allow for that, or a standing
                // enemy keeps resending.
                float tolerance = positionError + Quant.POS_UNIT * 0.8660254f;
                PositionToleranceSq = tolerance * tolerance;
                YawToleranceDeg = yawToleranceDeg;
                VelocityChangeSq = velocityChange * velocityChange;
                AngularVelocityChange = angularVelocityChange;
                StationaryKeepAliveSec = stationaryKeepAliveSec;
            }
        }

        // Position error (units), yaw error (degrees), velocity change (units/s), turn speed change
        // (degrees/s), keep-alive when standing still. The position errors come to about 0.75
        // degrees on screen at the start of each tier. Never go over MaxKeepAliveSec: packets can
        // get lost, and that's how long an enemy could stay in the wrong place.
        internal static readonly Tier Near = new(0.15f, 5f, 0.5f, 5f, 0.5f);
        internal static readonly Tier Mid = new(0.40f, 12f, 1.0f, 15f, MaxKeepAliveSec);
        internal static readonly Tier Far = new(1.00f, 25f, 2.0f, 45f, MaxKeepAliveSec);

        internal const float MaxKeepAliveSec = 1f;

        internal const float MidDistance = 30f;
        internal const float FarDistance = 75f;

        // Moving enemies are sent this often in every tier. Clients only extrapolate for
        // ClientExtrapolationSec, after that the enemy would stop and then jump.
        internal const float MovingKeepAliveSec = 0.5f;

        // Must match the limit in EnemyInterpolatedTransform, max(0.6, delay * mult), so the host
        // predicts what clients really show.
        internal const float ClientExtrapolationSec = 0.6f;

        internal static ref readonly Tier TierFor(float playerDistanceSq)
        {
            if (playerDistanceSq <= MidDistance * MidDistance) return ref Near;
            if (playerDistanceSq <= FarDistance * FarDistance) return ref Mid;
            return ref Far;
        }

        internal static bool ShouldSend(in SentState last, in Tier tier, Vector3 pos, float yawDeg,
            Vector2 velXZ, float angVelDeg, float serverTime)
        {
            float elapsed = MathF.Max(0f, serverTime - last.ServerTime);
            // Clients extrapolate from what we sent, so go by that, not by what the enemy does now.
            bool sentMoving = last.VelXZ.x != 0f || last.VelXZ.y != 0f || last.AngVelDeg != 0f;
            if (elapsed >= (sentMoving ? MovingKeepAliveSec : tier.StationaryKeepAliveSec)) return true;

            float predictedFor = MathF.Min(elapsed, ClientExtrapolationSec);
            Vector3 predicted = ManagedMath.Vec(last.Pos.x + last.VelXZ.x * predictedFor, last.Pos.y,
                last.Pos.z + last.VelXZ.y * predictedFor);
            if (ManagedMath.DistanceSq(pos, predicted) > tier.PositionToleranceSq) return true;
            float predictedYaw = last.YawDeg + last.AngVelDeg * predictedFor;
            if (MathF.Abs(ManagedMath.DeltaAngle(yawDeg, predictedYaw)) > tier.YawToleranceDeg) return true;
            float dvx = velXZ.x - last.VelXZ.x, dvz = velXZ.y - last.VelXZ.y;
            if (dvx * dvx + dvz * dvz > tier.VelocityChangeSq) return true;
            if (MathF.Abs(angVelDeg - last.AngVelDeg) > tier.AngularVelocityChange) return true;

            return false;
        }
    }
}

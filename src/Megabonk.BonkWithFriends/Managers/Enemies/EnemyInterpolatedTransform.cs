//#define ENEMY_INTERP_LOG

using UnityEngine;
using System;
using Megabonk.BonkWithFriends.Net;

namespace Megabonk.BonkWithFriends.Managers.Enemies
{
    public sealed class EnemyInterpolatedTransform
    {
#if ENEMY_INTERP_LOG
        private float _nextLogTime;
        private bool ShouldLog(float interval = 1.0f)
        {
            if (Time.unscaledTime < _nextLogTime) return false;
            _nextLogTime = Time.unscaledTime + interval;
            return true;
        }
        private void Log(string msg) => ModLogger.Msg($"[EnemyInterp] {msg}");
#endif

        public sealed class Config
        {
            public float InterpSpeedHorizontal = 40f;
            public float InterpSpeedVertical   = 40f;
            public float MinExtrap             = 0.05f;
            public float MaxExtrapMult         = 1.5f;

            // Run behind the server so there are always two snapshots to blend between.
            public float InterpolationDelay    = 0.20f;

            public float TeleportDistSq        = 70f;
            public float TeleportAngleDeg      = 45f;
            public bool  YawOnly               = false;

            public bool  EnableGrounding       = false;
            public float RaycastUp             = 1.0f;
            public float RaycastDown           = 2.5f;
            public float FootOffset            = 0.05f;
            public float VerticalSnapMax       = 0.5f;
            public int   GroundMask            = ~0;
            public float GroundCheckInterval   = 0.2f;

            public static readonly Config DefaultEnemy = new Config();
        }

        private readonly Config _cfg;

        public Vector3 CurrentPosition;
        public Quaternion CurrentRotation;
        public Vector3 TargetPosition;
        public Quaternion TargetRotation;
        public Vector3 Velocity;
        public float AngularVelDegPerSec;

        public float LastServerTime;
        public uint  LastSeq;
        public bool  HasBaseline;

        private struct Snapshot
        {
            public Vector3 Position;
            public Quaternion Rotation;
            public Vector3 Velocity;
            public float ServerTime;
        }

        private const int MAX_SNAPSHOTS = 32;
        private readonly Snapshot[] _snapshotBuffer = new Snapshot[MAX_SNAPSHOTS];
        private int _snapshotCount;
        private int _snapshotHead;

        // Snapshot we're blending from. renderTime only moves forward, so we move this along
        // instead of searching every frame. -1 means start over: after a Teleport, when it's no
        // longer in the ring, or when time jumps back.
        private int _interpFromIdx = -1;

        private float _nextGroundCheckTime;
        private float _lastGroundY;
        private bool _hasSequence;
        private float _targetYaw;
        private Quaternion _targetYawRotation;
        private float _cachedTeleportAngle;
        private float _snapRotationDot;
        private bool _hasWrittenPose;
        private Vector3 _writtenPosition;
        private Quaternion _writtenRotation;
        private float _nextPoseReassertTime;

        public EnemyInterpolatedTransform(Config cfg = null)
        {
            _cfg = cfg ?? Config.DefaultEnemy;
            CacheSnapRotationThreshold();
        }

        public void SetTarget(float serverTime, uint seq, in Vector3 pos, in Quaternion rotIn, in Vector3 velIn, float angVelDegPerSec = 0f, float? yawDegrees = null)
        {
            if (_hasSequence && seq <= LastSeq) return;

            _hasSequence = true;

            LastSeq        = seq;
            LastServerTime = serverTime;

            Quaternion rot = rotIn;
            if (_cfg.YawOnly)
            {
                rot = ManagedMath.YawRotation(yawDegrees ?? ManagedMath.Yaw(rot));
            }

            TargetPosition = pos;
            TargetRotation = rot;
            Velocity       = velIn;
            AngularVelDegPerSec = angVelDegPerSec;
            CacheTargetYaw(rot, yawDegrees);

            if (!HasBaseline)
            {
                CurrentPosition = pos;
                CurrentRotation = rot;
                HasBaseline = true;
                _lastGroundY = pos.y;
            }

            _snapshotHead = (_snapshotHead + 1) % MAX_SNAPSHOTS;
            _snapshotBuffer[_snapshotHead] = new Snapshot {
                Position = pos,
                Rotation = rot,
                Velocity = velIn,
                ServerTime = serverTime
            };

            if (_snapshotCount < MAX_SNAPSHOTS) _snapshotCount++;

        }

        public void Update(Transform t, float currentServerTime, bool serverTimeValid, float deltaTime, float localTime)
        {
            if (!t || !HasBaseline) return;

            if (_snapshotCount == 0)
            {
                WritePoseIfChanged(t, localTime);
                return;
            }

            // RemoteEnemyManager works out the server time once per frame. Until time sync is
            // ready, use this enemy's last packet time.
            if (!serverTimeValid)
                currentServerTime = LastServerTime;

            float renderTime = currentServerTime - _cfg.InterpolationDelay;


            int newestIdx = _snapshotHead;
            int oldestIdx = (_snapshotHead - _snapshotCount + 1 + MAX_SNAPSHOTS) % MAX_SNAPSHOTS;
            float newestTime = _snapshotBuffer[newestIdx].ServerTime;
            float oldestTime = _snapshotBuffer[oldestIdx].ServerTime;

#if ENEMY_INTERP_LOG
            if (ShouldLog(2.0f))
            {
                string mode = renderTime > newestTime ? "EXTRAP"
                            : renderTime < oldestTime ? "HOLD" : "INTERP";
                Log($"[{mode}] Rnd={renderTime:F2} | Window=[{oldestTime:F2}, {newestTime:F2}] | " +
                    $"Snaps={_snapshotCount} | Cursor={_interpFromIdx}");
            }
#endif

            Vector3 desiredPos;
            Quaternion desiredRot;

            bool foundWindow;
            int fromIdx;
            int toIdx;

            if (renderTime >= newestTime)
            {
                // Past the newest snapshot, extrapolate below.
                foundWindow = false;
                fromIdx = -1;
                toIdx = -1;
            }
            else if (renderTime <= oldestTime)
            {
                // Before the oldest snapshot, hold it. Never extrapolate backwards.
                _interpFromIdx = oldestIdx;
                fromIdx = oldestIdx;
                toIdx = oldestIdx; // zero-length window, holds oldest
                foundWindow = true;
            }
            else
            {
                // Between two snapshots. Move the index forward instead of searching from the
                // newest one.
                if (_interpFromIdx < 0
                    || !IsActiveIndex(_interpFromIdx)
                    || _snapshotBuffer[_interpFromIdx].ServerTime > renderTime)
                {
                    // Not set, no longer in the ring, or time jumped back. Start from the oldest.
                    _interpFromIdx = oldestIdx;
                }

                while (_interpFromIdx != newestIdx)
                {
                    int nextIdx = (_interpFromIdx + 1) % MAX_SNAPSHOTS;
                    if (_snapshotBuffer[nextIdx].ServerTime <= renderTime)
                        _interpFromIdx = nextIdx;
                    else
                        break;
                }

                fromIdx = _interpFromIdx;
                toIdx = (_interpFromIdx + 1) % MAX_SNAPSHOTS;
                foundWindow = true;
            }

            if (foundWindow)
            {
                var from = _snapshotBuffer[fromIdx];
                var to   = _snapshotBuffer[toIdx];

                float totalDuration = to.ServerTime - from.ServerTime;

                if (totalDuration < 0.0001f)
                {
                    desiredPos = from.Position;
                    desiredRot = from.Rotation;
                }
                else
                {
                    float tLerp = (renderTime - from.ServerTime) / totalDuration;

                    // Hermite spline
                    float t2 = tLerp * tLerp;
                    float t3 = t2 * tLerp;

                    Vector3 m0 = ManagedMath.Scale(from.Velocity, totalDuration);
                    Vector3 m1 = ManagedMath.Scale(to.Velocity, totalDuration);

                    float h0 = 2*t3 - 3*t2 + 1;
                    float h1 = t3 - 2*t2 + tLerp;
                    float h2 = -2*t3 + 3*t2;
                    float h3 = t3 - t2;
                    desiredPos = ManagedMath.Vec(
                        h0 * from.Position.x + h1 * m0.x + h2 * to.Position.x + h3 * m1.x,
                        h0 * from.Position.y + h1 * m0.y + h2 * to.Position.y + h3 * m1.y,
                        h0 * from.Position.z + h1 * m0.z + h2 * to.Position.z + h3 * m1.z);

                    desiredRot = ManagedMath.Slerp(from.Rotation, to.Rotation, tLerp);
                }
            }
            else
            {
                // No new packets, so extrapolate, but not for too long.
                float timeSinceLastPacket = MathF.Max(0f, renderTime - LastServerTime);
                float maxExtrap = MathF.Max(0.6f, _cfg.InterpolationDelay * _cfg.MaxExtrapMult);
                float dt = Math.Clamp(timeSinceLastPacket, 0f, maxExtrap);

                desiredPos = ManagedMath.Add(TargetPosition, ManagedMath.Scale(Velocity, dt));
                desiredRot = AngularVelDegPerSec == 0f
                    ? _targetYawRotation
                    : ManagedMath.YawRotation(_targetYaw + AngularVelDegPerSec * dt);
            }

            bool snapPos = ManagedMath.DistanceSq(CurrentPosition, desiredPos) >= _cfg.TeleportDistSq;
            if (_cachedTeleportAngle != _cfg.TeleportAngleDeg)
                CacheSnapRotationThreshold();
            // Same cutoff as Quaternion.Angle but without the acos: angle >= threshold when
            // abs(dot) <= cos(threshold / 2).
            float rotationDot = MathF.Abs(CurrentRotation.x * desiredRot.x +
                CurrentRotation.y * desiredRot.y + CurrentRotation.z * desiredRot.z +
                CurrentRotation.w * desiredRot.w);
            bool snapRot = _cfg.TeleportAngleDeg <= 0f ||
                (_cfg.TeleportAngleDeg <= 180f && rotationDot < 0.999999f &&
                 rotationDot <= _snapRotationDot);

            if (snapPos || snapRot)
            {
                if (_cfg.EnableGrounding)
                    ApplyGrounding(ref desiredPos, true, localTime);
                CurrentPosition = desiredPos;
                CurrentRotation = desiredRot;
                WritePoseIfChanged(t, localTime);
                return;
            }

            if (_cfg.EnableGrounding)
                ApplyGrounding(ref desiredPos, false, localTime);

            float dtFrame = MathF.Max(0f, deltaTime);
            float aXZ = 1f - MathF.Exp(-_cfg.InterpSpeedHorizontal * dtFrame);
            float aY = _cfg.InterpSpeedVertical == _cfg.InterpSpeedHorizontal
                ? aXZ
                : 1f - MathF.Exp(-_cfg.InterpSpeedVertical * dtFrame);
            CurrentPosition = ManagedMath.Lerp(CurrentPosition, desiredPos, aXZ, aY);
            CurrentRotation = ManagedMath.Slerp(CurrentRotation, desiredRot, aXZ);

            WritePoseIfChanged(t, localTime);
        }

        private void WritePoseIfChanged(Transform transform, float localTime)
        {
            // Compare our own values, native getters are slow. Compare exactly, or small movements
            // get lost. Write again now and then, since vanilla effects and physics can move the
            // transform too.
            bool samePosition = CurrentPosition.x == _writtenPosition.x &&
                CurrentPosition.y == _writtenPosition.y && CurrentPosition.z == _writtenPosition.z;
            bool sameRotation = CurrentRotation.x == _writtenRotation.x &&
                CurrentRotation.y == _writtenRotation.y && CurrentRotation.z == _writtenRotation.z &&
                CurrentRotation.w == _writtenRotation.w;
            if (_hasWrittenPose && samePosition && sameRotation && localTime < _nextPoseReassertTime)
                return;

            transform.SetPositionAndRotation(CurrentPosition, CurrentRotation);
            _writtenPosition = CurrentPosition;
            _writtenRotation = CurrentRotation;
            _hasWrittenPose = true;
            _nextPoseReassertTime = localTime + 0.25f;
        }

        private bool IsActiveIndex(int idx)
        {
            int dist = (_snapshotHead - idx + MAX_SNAPSHOTS) % MAX_SNAPSHOTS;
            return dist < _snapshotCount;
        }

        private void CacheTargetYaw(in Quaternion rotation, float? yawDegrees = null)
        {
            _targetYaw = yawDegrees ?? ManagedMath.Yaw(rotation);
            _targetYawRotation = ManagedMath.YawRotation(_targetYaw);
        }

        private void CacheSnapRotationThreshold()
        {
            _cachedTeleportAngle = _cfg.TeleportAngleDeg;
            _snapRotationDot = (float)System.Math.Cos(_cachedTeleportAngle * System.Math.PI / 360.0);
        }

        private void ApplyGrounding(ref Vector3 desiredPos, bool force, float localTime)
        {
            if (_cfg.GroundMask == 0) return;

            if (!force && localTime < _nextGroundCheckTime)
            {
                desiredPos.y = ManagedMath.Lerp(desiredPos.y, _lastGroundY, 0.5f);
                return;
            }

            Vector3 rayStart = ManagedMath.Vec(desiredPos.x, desiredPos.y + _cfg.RaycastUp, desiredPos.z);
            float rayLen = _cfg.RaycastUp + _cfg.RaycastDown;

            if (Physics.Raycast(rayStart, ManagedMath.Vec(0f, -1f, 0f), out RaycastHit hit, rayLen, _cfg.GroundMask, QueryTriggerInteraction.Ignore))
            {
                float targetY = hit.point.y + _cfg.FootOffset;
                float dy = Math.Clamp(targetY - desiredPos.y, -_cfg.VerticalSnapMax, _cfg.VerticalSnapMax);
                desiredPos.y += dy;
                _lastGroundY = desiredPos.y;
            }

            _nextGroundCheckTime = localTime + _cfg.GroundCheckInterval;
        }

        public void Teleport(in Vector3 pos, in Quaternion rotIn)
        {
            Quaternion rot = rotIn;
            if (_cfg.YawOnly)
            {
                rot = ManagedMath.YawRotation(ManagedMath.Yaw(rot));
            }

            CurrentPosition = TargetPosition = pos;
            CurrentRotation = TargetRotation = rot;
            CacheTargetYaw(rot);
            Velocity = default;
            AngularVelDegPerSec = 0f;

            _hasWrittenPose = false;
            _snapshotCount = 0;
            _snapshotHead = 0;
            _interpFromIdx = -1;
            _hasSequence = false;

            HasBaseline = true;
            _lastGroundY = pos.y;
        }
    }
}

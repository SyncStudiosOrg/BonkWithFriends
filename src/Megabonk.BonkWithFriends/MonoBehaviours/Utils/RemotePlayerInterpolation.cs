using Megabonk.BonkWithFriends;
using UnityEngine;
using System.Collections.Generic;
using Megabonk.BonkWithFriends.Managers;
using Megabonk.BonkWithFriends.Managers.Server;

namespace Megabonk.BonkWithFriends.Player
{
    [RegisterTypeInIl2Cpp]
    public class RemotePlayerInterpolation : MonoBehaviour
    {
        private struct Snapshot
        {
            public Vector3 Position;
            public Quaternion Rotation;
            public Vector3 Velocity;
            public float ServerTime;
        }

        private readonly List<Snapshot> _snapshots = new List<Snapshot>(16);
        private const int MAX_SNAPSHOTS = 16;

        private const float INTERPOLATION_DELAY = 0.15f;
        private const float MAX_EXTRAPOLATION_TIME = 0.5f;

        private static readonly Vector3 VISUAL_OFFSET = new Vector3(0f, -1.92f, 0f);

        // If a packet is this much older than the last one, the sender's clock changed (time sync
        // finished, they rejoined). Start over instead of dropping it, or the player freezes
        // forever. Much larger than normal jitter, so packets that are just late are still dropped.
        private const float CLOCK_REBASE_THRESHOLD = 1.0f;

        public Vector3 Velocity { get; private set; }
        private float _lastPacketTime;
        private bool _hasBaseline;

        // Debug: used to check that the model follows the root. Set by NetworkedPlayer.
        private Transform _visual;
        public void SetVisual(Transform visual) => _visual = visual;

        private void Awake()
        {
            _hasBaseline = false;
        }

        public void OnRemoteMovementUpdate(Vector3 pos, Quaternion rot, Vector3 vel, float serverTime)
        {
            if (_hasBaseline && serverTime <= _lastPacketTime)
            {
                // A bit older means it's just late, drop it. Much older means the sender's clock
                // changed, so start over.
                if (serverTime > _lastPacketTime - CLOCK_REBASE_THRESHOLD) return;

                ModLogger.Warning(
                    $"[RemotePlayerInterpolation] Clock rebase detected ({serverTime - _lastPacketTime:F2}s backward); re-baselining.");
                _snapshots.Clear();
                _hasBaseline = false;
            }

            _lastPacketTime = serverTime;
            Velocity = vel;

            if (!_hasBaseline)
            {
                Teleport(pos, rot);
                _hasBaseline = true;
            }

            _snapshots.Add(new Snapshot
            {
                Position = pos,
                Rotation = rot,
                Velocity = vel,
                ServerTime = serverTime
            });

            if (_snapshots.Count > MAX_SNAPSHOTS)
            {
                _snapshots.RemoveAt(0);
            }
        }

        public void Teleport(Vector3 pos, Quaternion rot)
        {
            transform.parent.position = pos;
            transform.parent.rotation = rot;
            Velocity = Vector3.zero;
            _snapshots.Clear();
            _hasBaseline = false;
        }

        // LateUpdate, so we run after the Animator and our position wins.
        public void LateUpdate()
        {
            if (!_hasBaseline || _snapshots.Count == 0) return;

            var current = Managers.MatchContext.Current;
            var timeSync = current?.TimeSync;

            float currentServerTime = timeSync != null && timeSync.IsInitialized
                ? timeSync.CurrentServerTime
                : _lastPacketTime;

            float renderTime = currentServerTime - INTERPOLATION_DELAY;

            Snapshot from = _snapshots[0];
            Snapshot to = _snapshots[0];
            bool foundWindow = false;

            for (int i = _snapshots.Count - 1; i >= 0; i--)
            {
                if (_snapshots[i].ServerTime <= renderTime)
                {
                    from = _snapshots[i];
                    if (i + 1 < _snapshots.Count)
                    {
                        to = _snapshots[i + 1];
                        foundWindow = true;
                    }
                    break;
                }
            }

            Vector3 finalPos;
            Quaternion finalRot;

            if (foundWindow)
            {
                float totalDuration = to.ServerTime - from.ServerTime;
                float t = 0f;

                if (totalDuration > 0.0001f)
                    t = (renderTime - from.ServerTime) / totalDuration;

                finalPos = Vector3.Lerp(from.Position, to.Position, t);
                finalRot = Quaternion.Slerp(from.Rotation, to.Rotation, t);
            }
            else
            {
                Snapshot latest = _snapshots[_snapshots.Count - 1];

                float timeSinceLatest = renderTime - latest.ServerTime;

                float dt = Mathf.Clamp(timeSinceLatest, 0f, MAX_EXTRAPOLATION_TIME);

                finalPos = latest.Position + (latest.Velocity * dt);
                finalRot = latest.Rotation;
            }

            transform.parent.position = finalPos;
            transform.parent.rotation = finalRot;

            if (_visual != null)
            {
                _visual.position = finalPos + finalRot * VISUAL_OFFSET;
                _visual.rotation = finalRot;
            }
        }
    }
}

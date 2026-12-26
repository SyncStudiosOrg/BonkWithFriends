using Megabonk.BonkWithFriends;
using System;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Networking.Steam;
using Megabonk.BonkWithFriends.Managers.Server;
using Megabonk.BonkWithFriends.Managers.Player;

using Assets.Scripts.Actors.Player;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Steamworks;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Player
{
    [RegisterTypeInIl2Cpp]
    public class PlayerMovementBroadcaster : MonoBehaviour
    {
        public ulong SteamUserId { get; private set; }

        private const float MinPositionDeltaSqr = 0.0001f;
        private const float MinRotationDelta = 1.0f;
        private const float MovementSendInterval = 1f / 30f;

        private Vector3 _lastSentPosition;
        private Quaternion _lastSentRotation;
        private float _nextMovementSendTime;

        private PlayerMovement _playerMovement;
        private Transform _playerRendererTransform;
        private MyPlayer _myPlayer;

        private bool _isInitialized;
        private bool _componentsValid;

        // Debug: log once what the sent position really is (feet, pivot or renderer).
        private bool _loggedRefPoints;

        public void Initialize(ulong steamId)
        {
            SteamUserId = steamId;

            CacheComponents();

            // Start from the current position so the first update isn't a jump.
            if (_componentsValid)
            {
                _lastSentPosition = _playerMovement.transform.position;
                _lastSentRotation = _playerRendererTransform.rotation;
            }

            _isInitialized = true;
        }

        private void CacheComponents()
        {
            if (_componentsValid) return;

            _playerMovement = GetComponentInParent<PlayerMovement>();

            var myPlayer = GetComponentInParent<MyPlayer>();
            if (myPlayer != null)
            {
                _myPlayer = myPlayer;
                var renderer = myPlayer.GetComponentInChildren<PlayerRenderer>();
                if (renderer != null)
                {
                    _playerRendererTransform = renderer.transform;
                }
            }

            _componentsValid = _playerMovement != null && _playerRendererTransform != null;

            if (!_componentsValid && _isInitialized)
            {
                // Not during setup, that would spam.
                ModLogger.Warning("[PlayerMovementBroadcaster] Failed to cache components - will retry");
            }
        }

        private void Update()
        {
            if (!_isInitialized) return;

            float now = Time.unscaledTime;
            if (now < _nextMovementSendTime) return;
            _nextMovementSendTime = now + MovementSendInterval;

            if (!_componentsValid)
            {
                CacheComponents();
                if (!_componentsValid) return;
            }

            BroadcastMovementIfChanged();
        }

        private void BroadcastMovementIfChanged()
        {
            if (_playerMovement.WasCollected || _playerRendererTransform.WasCollected)
            {
                _componentsValid = false;
                return;
            }

            // GetVelocity() uses PlayerMovement.rb without checking it. It's null while spawning or
            // being destroyed, so wait.
            if (_playerMovement.rb == null)
                return;

            Transform movementTransform = _playerMovement.transform;
            Vector3 currentPosition = movementTransform.position;
            Quaternion currentRotation = _playerRendererTransform.rotation;

            // Debug: logs how far the sent position is from the feet and the visible model, which
            // is the offset the other side has to apply.
            if (!_loggedRefPoints)
            {
                _loggedRefPoints = true;
                Vector3 feet = _myPlayer != null ? _myPlayer.GetFeetPosition() : Vector3.zero;
                ModLogger.Msg(
                    $"[Broadcaster] RefPoints (sent=movementPos): movementPos={currentPosition}, feet={feet} (movementPos-feet={currentPosition - feet}), rendererPos={_playerRendererTransform.position} (movementPos-renderer={currentPosition - _playerRendererTransform.position})");
            }

            float positionDeltaSqr = (currentPosition - _lastSentPosition).sqrMagnitude;
            float rotationDelta = Quaternion.Angle(currentRotation, _lastSentRotation);

            bool positionChanged = positionDeltaSqr > MinPositionDeltaSqr;
            bool rotationChanged = rotationDelta > MinRotationDelta;

            if (!positionChanged && !rotationChanged) return;

            // Use the host's clock, since receivers play this back on theirs. The host always has
            // it, a client only once TimeSync is ready. Sending local time before that freezes our
            // avatar for everyone when the clock jumps, so wait.
            var timeSync = Managers.MatchContext.Current?.TimeSync;
            if (timeSync == null)
                return;

            if (SteamNetworkManager.Mode == SteamNetworkMode.Client && !timeSync.IsInitialized)
                return;

            // Only read the velocity when we're really sending.
            Vector3 currentVelocity = _playerMovement.GetVelocity();

            float serverTime = timeSync.CurrentServerTime;

            var movementMsg = new PlayerMovementMessage
            {
                SteamUserId = SteamNetworkManager.Mode == SteamNetworkMode.Client ? SteamUserId : 0,
                Position = currentPosition,
                Rotation = currentRotation,
                Velocity = currentVelocity,
                ServerTime = serverTime
            };

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                SteamNetworkServer.Instance.BroadcastMessage(movementMsg);
            }
            else if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
            {
                SteamNetworkClient.Instance.SendMessage(movementMsg);
            }

            _lastSentPosition = currentPosition;
            _lastSentRotation = currentRotation;
        }

        private void OnDestroy()
        {
            _playerMovement = null;
            _playerRendererTransform = null;
            _componentsValid = false;
        }
    }
}

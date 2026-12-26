using Megabonk.BonkWithFriends;

using Assets.Scripts.Actors.Player;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Networking.Steam;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Player
{
    [RegisterTypeInIl2Cpp]
    public class PlayerAnimationBroadcaster : MonoBehaviour
    {
        public ulong SteamUserId { get; private set; }

        private const float SampleInterval = 0.05f;
        private const float RefreshInterval = 1f;

        private MyPlayer _myPlayer;
        private Animator _animator;

        private byte _lastSentState;
        private float _nextSampleTime;
        private float _lastSendTime;
        private bool _hasSentState;
        private bool _isInitialized;

        public void Initialize(ulong steamId)
        {
            SteamUserId = steamId;

            _hasSentState = false;
            _nextSampleTime = 0f;
            _isInitialized = true;
        }

        private void OnEnable()
        {
            // Always send after a respawn or portal, even if the pose is the same.
            _hasSentState = false;
            _nextSampleTime = 0f;
        }

        private void LateUpdate()
        {
            if (!_isInitialized || SteamNetworkManager.Mode == SteamNetworkMode.None) return;
            float now = Time.unscaledTime;
            if (now < _nextSampleTime) return;
            _nextSampleTime = now + SampleInterval;

            if (!_myPlayer) _myPlayer = GetComponentInParent<MyPlayer>();
            if (!_myPlayer || !_myPlayer.playerRenderer) return;

            var animator = _myPlayer.playerRenderer.animator;
            if (!animator) return;
            if (_animator != animator)
            {
                _animator = animator;
                _hasSentState = false;
            }

            // Read after PlayerRenderer.Update. It adds idle delay, jump/grind rules and
            // ForceMoving, which we can't work out from the movement state.
            byte currentState = AnimatorParameterState.Capture(_animator);
            if (_hasSentState && currentState == _lastSentState && now - _lastSendTime < RefreshInterval)
                return;

            var animationMsg = new AnimationStateMessage
            {
                SteamUserId = SteamNetworkManager.Mode == SteamNetworkMode.Client ? SteamUserId : 0,
                StateFlags = (byte)currentState
            };

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                if (SteamNetworkServer.Instance == null) return;
                SteamNetworkServer.Instance.BroadcastMessage(animationMsg);
            }
            else if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
            {
                if (SteamNetworkClient.Instance == null) return;
                SteamNetworkClient.Instance.SendMessage(animationMsg);
            }

            // Resend now and then, for lost packets and avatars created later.
            _lastSentState = currentState;
            _lastSendTime = now;
            _hasSentState = true;
        }

        private void OnDestroy()
        {
            _myPlayer = null;
            _animator = null;
        }
    }
}

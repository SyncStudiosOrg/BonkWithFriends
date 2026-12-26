using System;
using Megabonk.BonkWithFriends.Managers.Player;
using UnityEngine;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Networking.Steam;

namespace Megabonk.BonkWithFriends.Managers.Server
{
    public class NetworkTimeSync : IDisposable
    {
        private const int SYNC_SAMPLE_COUNT = 8;
        private const float STEADY_INTERVAL = 2.0f;
        private const float BURST_INTERVAL = 0.1f;
        private const float MAX_ACCEPTABLE_RTT = 1.0f;

        private readonly float[] _offsetSamples = new float[SYNC_SAMPLE_COUNT];
        private readonly float[] _sortBuffer = new float[SYNC_SAMPLE_COUNT];

        private int _sampleIndex = 0;
        private int _sampleCount = 0;
        private float _smoothedOffset = 0f;
        private bool _isInitialized = false;
        private float _nextSyncRequestTime = 0f;

        public float CurrentServerTime => Time.unscaledTime - _smoothedOffset;
        public bool IsInitialized => _sampleCount >= SYNC_SAMPLE_COUNT / 2;

        public void Initialize()
        {
            Dispose();
            _nextSyncRequestTime = Time.unscaledTime;
            ModLogger.Msg("[TimeSync] Initialized, requesting initial sync...");
        }

        public void Update()
        {
            if (Managers.MatchContext.Current?.LocalPlayer.IsInitialized != true) return;

            float now = Time.unscaledTime;
            if (now >= _nextSyncRequestTime)
            {
                RequestTimeSync(now);

                float nextDelay = (_sampleCount < SYNC_SAMPLE_COUNT) ? BURST_INTERVAL : STEADY_INTERVAL;
                _nextSyncRequestTime = now + nextDelay;
            }
        }

        private void RequestTimeSync(float now)
        {
            if (SteamNetworkClient.Instance == null) return;

            var request = new TimeSyncRequestMessage
            {
                ClientSendTime = now
            };

            SteamNetworkClient.Instance.SendMessage(request);
        }

        public void ProcessTimeSyncResponse(float serverTime, float clientSendTime)
        {
            float now = Time.unscaledTime;
            float rtt = now - clientSendTime;

            if (float.IsNaN(rtt) || float.IsInfinity(rtt) || rtt < 0f ||
                rtt > MAX_ACCEPTABLE_RTT || float.IsNaN(serverTime) || float.IsInfinity(serverTime))
                return;

            float instantOffset = now - (serverTime + (rtt * 0.5f));

            _offsetSamples[_sampleIndex] = instantOffset;
            _sampleIndex = (_sampleIndex + 1) % SYNC_SAMPLE_COUNT;

            bool wasUninitialized = !_isInitialized;
            if (_sampleCount < SYNC_SAMPLE_COUNT) _sampleCount++;

            float oldOffset = _smoothedOffset;
            _smoothedOffset = CalculateMedianOffset();
            _isInitialized = true;

            if (wasUninitialized || Mathf.Abs(_smoothedOffset - oldOffset) > 0.1f)
            {
                ModLogger.Msg($"[TimeSync] RTT: {rtt*1000f:F1}ms | Offset: {_smoothedOffset:F3}s");
            }
        }

        private float CalculateMedianOffset()
        {
            if (_sampleCount == 0) return 0f;
            if (_sampleCount == 1) return _offsetSamples[0];

            System.Array.Copy(_offsetSamples, 0, _sortBuffer, 0, _sampleCount);
            System.Array.Sort(_sortBuffer, 0, _sampleCount);

            int mid = _sampleCount / 2;
            if ((_sampleCount & 1) == 0)
                return (_sortBuffer[mid - 1] + _sortBuffer[mid]) * 0.5f;

            return _sortBuffer[mid];
        }

        public void Dispose()
        {
            _sampleIndex = 0;
            _sampleCount = 0;
            _smoothedOffset = 0f;
            _isInitialized = false;
            _nextSyncRequestTime = 0f;

            System.Array.Clear(_offsetSamples, 0, _offsetSamples.Length);
            System.Array.Clear(_sortBuffer, 0, _sortBuffer.Length);
            ModLogger.Msg("[TimeSync] Disposed.");
        }
    }
}

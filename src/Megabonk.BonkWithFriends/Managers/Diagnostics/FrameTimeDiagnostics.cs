using System;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Managers.Diagnostics
{
    // Reports the 1% and 0.1% lows, the worst frame and how many frames went over budget. The mod's
    // own time is separate, so we can tell if a slow frame was our fault.
    internal static class FrameTimeDiagnostics
    {
        // Enough for 10 s at 400 FPS. Faster than that overwrites the oldest.
        private const int MaxSamples = 4096;

        private const float SlowFrameSeconds = 1f / 30f;
        private const float HitchFrameSeconds = 0.1f;
        private const float SevereHitchSeconds = 0.25f;

        private static readonly float[] FrameSamples = new float[MaxSamples];
        private static readonly float[] FrameSorted = new float[MaxSamples];
        private static readonly float[] ModSamples = new float[MaxSamples];
        private static readonly float[] ModSorted = new float[MaxSamples];

        private static int _count;
        private static int _next;
        private static int _pausedFrames;
        private static int _lastGen2;
        private static float _lastReportTime = -999f;
        private static bool _primed;

        private static float _pendingModMs;

        internal static void Sample(float intervalSeconds)
        {
            var now = Time.unscaledTime;

            if (!_primed)
            {
                Prime(now);
                return;
            }

            FrameSamples[_next] = Time.unscaledDeltaTime;
            ModSamples[_next] = _pendingModMs;
            _pendingModMs = 0f;
            _next = (_next + 1) % MaxSamples;
            if (_count < MaxSamples)
                _count++;

            if (Assets.Scripts.Utility.MyTime.paused)
                _pausedFrames++;

            if (now - _lastReportTime < intervalSeconds)
                return;

            Report(now);
        }

        internal static void RecordModWork(double milliseconds)
        {
            _pendingModMs = (float)milliseconds;
        }

        private static void Report(float now)
        {
            if (_count == 0)
            {
                Prime(now);
                return;
            }

            float elapsed = now - _lastReportTime;

            double total = 0d;
            double modTotal = 0d;
            int slow = 0;
            int hitches = 0;
            int severe = 0;
            for (int i = 0; i < _count; i++)
            {
                float dt = FrameSamples[i];
                total += dt;
                modTotal += ModSamples[i];
                if (dt > SlowFrameSeconds) slow++;
                if (dt > HitchFrameSeconds) hitches++;
                if (dt > SevereHitchSeconds) severe++;
            }

            Array.Copy(FrameSamples, FrameSorted, _count);
            Array.Sort(FrameSorted, 0, _count);
            Array.Copy(ModSamples, ModSorted, _count);
            Array.Sort(ModSorted, 0, _count);

            float averageFps = (float)(_count / Math.Max(total, 1e-6d));
            float low1 = 1f / Math.Max(Percentile(FrameSorted, 0.99f, _count), 1e-6f);
            float low001 = 1f / Math.Max(Percentile(FrameSorted, 0.999f, _count), 1e-6f);
            float worstMs = FrameSorted[_count - 1] * 1000f;

            float modAvgMs = (float)(modTotal / _count);
            float modP99Ms = ModSorted[PercentileIndex(0.99f, _count)] * 1000f;
            float modMaxMs = ModSorted[_count - 1] * 1000f;

            int gen2 = GC.CollectionCount(2);

            ModLogger.Diag(
                $"[perf] {averageFps:F0} FPS avg, 1% low {low1:F0}, 0.1% low {low001:F0}, worst {worstMs:F0} ms " +
                $"over {_count} frame(s) / {elapsed:F1}s; {slow} frame(s) >33 ms, {hitches} >100 ms, {severe} >250 ms; " +
                $"mod {modAvgMs:F2} ms/frame avg, {modP99Ms:F1} ms p99, {modMaxMs:F1} ms max; " +
                $"gen2 GC +{gen2 - _lastGen2}; " +
                $"{PerformanceDiagnostics.DescribeContext()}, paused {100f * _pausedFrames / _count:F0}%.");

            Prime(now);
        }

        // 0.99 gives the slowest 1%.
        private static float Percentile(float[] sorted, float fraction, int count)
        {
            return sorted[PercentileIndex(fraction, count)];
        }

        private static int PercentileIndex(float fraction, int count)
        {
            int index = (int)Math.Ceiling(fraction * count) - 1;
            return Math.Clamp(index, 0, count - 1);
        }

        private static void Prime(float now)
        {
            _primed = true;
            _lastReportTime = now;
            _count = 0;
            _next = 0;
            _pausedFrames = 0;
            _lastGen2 = GC.CollectionCount(2);
            _pendingModMs = 0f;
        }

        internal static void Reset()
        {
            _primed = false;
            _lastReportTime = -999f;
            _count = 0;
            _next = 0;
            _pausedFrames = 0;
            _pendingModMs = 0f;
        }
    }
}

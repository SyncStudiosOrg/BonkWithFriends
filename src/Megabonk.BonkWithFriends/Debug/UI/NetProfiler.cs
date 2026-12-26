
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Debug.UI
{
    public static class NetProfiler
    {
        // MessageType is a ushort. A byte key would mix up client/shared opcodes with server ones.
        private static readonly Dictionary<ushort, ProfilerData> _sent     = new();
        private static readonly Dictionary<ushort, ProfilerData> _received = new();
        private static readonly List<ProfilerData>             _sortBuf  = new();
        private static readonly StringBuilder                  _sb       = new();
        private static float _lastTickTime = Time.unscaledTime;
        private static long _lastMessageTick;
        private static bool _hasMessages;
        private static float _sampleDuration;
        private static SectionStats _sentSample;
        private static SectionStats _receivedSample;
        private static readonly Comparison<ProfilerData> BandwidthOrder =
            (a, b) => b.BytesPerSec.CompareTo(a.BytesPerSec);

        private struct SectionStats
        {
            internal float BytesPerSec;
            internal float MessagesPerSec;
            internal long TotalBytes;
        }

        public static float MinRateThreshold = 0.1f;

        public static string DisplayString   { get; private set; } = "NetProfiler Initializing...";
        public static int    DisplayLineCount { get; private set; } = 1;

        public static void ResetStats()
        {
            _sent.Clear();
            _received.Clear();
            _sortBuf.Clear();
            _sb.Clear();
            _lastTickTime = Time.unscaledTime;
            _lastMessageTick = 0;
            _hasMessages = false;
            _sampleDuration = 0f;
            _sentSample = default;
            _receivedSample = default;
            DisplayString = "NetProfiler Initializing...";
            DisplayLineCount = 1;
        }

        public static void TrackMessageSent(ushort opCode, int byteSize)
        {
            if (!_sent.TryGetValue(opCode, out var data))
                _sent[opCode] = data = new ProfilerData(opCode);
            data.Update(byteSize);
            _lastMessageTick = Environment.TickCount64;
            _hasMessages = true;
        }

        public static void TrackMessageReceived(ushort opCode, int byteSize)
        {
            if (!_received.TryGetValue(opCode, out var data))
                _received[opCode] = data = new ProfilerData(opCode);
            data.Update(byteSize);
            _lastMessageTick = Environment.TickCount64;
            _hasMessages = true;
        }

        // While hidden we only advance the counters. No sorting or string building.
        public static void UpdateDisplay(bool buildDisplay = true)
        {
            float now = Time.unscaledTime;
            float dt = now - _lastTickTime;
            if (dt <= 0f) return;
            _lastTickTime = now;
            _sampleDuration = dt;
            _sentSample = SampleSection(_sent, dt);
            _receivedSample = SampleSection(_received, dt);
            if (buildDisplay) RefreshDisplay();
        }

        // Shows the last finished sample when F3 opens. Ending the current window early would show
        // a fake peak.
        public static void RefreshDisplay()
        {
            if (_sampleDuration <= 0f) return;
            double idleSeconds = _hasMessages
                ? (Environment.TickCount64 - _lastMessageTick) / 1000.0 : 0.0;

            _sb.Clear();
            _sb.AppendLine("=== Network Profiler ===");
            _sb.Append($"Sample: {_sampleDuration:F2}s | F3: Toggle");
            if (idleSeconds > 2.0) _sb.Append($" | Idle: {idleSeconds:F1}s");
            _sb.AppendLine();
            _sb.AppendLine();
            _sb.AppendLine("Steam message bytes (transport overhead excluded; host totals all clients)");
            _sb.AppendLine($"Sent: {FormatBytes(_sentSample.BytesPerSec)}/s ({_sentSample.MessagesPerSec:F1} msg/s) | Received: {FormatBytes(_receivedSample.BytesPerSec)}/s ({_receivedSample.MessagesPerSec:F1} msg/s)");
            _sb.AppendLine($"Session totals: sent {FormatBytes(_sentSample.TotalBytes)}, received {FormatBytes(_receivedSample.TotalBytes)}");
            _sb.AppendLine($"Showing messages above {MinRateThreshold:F1} msg/s");
            _sb.AppendLine();
            _sb.AppendLine("--- SENT ---");
            AppendSection(_sb, _sent, _sentSample.BytesPerSec);
            _sb.AppendLine();
            _sb.AppendLine("--- RECEIVED ---");
            AppendSection(_sb, _received, _receivedSample.BytesPerSec);

            DisplayString = _sb.ToString();
            int lines = 0;
            foreach (char c in DisplayString) if (c == '\n') lines++;
            DisplayLineCount = lines + 1;
        }

        private static SectionStats SampleSection(Dictionary<ushort, ProfilerData> data, float dt)
        {
            var stats = new SectionStats();
            foreach (var d in data.Values)
            {
                d.EndFrame(dt);
                stats.BytesPerSec += d.BytesPerSec;
                stats.MessagesPerSec += d.Rate;
                stats.TotalBytes += d.TotalBytes;
            }
            return stats;
        }

        private static void AppendSection(StringBuilder sb, Dictionary<ushort, ProfilerData> data, float sectionTotal)
        {
            _sortBuf.Clear();
            foreach (var d in data.Values)
            {
                if (d.Rate < MinRateThreshold) continue;
                _sortBuf.Add(d);
            }

            if (_sortBuf.Count == 0)
            {
                sb.AppendLine("  (No activity above threshold)");
                return;
            }

            _sortBuf.Sort(BandwidthOrder);

            foreach (var d in _sortBuf)
            {
                float pct = sectionTotal > 0f ? d.BytesPerSec / sectionTotal * 100f : 0f;
                sb.AppendLine($"{d.Name}: {d.Rate:F1} msg/s | {FormatBytes(d.BytesPerSec)}/s | avg {FormatBytes(d.AvgSize)} | peak {FormatBytes(d.PeakBytesPerSec)}/s | {pct:F1}% {d.Trend}");
            }

            sb.AppendLine($"Section total: {FormatBytes(sectionTotal)}/s");
        }

        private static string FormatBytes(float bytes)
        {
            if (bytes >= 1024 * 1024) return $"{bytes / (1024 * 1024):F2} MiB";
            if (bytes >= 1024)        return $"{bytes / 1024:F2} KiB";
            return $"{bytes:F0} B";
        }

        private sealed class ProfilerData
        {
            public readonly string Name;

            private long  _count;
            private long  _bytes;
            private float _prevBytesPerSec;

            public long  TotalCount      { get; private set; }
            public long  TotalBytes      { get; private set; }

            public float Rate            { get; private set; }
            public float BytesPerSec     { get; private set; }
            public float AvgSize         { get; private set; }
            public float PeakBytesPerSec { get; private set; }
            public string Trend          { get; private set; } = "--";

            public ProfilerData(ushort opCode)
                => Name = ((Networking.Messages.MessageType)opCode).ToString();

            public void Update(int byteSize)
            {
                _count++;
                _bytes += byteSize;
                TotalCount++;
                TotalBytes += byteSize;
            }

            public void EndFrame(float dt)
            {
                BytesPerSec = _bytes / dt;
                Rate        = _count / dt;
                AvgSize     = _count > 0 ? _bytes / (float)_count : 0f;

                if (BytesPerSec > PeakBytesPerSec)
                    PeakBytesPerSec = BytesPerSec;

                float change = _prevBytesPerSec > 0f
                    ? (BytesPerSec - _prevBytesPerSec) / _prevBytesPerSec
                    : 0f;
                Trend = change > 0.1f ? "▲" : change < -0.1f ? "▼" : "─";

                _prevBytesPerSec = BytesPerSec;
                _count = 0;
                _bytes = 0;
            }
        }
    }
}

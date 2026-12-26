using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Managers.Diagnostics
{
    // Measures managed allocations: a total rate with GC counts, and per-site numbers through
    // PerformanceDiagnostics.Measure. Can't see the game's own IL2CPP allocations. Sites only count
    // the thread they start on, which is always the main thread.
    internal static class AllocationDiagnostics
    {
        private const int MaxReportedRegions = 8;

        internal sealed class Region
        {
            internal string Name;
            internal long Bytes;
            internal long Calls;
        }

        private readonly struct RegionSnapshot
        {
            internal readonly string Name;
            internal readonly long Bytes;
            internal readonly long Calls;

            internal RegionSnapshot(string name, long bytes, long calls)
            {
                Name = name;
                Bytes = bytes;
                Calls = calls;
            }
        }

        private static readonly Dictionary<string, Region> Regions = new(StringComparer.Ordinal);
        private static readonly List<RegionSnapshot> RegionScratch = new(16);
        private static readonly Comparison<RegionSnapshot> ByBytesDescending =
            static (a, b) => b.Bytes.CompareTo(a.Bytes);

        private static bool _primed;
        private static float _lastReportTime = -999f;
        private static long _lastAllocatedBytes;
        private static int _lastGen0;
        private static int _lastGen1;
        private static int _lastGen2;
        private static int _windowFrames;

        internal static MeterScope Measure(string site)
        {
            var region = GetOrCreateRegion(site);
            if (region == null)
                return default;
            return new MeterScope(region, GC.GetAllocatedBytesForCurrentThread());
        }

        private static Region GetOrCreateRegion(string site)
        {
            if (string.IsNullOrEmpty(site))
                return null;
            if (Regions.TryGetValue(site, out var existing))
                return existing;
            var created = new Region { Name = site };
            Regions[site] = created;
            return created;
        }

        internal static void Sample(float intervalSeconds)
        {
            var now = Time.unscaledTime;

            if (!_primed)
            {
                Prime(now);
                return;
            }

            _windowFrames++;

            float elapsed = now - _lastReportTime;
            if (elapsed < intervalSeconds)
                return;

            long allocated = GC.GetTotalAllocatedBytes(precise: false);
            int gen0 = GC.CollectionCount(0);
            int gen1 = GC.CollectionCount(1);
            int gen2 = GC.CollectionCount(2);

            long bytes = allocated - _lastAllocatedBytes;
            float bytesPerSecond = bytes / elapsed;
            float kbPerFrame = _windowFrames > 0 ? bytes / (float)_windowFrames / 1024f : 0f;

            ModLogger.Diag(
                $"[alloc] {bytesPerSecond / 1024f:F1} KB/s managed (avg {kbPerFrame:F1} KB/frame) " +
                $"over {elapsed:F1}s / {_windowFrames} frame(s); " +
                $"gen0 +{gen0 - _lastGen0}, gen1 +{gen1 - _lastGen1}, gen2 +{gen2 - _lastGen2}; " +
                $"heap {GC.GetTotalMemory(false) / (1024f * 1024f):F1} MB. " +
                $"CoreCLR process allocations (other managed plugins included); IL2CPP game allocations are not counted. " +
                $"Metered regions below are mod-only. " +
                PerformanceDiagnostics.DescribeContext());
            ReportRegions(elapsed);

            _lastReportTime = now;
            _lastAllocatedBytes = allocated;
            _lastGen0 = gen0;
            _lastGen1 = gen1;
            _lastGen2 = gen2;
            _windowFrames = 0;
        }

        private static void ReportRegions(float elapsed)
        {
            if (Regions.Count == 0)
                return;

            RegionScratch.Clear();
            foreach (var region in Regions.Values)
            {
                // Reset every site, even the ones we don't print. Otherwise they keep adding up and
                // show a rate from several windows.
                long bytes = Interlocked.Exchange(ref region.Bytes, 0);
                long calls = Interlocked.Exchange(ref region.Calls, 0);
                RegionScratch.Add(new RegionSnapshot(region.Name, bytes, calls));
            }
            RegionScratch.Sort(ByBytesDescending);

            ModLogger.Diag("[alloc]   (regions nest: a parent region includes its children)");

            for (int i = 0; i < RegionScratch.Count && i < MaxReportedRegions; i++)
            {
                var region = RegionScratch[i];
                if (region.Bytes <= 0 && region.Calls <= 0)
                    continue;

                float rate = region.Bytes / elapsed;
                float callsPerSecond = region.Calls / elapsed;
                double perCall = region.Calls > 0 ? (double)region.Bytes / region.Calls : 0d;

                // Padded by hand, BepInEx's log handler doesn't support alignment.
                ModLogger.Diag(
                    $"[alloc]   {region.Name.PadRight(26)} {rate / 1024f,9:F1} KB/s " +
                    $"{callsPerSecond,8:F1} calls/s {perCall,10:F0} B/call");
            }
        }

        private static void Prime(float now)
        {
            _primed = true;
            _lastReportTime = now;
            _lastAllocatedBytes = GC.GetTotalAllocatedBytes(precise: false);
            _lastGen0 = GC.CollectionCount(0);
            _lastGen1 = GC.CollectionCount(1);
            _lastGen2 = GC.CollectionCount(2);
            _windowFrames = 0;
        }

        internal static void Reset()
        {
            _primed = false;
            _lastReportTime = -999f;
            _windowFrames = 0;
            foreach (var region in Regions.Values)
            {
                Interlocked.Exchange(ref region.Bytes, 0);
                Interlocked.Exchange(ref region.Calls, 0);
            }
        }

        internal readonly struct MeterScope : IDisposable
        {
            private readonly Region _region;
            private readonly long _startBytes;

            internal MeterScope(Region region, long startBytes)
            {
                _region = region;
                _startBytes = startBytes;
            }

            public void Dispose()
            {
                if (_region == null)
                    return;
                long delta = GC.GetAllocatedBytesForCurrentThread() - _startBytes;
                if (delta > 0)
                    Interlocked.Add(ref _region.Bytes, delta);
                // Count every call, even ones that allocate nothing, or calls/s and B/call are
                // wrong.
                Interlocked.Increment(ref _region.Calls);
            }
        }
    }
}

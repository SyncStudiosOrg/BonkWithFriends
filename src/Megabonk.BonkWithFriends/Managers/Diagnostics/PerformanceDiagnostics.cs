using System;
using System.Diagnostics;
using Megabonk.BonkWithFriends.Networking.Steam;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Managers.Diagnostics
{
    // Unity's profiler can't attach to the released game, so we measure allocations and frame times
    // ourselves. Every line includes the enemy and player counts so two windows can be compared.
    //
    // Off by default. When off it only reads two config fields per frame and one bool per measured
    // site.
    internal static class PerformanceDiagnostics
    {
        private static volatile bool _allocationEnabled;
        private static volatile bool _frameTimingEnabled;

        internal static bool AllocationEnabled => _allocationEnabled;

        // Counts the allocations of a block of code under a name. Use it around real work (a spawn,
        // a batch), not one cheap call, since it reads the thread's allocation counter twice.
        internal static AllocationDiagnostics.MeterScope Measure(string site)
        {
            if (!_allocationEnabled)
                return default;
            return AllocationDiagnostics.Measure(site);
        }

        // Starts timing the mod for this frame. Returns 0 when off, and EndModWork then does
        // nothing.
        internal static long BeginModWork()
        {
            if (!_frameTimingEnabled)
                return 0;
            return Stopwatch.GetTimestamp();
        }

        internal static void EndModWork(long startTimestamp)
        {
            if (startTimestamp == 0)
                return;
            double milliseconds = (Stopwatch.GetTimestamp() - startTimestamp)
                * 1000d / Stopwatch.Frequency;
            FrameTimeDiagnostics.RecordModWork(milliseconds);
        }

        internal static void Tick()
        {
            bool allocation = Preferences.DiagnosticsAllocation?.Value == true;
            bool frameTiming = Preferences.DiagnosticsFrameTiming?.Value == true;

            if (allocation != _allocationEnabled)
            {
                _allocationEnabled = allocation;
                if (!allocation)
                    AllocationDiagnostics.Reset();
            }
            if (frameTiming != _frameTimingEnabled)
            {
                _frameTimingEnabled = frameTiming;
                if (!frameTiming)
                    FrameTimeDiagnostics.Reset();
            }

            if (!_allocationEnabled && !_frameTimingEnabled)
                return;

            float interval = Preferences.DiagnosticsIntervalSeconds?.Value ?? 10f;
            if (!float.IsFinite(interval))
                interval = 10f;
            interval = Mathf.Clamp(interval, 1f, 300f);

            if (_allocationEnabled)
                AllocationDiagnostics.Sample(interval);
            if (_frameTimingEnabled)
                FrameTimeDiagnostics.Sample(interval);
        }

        internal static string DescribeContext()
        {
            var ctx = Managers.MatchContext.Current;
            int enemies = 0;
            int players = 0;

            if (ctx != null)
            {
                enemies = SteamNetworkManager.Mode == SteamNetworkMode.Server
                    ? ctx.HostEnemies.ActiveEnemyIds.Count
                    : ctx.RemoteEnemies.ActiveEnemyCount;

                players = ctx.RemotePlayers.PlayerCount;
                if (ctx.LocalPlayer.IsInitialized
                    && ctx.LocalPlayer.LocalPlayer != null
                    && !ctx.LocalPlayer.LocalPlayerState.IsDead)
                {
                    players++;
                }
            }

            string role = SteamNetworkManager.Mode switch
            {
                SteamNetworkMode.Server => "host",
                SteamNetworkMode.Client => "client",
                _ => "solo"
            };

            return $"{enemies} enemies, {players} player(s), {role}";
        }

        // Called on floor and session changes so a report never covers two runs.
        internal static void Reset()
        {
            AllocationDiagnostics.Reset();
            FrameTimeDiagnostics.Reset();
        }
    }
}

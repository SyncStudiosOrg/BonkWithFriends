using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using Assets.Scripts.Game.Spawning.New;
using Assets.Scripts.Game.Spawning.New.Summoners;
using Assets.Scripts.Utility;
using HarmonyLib;
using Megabonk.BonkWithFriends.Managers;
using Megabonk.BonkWithFriends.Networking.Steam;
using UnityEngine;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Spawning;

// Stops the credit loops before they pick the next card, so spawning is spread over frames. What's
// left stays as unspent credits.
//
// Checked in game 1.0.69: Base SpendCredits 0x18046D740, Swarm SpendCredits 0x1804895F0, Base Tick
// 0x18046D990. A null card exits before credits are taken, and Tick ignores the returned list and
// resets spendCreditsTimer afterwards.
internal static class HostSpawnBudgetPatches
{
    private static readonly LinkedList<IntPtr> Waiting = new();
    private static readonly Dictionary<IntPtr, LinkedListNode<IntPtr>> WaitingNodes = new();
    private static BaseSummoner _ticking;
    private static bool _tickDeferred;
    private static BaseSummoner _spending;
    private static long _spendStarted;
    private static int _frame = -1;
    private static int _attempts;
    private static long _spentTicks;
    private static int _maxAttempts;
    private static double _maxTicks;
    private static long _nextReport;
    private static int _generation;

    private static bool Enabled => SteamNetworkManager.Mode == SteamNetworkMode.Server
        && Preferences.HostEnemySpawnBudgeting?.Value == true
        && MatchContext.Current?.GameState.State == GameLifecycleState.GameStarted;

    private static void RefreshFrame()
    {
        int frame = Time.frameCount;
        if (_frame == frame) return;
        _frame = frame; _attempts = 0; _spentTicks = 0;
        _maxAttempts = Math.Clamp(Preferences.HostEnemySpawnsPerFrame?.Value ?? 8, 1, 64);
        float milliseconds = Preferences.HostEnemySpawnBudgetMs?.Value ?? 2f;
        if (!float.IsFinite(milliseconds)) milliseconds = 2f;
        _maxTicks = Math.Clamp(milliseconds, 0.1f, 10f) * Stopwatch.Frequency / 1000d;
    }

    private static void Cancel(IntPtr pointer)
    {
        if (WaitingNodes.Remove(pointer, out var node)) Waiting.Remove(node);
    }

    private static void Defer(BaseSummoner summoner)
    {
        _tickDeferred = true;
        if (!WaitingNodes.ContainsKey(summoner.Pointer))
            WaitingNodes.Add(summoner.Pointer, Waiting.AddLast(summoner.Pointer));
        long now = Environment.TickCount64;
        if (!MyTime.paused && now >= _nextReport)
        {
            _nextReport = now + 5000;
            ModLogger.Diag($"[HostSpawnBudget] Deferred ordinary spawns; attemptsThisFrame={_attempts}, maxAttempts={_maxAttempts}, budgetMs={_maxTicks * 1000d / Stopwatch.Frequency:F1}, waitingSummoners={Waiting.Count}. Unspent native credits resume on later frames.");
        }
    }

    internal static void ClearState()
    {
        _generation++;
        Waiting.Clear(); WaitingNodes.Clear(); _frame = -1; _attempts = 0; _spentTicks = 0; _nextReport = 0;
        // Calls still running restore their own context in finalizers, so don't overwrite it here.
    }

    [HarmonyPatch(typeof(BaseSummoner), nameof(BaseSummoner.Tick))]
    private static class TickScope
    {
        private struct State
        {
            internal BaseSummoner Previous;
            internal bool PreviousDeferred;
            internal int Generation;
            internal bool Active;
        }

        [HarmonyPrefix]
        private static void Prefix(BaseSummoner __instance, out State __state)
        {
            __state = new State { Previous = _ticking, PreviousDeferred = _tickDeferred, Generation = _generation, Active = Enabled };
            if (!__state.Active)
            {
                if (Waiting.Count > 0) ClearState();
                return;
            }
            _ticking = __instance; _tickDeferred = false;
            if (WaitingNodes.ContainsKey(__instance.Pointer))
            {
                if (__instance.credits <= 0f) Cancel(__instance.Pointer);
                else if (!MyTime.paused) __instance.spendCreditsTimer = float.MaxValue;
            }
        }

        [HarmonyFinalizer]
        private static Exception Finalizer(BaseSummoner __instance, State __state, Exception __exception)
        {
            if (__state.Active)
            {
                // Tick resets this timer after SpendCredits. Set it again afterwards, without
                // another round of credits or spawns.
                if (__exception == null && __state.Generation == _generation && Enabled
                    && _tickDeferred && __instance.credits > 0f)
                    __instance.spendCreditsTimer = float.MaxValue;
                else Cancel(__instance.Pointer);
                _ticking = __state.Previous; _tickDeferred = __state.PreviousDeferred;
            }
            return __exception;
        }
    }

    [HarmonyPatch]
    private static class SpendScope
    {
        private struct State
        {
            internal BaseSummoner Previous;
            internal long PreviousStarted;
            internal bool Active;
        }

        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(BaseSummoner), nameof(BaseSummoner.SpendCredits));
            yield return AccessTools.DeclaredMethod(typeof(SwarmSummoner), nameof(SwarmSummoner.SpendCredits));
        }

        [HarmonyPrefix]
        private static void Prefix(BaseSummoner __instance, out State __state)
        {
            __state = new State { Previous = _spending, PreviousStarted = _spendStarted,
                Active = Enabled && _ticking != null && _ticking.Pointer == __instance.Pointer };
            if (!__state.Active) return;
            RefreshFrame();
            _spending = __instance; _spendStarted = Stopwatch.GetTimestamp();
        }

        [HarmonyFinalizer]
        private static Exception Finalizer(State __state, Exception __exception)
        {
            if (__state.Active)
            {
                _spentTicks += Stopwatch.GetTimestamp() - _spendStarted;
                _spending = __state.Previous; _spendStarted = __state.PreviousStarted;
            }
            return __exception;
        }
    }

    [HarmonyPatch(typeof(BaseSummoner), nameof(BaseSummoner.GetRandomCard))]
    private static class CardBudget
    {
        [HarmonyPrefix]
        private static bool Prefix(BaseSummoner __instance, ref EnemyCard __result)
        {
            if (_spending == null || _spending.Pointer != __instance.Pointer) return true;
            long ticks = _spentTicks + Stopwatch.GetTimestamp() - _spendStarted;
            // A summoner that had to wait goes first next frame, so others can't use up its share.
            // The card pick is a safe place to stop the loop.
            bool waitingForOther = Waiting.First != null && Waiting.First.Value != __instance.Pointer;
            if (MyTime.paused || waitingForOther || _attempts >= _maxAttempts
                || (_attempts > 0 && ticks >= _maxTicks))
            {
                Defer(__instance); __result = null; return false;
            }
            Cancel(__instance.Pointer);
            _attempts++; // failed attempts cost CPU too
            return true;
        }
    }

    [HarmonyPatch(typeof(BaseSummoner), nameof(BaseSummoner.Cleanup))]
    private static class Cleanup
    {
        [HarmonyPrefix]
        private static void Prefix(BaseSummoner __instance) => Cancel(__instance.Pointer);
    }
}

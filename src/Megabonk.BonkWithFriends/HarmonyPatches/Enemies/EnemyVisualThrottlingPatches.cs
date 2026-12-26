using System;
using System.Collections.Generic;
using Assets.Scripts.Actors.Enemies;
using HarmonyLib;
using Megabonk.BonkWithFriends.Managers;
using Megabonk.BonkWithFriends.Networking.Steam;
using UnityEngine;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Enemies;

[HarmonyPatch]
internal static class EnemyVisualThrottlingPatches
{
    private sealed class VisualState
    {
        internal Transform Transform;
        internal Renderer[] Renderers;
        internal bool[] OriginalForceOff;
        internal bool Hidden;
        internal bool Protected;
        internal bool Active;
        internal bool Initialized;
        internal int EnemyType = -1;
        internal int LastUsedFrame;
        internal float NextDistanceCheck;
        internal float UpdateInterval;
        internal float NextUpdate;
        internal float NextFixedUpdate;
        // The enemy while it's in ActiveStates, null once released.
        internal Enemy Enemy;
        internal int ActiveIndex = -1;
    }

    // Keyed by native pointer and kept across pool releases, so a respawned enemy doesn't need
    // another GetComponentsInChildren.
    private static readonly Dictionary<IntPtr, VisualState> States = new();

    // A long floor creates a lot of enemy objects, so cap the cache. Released enemies go first and
    // get rebuilt on their next spawn.
    private const int MaxCachedStates = 4096;
    private static readonly List<IntPtr> _staleStateKeys = new(64);
    private static readonly List<(IntPtr Key, int Frame)> _lruScratch = new(64);

    // Spawned enemies, for the host's loop in Tick. ActiveIndex makes add and remove O(1).
    private static readonly List<VisualState> ActiveStates = new(512);
    private static bool _hostHidingApplied;

    private static int _observerFrame = -1;
    private static Vector3 _observerPosition;
    private static bool _observerValid;

    // Goes up once per frame. Cheaper than Time.frameCount, which is an interop call.
    private static int _frameStamp;

    // Refreshed by Tick(). ShouldTick runs twice per enemy per frame, so it can't read the
    // preference, game state or Time every call. Being one frame late is fine.
    private static bool _throttlingActive;
    private static float _now;

    internal static void Tick()
    {
        _now = Time.unscaledTime;
        _frameStamp++;
        _throttlingActive = Preferences.EnemyVisualThrottling?.Value == true
            && MatchContext.Current?.GameState.State == GameLifecycleState.GameStarted;

        if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            HostTick();
    }

    // Hides far renderers on the host. A plain loop is cheaper than a prefix on every enemy, and
    // only enemies due a distance check touch native state.
    private static void HostTick()
    {
        if (!_throttlingActive)
        {
            if (_hostHidingApplied)
            {
                _hostHidingApplied = false;
                for (int i = 0; i < ActiveStates.Count; i++)
                    Restore(ActiveStates[i]);
            }
            return;
        }

        _hostHidingApplied = true;
        float now = _now;
        int frame = _frameStamp;
        for (int i = 0; i < ActiveStates.Count; i++)
        {
            var state = ActiveStates[i];
            state.LastUsedFrame = frame;
            if (now >= state.NextDistanceCheck && state.Enemy is not null)
                HostDistanceCheck(state.Enemy, state);
        }
    }

    private static void AddActive(VisualState state, Enemy enemy)
    {
        state.Enemy = enemy;
        if (state.ActiveIndex >= 0)
            return;
        state.ActiveIndex = ActiveStates.Count;
        ActiveStates.Add(state);
    }

    private static void RemoveActive(VisualState state)
    {
        state.Enemy = null;
        int index = state.ActiveIndex;
        if (index < 0)
            return;
        state.ActiveIndex = -1;
        int last = ActiveStates.Count - 1;
        if (index != last)
        {
            var moved = ActiveStates[last];
            ActiveStates[index] = moved;
            moved.ActiveIndex = index;
        }
        ActiveStates.RemoveAt(last);
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(Enemy), nameof(Enemy.InitEnemy))]
    private static void Init_Postfix(Enemy __instance)
    {
        if (SteamNetworkManager.Mode == SteamNetworkMode.None || !__instance)
            return;

        int enemyType = __instance.enemyData != null ? (int)__instance.enemyData.enemyName : -1;

        if (!States.TryGetValue(__instance.Pointer, out var state))
        {
            if (States.Count >= MaxCachedStates)
                PruneStates();
            state = new VisualState();
            States[__instance.Pointer] = state;
        }

        // Unhide the old renderers before replacing the list, or they stay hidden.
        Restore(state);

        // Rebuild if it's a new object, the pool gave it back as another enemy type, or the old
        // object was destroyed and its address reused.
        if (!state.Initialized || state.EnemyType != enemyType || !state.Transform)
        {
            BuildRenderers(__instance, state);
            state.EnemyType = enemyType;
            state.Initialized = true;
            state.Transform = __instance.transform;
        }

        state.Active = true;
        AddActive(state, __instance);
        state.LastUsedFrame = _frameStamp;
        state.Protected = __instance.IsBoss() || __instance.IsStageBoss() || __instance.IsFinalBoss();
        state.UpdateInterval = 0f;
        state.NextUpdate = state.NextFixedUpdate = 0f;
        state.NextDistanceCheck = Time.unscaledTime + (__instance.id & 15u) / 16f * 0.25f;
    }

    // Only the body renderers. Leave map markers and particle telegraphs alone.
    private static void BuildRenderers(Enemy enemy, VisualState state)
    {
        var all = enemy.GetComponentsInChildren<Renderer>(true);
        int length = all.Length;

        var matches = new List<Renderer>(8);
        for (int i = 0; i < length; i++)
        {
            var renderer = all[i];
            if (renderer is MeshRenderer || renderer is SkinnedMeshRenderer)
                matches.Add(renderer);
        }

        int count = matches.Count;
        state.Renderers = new Renderer[count];
        state.OriginalForceOff = new bool[count];
        for (int i = 0; i < count; i++)
        {
            var renderer = matches[i];
            state.Renderers[i] = renderer;
            state.OriginalForceOff[i] = renderer && renderer.forceRenderingOff;
        }
    }

    private static void PruneStates()
    {
        _staleStateKeys.Clear();
        foreach (var pair in States)
        {
            if (!pair.Value.Active)
                _staleStateKeys.Add(pair.Key);
        }
        for (int i = 0; i < _staleStateKeys.Count; i++)
        {
            // Restore first. An enemy dropped while hidden would keep forceRenderingOff, and the
            // next rebuild would save that as its normal state.
            if (States.TryGetValue(_staleStateKeys[i], out var stale))
            {
                Restore(stale);
                RemoveActive(stale);
            }
            States.Remove(_staleStateKeys[i]);
        }
        _staleStateKeys.Clear();

        if (States.Count < MaxCachedStates)
            return;

        // Everything left is alive, so drop the least recently used. Clearing it all would turn the
        // throttle off for every live enemy mid-swarm.
        int target = MaxCachedStates * 3 / 4;
        _lruScratch.Clear();
        foreach (var pair in States)
            _lruScratch.Add((pair.Key, pair.Value.LastUsedFrame));
        _lruScratch.Sort(static (a, b) => a.Frame.CompareTo(b.Frame));

        for (int i = 0; i < _lruScratch.Count && States.Count > target; i++)
        {
            var key = _lruScratch[i].Key;
            if (!States.TryGetValue(key, out var evicted))
                continue;
            Restore(evicted);
            RemoveActive(evicted);
            States.Remove(key);
        }
        _lruScratch.Clear();
    }

    // Clients only (ModeGatedPatches). The host hides renderers from Tick.
    internal static bool Update_Prefix(Enemy __instance) => ShouldTick(__instance, false);

    internal static bool FixedUpdate_Prefix(Enemy __instance) => ShouldTick(__instance, true);

    private static bool ShouldTick(Enemy enemy, bool fixedUpdate)
    {
        if (SteamNetworkManager.Mode == SteamNetworkMode.None)
            return true;

        if (!States.TryGetValue(enemy.Pointer, out var state) || !state.Active)
            return true;

        // Lets the prune tell live enemies from ones destroyed without being released.
        state.LastUsedFrame = _frameStamp;

        // Only a former client that's now hosting gets here. The host doesn't throttle updates.
        if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
            return true;

        if (!_throttlingActive || state.Protected)
        {
            Restore(state);
            return true;
        }

        float now = _now;
        // Close and visible, so skip the native HP read until the next distance check. Hidden or
        // far enemies still read it, so a dying one is unhidden right away.
        if (state.UpdateInterval == 0f && !state.Hidden && now < state.NextDistanceCheck)
            return true;

        if (!state.Transform)
        {
            Restore(state);
            return true;
        }

        if (enemy.hp <= 0f)
        {
            Restore(state);
            return true;
        }

        if (now >= state.NextDistanceCheck)
        {
            state.NextDistanceCheck = now + 0.25f;
            RefreshObserver();
            float distanceSq = _observerValid
                ? (state.Transform.position - _observerPosition).sqrMagnitude : 0f;
            // Two distances, so it doesn't flicker at the edge.
            bool hide = _observerValid && distanceSq > (state.Hidden ? 140f * 140f : 150f * 150f);
            SetHidden(state, hide);
            state.UpdateInterval = distanceSq <= 35f * 35f ? 0f
                : distanceSq <= 75f * 75f ? 0.05f
                : distanceSq <= 150f * 150f ? 0.1f : 0.2f;
        }

        // Clients never throttle nearby enemies or special-attack telegraphs.
        if (state.UpdateInterval == 0f || enemy.allowSpecialAttacks)
            return true;

        // New status effects apply right away, even on far enemies.
        var pendingDebuffs = fixedUpdate ? enemy.debuffsToAdd : null;
        if (pendingDebuffs != null && pendingDebuffs.Count > 0)
            return true;

        ref float next = ref (fixedUpdate ? ref state.NextFixedUpdate : ref state.NextUpdate);
        if (now < next)
            return false;
        next = now + state.UpdateInterval;
        return true;
    }

    // Host version: only hides far enemies and never slows their updates. HP is only read here,
    // every quarter second.
    private static void HostDistanceCheck(Enemy enemy, VisualState state)
    {
        float now = _now;
        if (now < state.NextDistanceCheck)
            return;
        state.NextDistanceCheck = now + 0.25f;

        if (!state.Transform)
        {
            Restore(state);
            return;
        }

        RefreshObserver();
        float distanceSq = _observerValid
            ? (state.Transform.position - _observerPosition).sqrMagnitude : 0f;
        bool hide = !state.Protected && enemy.hp > 0f && _observerValid
            && distanceSq > (state.Hidden ? 140f * 140f : 150f * 150f);
        SetHidden(state, hide);
    }

    private static void RefreshObserver()
    {
        if (_observerFrame == _frameStamp)
            return;
        _observerFrame = _frameStamp;
        var camera = ObserverCamera.Resolve();
        var observer = camera ? camera.transform : MatchContext.Current?.LocalPlayer?.LocalPlayer?.transform;
        _observerValid = observer;
        if (_observerValid)
            _observerPosition = observer.position;
    }

    private static void SetHidden(VisualState state, bool hidden)
    {
        if (state.Hidden == hidden)
            return;
        state.Hidden = hidden;
        for (int i = 0; i < state.Renderers.Length; i++)
        {
            var renderer = state.Renderers[i];
            if (renderer)
                renderer.forceRenderingOff = hidden || state.OriginalForceOff[i];
        }
    }

    private static void Restore(VisualState state) => SetHidden(state, false);

    [HarmonyPostfix]
    [HarmonyPatch(typeof(Enemy), nameof(Enemy.ReleaseToPool))]
    private static void Release_Postfix(Enemy __instance, bool __runOriginal)
    {
        // A client's pool return can be blocked until the host removes the enemy. Keep the state
        // active then.
        if (__runOriginal && __instance is not null && States.TryGetValue(__instance.Pointer, out var state))
        {
            Restore(state);
            state.Active = false;
            RemoveActive(state);
        }
    }

    internal static void ClearState()
    {
        foreach (var state in States.Values)
            Restore(state);
        States.Clear();
        for (int i = 0; i < ActiveStates.Count; i++)
        {
            ActiveStates[i].ActiveIndex = -1;
            ActiveStates[i].Enemy = null;
        }
        ActiveStates.Clear();
        _hostHidingApplied = false;
        _staleStateKeys.Clear();
        _lruScratch.Clear();
        _observerFrame = -1;
        _observerValid = false;
        _throttlingActive = false;
        ObserverCamera.Reset();
    }
}

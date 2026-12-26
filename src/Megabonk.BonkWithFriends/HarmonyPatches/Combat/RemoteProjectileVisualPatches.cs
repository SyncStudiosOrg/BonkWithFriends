using System;
using System.Collections.Generic;
using Assets.Scripts.Inventory__Items__Pickups.Weapons.Projectiles;
using System.Diagnostics;
using Megabonk.BonkWithFriends.Managers;
using UnityEngine;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Combat;

internal static class RemoteProjectileVisualPatches
{
    private sealed class VisualState
    {
        internal ProjectileBase Projectile;
        internal Transform Transform;
        internal ParticleSystemRenderer[] Renderers;
        internal bool[] OriginalForceOff;
        internal int ActiveIndex = -1;
        internal bool Hidden;
        internal float NextCheck;
    }

    private static readonly Dictionary<IntPtr, VisualState> States = new();
    private static readonly List<VisualState> Active = new();
    private static int _cursor;

    // Called once per remote projectile after init. Local and enemy projectiles are never added.
    // Renderers stay cached across pool reuse on this floor.
    internal static void Register(ProjectileBase projectile, uint networkId)
    {
        if (!projectile) return;
        if (!States.TryGetValue(projectile.Pointer, out var state) || !state.Projectile)
        {
            var renderers = projectile.GetComponentsInChildren<ParticleSystemRenderer>(true);
            state = new VisualState
            {
                Projectile = projectile,
                Transform = projectile.transform,
                Renderers = renderers,
                OriginalForceOff = new bool[renderers.Length]
            };
            States[projectile.Pointer] = state;
        }
        Restore(state);
        // Read after Set, since native init can change the visuals.
        for (int i = 0; i < state.Renderers.Length; i++)
            state.OriginalForceOff[i] = state.Renderers[i] && state.Renderers[i].forceRenderingOff;
        if (state.ActiveIndex < 0 && state.Renderers.Length > 0)
        {
            state.ActiveIndex = Active.Count;
            Active.Add(state);
        }
        state.NextCheck = Time.unscaledTime + (networkId & 15u) / 16f * 0.25f;
    }

    // Checks a few per frame, so we don't need a global ProjectileBase.Update patch. Very large
    // swarms take longer than 250 ms to refresh.
    internal static void Tick()
    {
        if (Active.Count == 0) return;
        bool enabled = Preferences.RemoteProjectileVisualThrottling?.Value == true
            && MatchContext.Current?.GameState.State == GameLifecycleState.GameStarted;
        var camera = enabled ? ObserverCamera.Resolve() : null;
        Vector3 observer = camera ? camera.transform.position : default;
        float now = Time.unscaledTime;
        long start = Stopwatch.GetTimestamp();
        int visits = Math.Min(64, Active.Count);
        for (int i = 0; i < visits && Active.Count > 0; i++)
        {
            if (_cursor >= Active.Count) _cursor = 0;
            var state = Active[_cursor];
            if (!state.Projectile || !state.Transform)
            {
                RemoveActive(state);
            }
            else
            {
                _cursor++;
                if (!enabled || !camera) Restore(state);
                else if (now >= state.NextCheck)
                {
                    state.NextCheck = now + 0.25f;
                    float threshold = state.Hidden ? 140f : 150f;
                    SetHidden(state, (state.Transform.position - observer).sqrMagnitude > threshold * threshold);
                }
            }
            if ((Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency >= 0.5d) break;
        }
    }

    private static void RemoveActive(VisualState state)
    {
        int index = state.ActiveIndex;
        if (index < 0) return;
        int last = Active.Count - 1;
        if (index != last)
        {
            var moved = Active[last];
            Active[index] = moved;
            moved.ActiveIndex = index;
        }
        Active.RemoveAt(last);
        state.ActiveIndex = -1;
    }

    internal static void Unregister(ProjectileBase projectile)
    {
        if (projectile is null || !States.TryGetValue(projectile.Pointer, out var state)) return;
        Restore(state);
        RemoveActive(state);
    }

    private static void Restore(VisualState state) => SetHidden(state, false);

    private static void SetHidden(VisualState state, bool hidden)
    {
        if (state.Hidden == hidden) return;
        state.Hidden = hidden;
        for (int i = 0; i < state.Renderers.Length; i++)
        {
            var renderer = state.Renderers[i];
            if (renderer) renderer.forceRenderingOff = hidden || state.OriginalForceOff[i];
        }
    }

    internal static void ClearState()
    {
        foreach (var state in States.Values) Restore(state);
        States.Clear();
        Active.Clear();
        _cursor = 0;
    }
}

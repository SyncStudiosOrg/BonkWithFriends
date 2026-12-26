using HarmonyLib;
using System;
using System.Collections.Generic;

using Megabonk.BonkWithFriends.Networking.Steam;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Player
{
    [HarmonyPatch(typeof(DeathPP))]
    public static class DeathPPPatches
    {
        private sealed class Snapshot
        {
            internal IntPtr ColorGradingPointer;
            internal bool CgEnabled;
            internal bool CgActive;
            internal float PostExposure;
            internal float Contrast;
            internal float Saturation;
            internal IntPtr VignettePointer;
            internal float VignetteIntensity;
            internal float VignetteSmoothness;
        }

        private static readonly Dictionary<IntPtr, Snapshot> Baselines = new();

        [HarmonyPostfix]
        [HarmonyPatch(nameof(DeathPP.Awake))]
        private static void Awake_Postfix(DeathPP __instance) => CaptureBaseline(__instance, false);

        [HarmonyPostfix]
        [HarmonyPatch(nameof(DeathPP.OnDestroy))]
        private static void OnDestroy_Postfix(DeathPP __instance) => Baselines.Remove(__instance.Pointer);

        // Has to run before PlayerDied, because the callback that used to do this is now held back.
        internal static void CaptureBeforeDeath()
        {
            foreach (var effect in UnityEngine.Object.FindObjectsOfType<DeathPP>(true))
                CaptureBaseline(effect, true);
        }

        private static void CaptureBaseline(DeathPP effect, bool replace)
        {
            if (!effect || effect.dead || (!replace && Baselines.ContainsKey(effect.Pointer))) return;
            var cg = effect.cg;
            var vignette = effect.vignette;
            if (cg == null && vignette == null) return;

            Baselines[effect.Pointer] = new Snapshot
            {
                ColorGradingPointer = cg != null ? cg.Pointer : IntPtr.Zero,
                CgEnabled = cg != null && cg.enabled != null && cg.enabled.value,
                CgActive = cg != null && cg.active,
                PostExposure = cg?.postExposure != null ? cg.postExposure.value : 0f,
                Contrast = cg?.contrast != null ? cg.contrast.value : 0f,
                Saturation = cg?.saturation != null ? cg.saturation.value : 0f,
                VignettePointer = vignette != null ? vignette.Pointer : IntPtr.Zero,
                VignetteIntensity = vignette?.intensity != null ? vignette.intensity.value : 0f,
                VignetteSmoothness = vignette?.smoothness != null ? vignette.smoothness.value : 0.2f
            };
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(DeathPP.OnPlayerDied))]
        public static bool OnPlayerDied_Prefix(DeathPP __instance)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return true;

            CaptureBaseline(__instance, false);

            // Normally held back for a death you can be revived from, but something may still call
            // it.
            var matchContext = Managers.MatchContext.Current;
            bool recoverableDeath =
                matchContext != null &&
                matchContext.RemotePlayers?.AreAllRemotePlayersDead() == false;

            if (recoverableDeath)
            {
                // A late callback may have darkened it already. Leave the others alone.
                if (__instance.dead)
                    RestoreEffect(__instance);
                ModLogger.Msg("[DeathPPPatches] Suppressed recoverable multiplayer death blackout");
                return false;
            }

            return true;
        }

        // On revive, only restore effects whose dead flag is set. Rewriting every DeathPP in 0.5.3
        // probably caused the black screen on clients.
        public static void ResetDeathEffect()
        {
            int restored = 0, untouched = 0;
            foreach (var effect in UnityEngine.Object.FindObjectsOfType<DeathPP>(true))
            {
                if (!effect || !effect.dead)
                {
                    untouched++;
                    continue;
                }

                RestoreEffect(effect);
                restored++;
            }

            ModLogger.Msg($"[DeathPPPatches] Revive: restored {restored} darkened death effect(s), left {untouched} untouched.");
        }

        private static void RestoreEffect(DeathPP effect)
        {
            if (!effect) return;
            effect.dead = false;
            Baselines.TryGetValue(effect.Pointer, out var snapshot);

            var cg = effect.cg;
            if (cg != null)
            {
                bool captured = snapshot != null && snapshot.ColorGradingPointer == cg.Pointer;
                if (captured)
                {
                    if (cg.enabled != null) cg.enabled.value = snapshot.CgEnabled;
                    cg.active = snapshot.CgActive;
                }
                if (cg.postExposure != null) cg.postExposure.value = captured ? snapshot.PostExposure : 0f;
                if (cg.contrast != null) cg.contrast.value = captured ? snapshot.Contrast : 0f;
                if (cg.saturation != null) cg.saturation.value = captured ? snapshot.Saturation : 0f;
            }

            var vignette = effect.vignette;
            if (vignette != null)
            {
                bool captured = snapshot != null && snapshot.VignettePointer == vignette.Pointer;
                // No snapshot, so only reset what DeathPP.Update changes.
                if (vignette.intensity != null) vignette.intensity.value = captured ? snapshot.VignetteIntensity : 0f;
                if (vignette.smoothness != null) vignette.smoothness.value = captured ? snapshot.VignetteSmoothness : 0.2f;
            }
        }

        // Drops the snapshots on scene unload without touching the scene.
        public static void ClearState()
        {
            Baselines.Clear();
        }
    }
}

using System;
using System.Runtime.InteropServices;
using BepInEx.Unity.IL2CPP.Hook;
using HarmonyLib;
using Megabonk.BonkWithFriends.Managers.Enemies;
using UnityEngine;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Unity
{
    // Makes MyPlayer.Instance.transform return the targeted remote player while a special attack
    // runs (EnemyTargetTracker).
    //
    // Every .transform read in the game goes through Component.get_transform, so this is a native
    // detour on raw pointers. A Harmony prefix would resolve managed wrappers on every call.
    // Normally it's two pointer compares and a call to the original.
    internal static unsafe class ComponentTransformRetargetPatches
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr GetTransformDelegate(IntPtr self, IntPtr methodInfo);

        // Keep these referenced, native code holds pointers to them.
        private static GetTransformDelegate _detourDelegate;
        private static GetTransformDelegate _originalDelegate;
        private static INativeDetour _detour;
        private static delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr> _original;
        private static bool _redirectFailureLogged;

        internal static void Install()
        {
            if (_detour != null)
                return;

            try
            {
                _detourDelegate = Detour;
                _detour = NativeDetourUtility.Apply(
                    AccessTools.PropertyGetter(typeof(Component), nameof(Component.transform)),
                    _detourDelegate, out _originalDelegate);
                _original = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr>)_detour.TrampolinePtr;
            }
            catch (Exception ex)
            {
                // The game works without it. Special attacks aimed at remote players just hit the
                // local player instead.
                ModLogger.Error("[TransformRetarget] Could not install the Component.get_transform detour; remote special-attack retargeting is disabled.", ex);
            }
        }

        private static IntPtr Detour(IntPtr self, IntPtr methodInfo)
        {
            // Hot path: no attack running, or not the local player's component.
            IntPtr localPlayer = EnemyTargetTracker.ActiveLocalPlayerPointer;
            if (localPlayer == IntPtr.Zero || self != localPlayer || EnemyTargetTracker.ActiveDepth == 0)
                return _original(self, methodInfo);

            return Redirect(self, methodInfo);
        }

        private static IntPtr Redirect(IntPtr self, IntPtr methodInfo)
        {
            // Exceptions must not escape into native code.
            try
            {
                // The remote player can be destroyed during an attack.
                var remoteTransform = EnemyTargetTracker.ActiveTransform;
                if (remoteTransform is not null && remoteTransform)
                    return remoteTransform.Pointer;
            }
            catch (Exception ex)
            {
                if (!_redirectFailureLogged)
                {
                    _redirectFailureLogged = true;
                    ModLogger.Error("[TransformRetarget] Redirect failed; using the local player's transform.", ex);
                }
            }

            return _original(self, methodInfo);
        }
    }
}

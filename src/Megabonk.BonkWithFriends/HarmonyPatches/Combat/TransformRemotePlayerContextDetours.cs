using System;
using System.Runtime.InteropServices;
using Assets.Scripts.Actors.Player;
using BepInEx.Unity.IL2CPP.Hook;
using HarmonyLib;
using Il2CppInterop.Runtime.Runtime;
using Megabonk.BonkWithFriends.HarmonyPatches.Unity;
using Megabonk.BonkWithFriends.Managers.Player;
using UnityEngine;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Combat
{
    // While a remote player's projectile or attack runs here (RemotePlayerContext active), reads of
    // the local player's transforms return the remote player's, so vanilla code aims from the right
    // body. Raw detours because every position/rotation/forward read in the game lands here, see
    // NativeDetourUtility.
    //
    // Native signature (IDA, game 1.0.69): T* fn(T* retstr, Transform* self, MethodInfo* method),
    // returns retstr. get_forward reads get_rotation_Injected, so it needs its own hook.
    internal static unsafe class TransformRemotePlayerContextDetours
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr StructGetterDelegate(IntPtr retstr, IntPtr self, IntPtr methodInfo);

        // Keep these referenced, native code holds pointers to them.
        private static StructGetterDelegate _positionDetour, _positionOriginalDelegate;
        private static StructGetterDelegate _rotationDetour, _rotationOriginalDelegate;
        private static StructGetterDelegate _forwardDetour, _forwardOriginalDelegate;
        private static INativeDetour _positionHook, _rotationHook, _forwardHook;
        private static delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr> _position;
        private static delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr> _rotation;
        private static delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr> _forward;
        private static bool _redirectFailureLogged;

        internal static void Install()
        {
            if (_positionHook != null)
                return;

            try
            {
                _positionDetour = GetPosition;
                _positionHook = NativeDetourUtility.Apply(
                    AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.position)),
                    _positionDetour, out _positionOriginalDelegate);
                _position = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr>)_positionHook.TrampolinePtr;

                _rotationDetour = GetRotation;
                _rotationHook = NativeDetourUtility.Apply(
                    AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.rotation)),
                    _rotationDetour, out _rotationOriginalDelegate);
                _rotation = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr>)_rotationHook.TrampolinePtr;

                _forwardDetour = GetForward;
                _forwardHook = NativeDetourUtility.Apply(
                    AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.forward)),
                    _forwardDetour, out _forwardOriginalDelegate);
                _forward = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr>)_forwardHook.TrampolinePtr;
            }
            catch (Exception ex)
            {
                // Hooks installed before the failure still work.
                ModLogger.Error("[RemoteTransformContext] Could not install the Transform getter detours; remote projectiles may use the local player's pose.", ex);
            }
        }

        private static IntPtr GetPosition(IntPtr retstr, IntPtr self, IntPtr methodInfo)
        {
            if (!RemotePlayerContext.IsActive)
                return _position(retstr, self, methodInfo);

            if (TryGetRemoteEquivalent(self, out var remote) && TryRead(remote, 0, retstr))
                return retstr;
            return _position(retstr, self, methodInfo);
        }

        private static IntPtr GetRotation(IntPtr retstr, IntPtr self, IntPtr methodInfo)
        {
            if (!RemotePlayerContext.IsActive)
                return _rotation(retstr, self, methodInfo);

            if (TryGetRemoteEquivalent(self, out var remote) && TryRead(remote, 1, retstr))
                return retstr;
            return _rotation(retstr, self, methodInfo);
        }

        private static IntPtr GetForward(IntPtr retstr, IntPtr self, IntPtr methodInfo)
        {
            if (!RemotePlayerContext.IsActive)
                return _forward(retstr, self, methodInfo);

            if (TryGetRemoteEquivalent(self, out var remote) && TryRead(remote, 2, retstr))
                return retstr;
            return _forward(retstr, self, methodInfo);
        }

        // Reading the remote transform lands in these detours again. It isn't under the local
        // player, so that read goes to the original getter.
        private static bool TryRead(Transform remote, int getter, IntPtr retstr)
        {
            try
            {
                switch (getter)
                {
                    case 0: *(Vector3*)retstr = remote.position; break;
                    case 1: *(Quaternion*)retstr = remote.rotation; break;
                    default: *(Vector3*)retstr = remote.forward; break;
                }
                return true;
            }
            catch (Exception ex)
            {
                LogRedirectFailure(ex);
                return false;
            }
        }

        private static bool TryGetRemoteEquivalent(IntPtr self, out Transform remoteTransform)
        {
            remoteTransform = null;
            if (self == IntPtr.Zero)
                return false; // the original throws the NullReferenceException vanilla expects

            // Exceptions must not escape into native code.
            try
            {
                var localTransform = Il2CppObjectPool.Get<Transform>(self);
                if (!localTransform)
                    return false;

                var localPlayer = MyPlayer.Instance;
                if (!localPlayer)
                    return false;

                var localPlayerTransform = localPlayer.transform;
                if (!localPlayerTransform)
                    return false;

                if (!RemotePlayerContext.TryGetCurrentPlayer(out var remotePlayer))
                    return false;

                return remotePlayer.TryMapLocalTransform(localTransform, localPlayerTransform, out remoteTransform);
            }
            catch (Exception ex)
            {
                LogRedirectFailure(ex);
                remoteTransform = null;
                return false;
            }
        }

        private static void LogRedirectFailure(Exception ex)
        {
            if (_redirectFailureLogged)
                return;
            _redirectFailureLogged = true;
            ModLogger.Error("[RemoteTransformContext] Remote transform redirect failed; using the local transform.", ex);
        }
    }
}

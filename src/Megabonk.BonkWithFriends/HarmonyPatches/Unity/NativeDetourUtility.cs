using System;
using System.Reflection;
using System.Runtime.InteropServices;
using BepInEx.Unity.IL2CPP.Hook;
using Il2CppInterop.Common;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Unity
{
    // Raw native detours for Unity getters that are too hot for Harmony. A Harmony patch resolves
    // managed wrappers for the instance and result on every call, a raw detour only handles
    // pointers.
    //
    // Keep the returned detour and both delegates in static fields forever, since native code
    // points at them. Never let an exception escape a detour, and keep the common path to pointer
    // compares.
    internal static class NativeDetourUtility
    {
        internal static INativeDetour Apply<TDelegate>(MethodBase interopMethod, TDelegate detour, out TDelegate original)
            where TDelegate : Delegate
        {
            var methodInfoField = Il2CppInteropUtils.GetIl2CppMethodInfoPointerFieldForGeneratedMethod(interopMethod)
                ?? throw new InvalidOperationException($"{interopMethod} has no IL2CPP MethodInfo field.");
            var methodInfo = (IntPtr)methodInfoField.GetValue(null);
            // methodPointer is the first field of Il2CppMethodInfo.
            IntPtr native = methodInfo == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(methodInfo);
            if (native == IntPtr.Zero)
                throw new InvalidOperationException($"{interopMethod} has no native method pointer.");

            var applied = INativeDetour.CreateAndApply(native, detour, out original);
            ModLogger.Diag($"[NativeDetour] {interopMethod.DeclaringType?.Name}.{interopMethod.Name} detoured at 0x{native.ToInt64():X}.");
            return applied;
        }
    }
}

using System;
using System.Runtime.InteropServices;
using Assets.Scripts.Actors.Enemies;
using Assets.Scripts.Inventory.Stats;
using Assets.Scripts.Menu.Shop;
using BepInEx.Unity.IL2CPP.Hook;
using HarmonyLib;
using Megabonk.BonkWithFriends.HarmonyPatches.Unity;
using Megabonk.BonkWithFriends.Networking.Steam;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Game
{
    // On the host, GetStat(Difficulty) returns the party average, so enemy HP, speed and spawns
    // follow everyone's Difficulty. EnemyStats.GetDamage still uses the victim's own. Native detour
    // because GetStat serves every stat read: float fn(EStat, MethodInfo*).
    [HarmonyPatch]
    internal static unsafe class TeamDifficultyPatches
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate float GetStatDelegate(int stat, IntPtr methodInfo);

        private const int DifficultyStat = (int)EStat.Difficulty;

        // Keep these referenced, native code holds pointers to them.
        private static GetStatDelegate _detour, _originalDelegate;
        private static INativeDetour _hook;
        private static delegate* unmanaged[Cdecl]<int, IntPtr, float> _original;
        private static bool _exceptionLogged;

        // Main thread. Set by Refresh, read on every Difficulty lookup.
        private static bool _active;
        private static float _remoteSum;
        private static int _remoteCount;
        private static int _victimScopeDepth;

        internal static void Install()
        {
            if (_hook != null)
                return;

            try
            {
                _detour = GetStat;
                _hook = NativeDetourUtility.Apply(
                    AccessTools.Method(typeof(PlayerStats), nameof(PlayerStats.GetStat), new[] { typeof(EStat) }),
                    _detour, out _originalDelegate);
                _original = (delegate* unmanaged[Cdecl]<int, IntPtr, float>)_hook.TrampolinePtr;
            }
            catch (Exception ex)
            {
                ModLogger.Error("[TeamDifficulty] Could not install the PlayerStats.GetStat detour; enemies follow the host's Difficulty only.", ex);
            }
        }

        // This player's own Difficulty, not the average.
        internal static float LocalDifficulty()
        {
            return _original != null ? _original(DifficultyStat, IntPtr.Zero) : PlayerStats.GetStat(EStat.Difficulty);
        }

        // Host: recalculate from the values teammates sent.
        internal static void Refresh(System.Collections.Generic.IEnumerable<float> remoteDifficulties)
        {
            float sum = 0f;
            int count = 0;
            if (SteamNetworkManager.Mode == SteamNetworkMode.Server && remoteDifficulties != null)
            {
                foreach (float value in remoteDifficulties)
                {
                    if (!float.IsFinite(value))
                        continue;
                    sum += value;
                    count++;
                }
            }

            _remoteSum = sum;
            _remoteCount = count;
            _active = count > 0;
        }

        internal static void ClearState()
        {
            _active = false;
            _remoteSum = 0f;
            _remoteCount = 0;
            _victimScopeDepth = 0;
        }

        private static float GetStat(int stat, IntPtr methodInfo)
        {
            float value = _original(stat, methodInfo);
            if (stat != DifficultyStat || !_active || _victimScopeDepth > 0)
                return value;

            // Exceptions must not escape into native code.
            try
            {
                return (value + _remoteSum) / (_remoteCount + 1);
            }
            catch (Exception ex)
            {
                if (!_exceptionLogged)
                {
                    _exceptionLogged = true;
                    ModLogger.Error("[TeamDifficulty] Team Difficulty substitution failed; using the host's own.", ex);
                }
                return value;
            }
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(EnemyStats), nameof(EnemyStats.GetDamage))]
        private static void GetDamage_Prefix() => _victimScopeDepth++;

        [HarmonyFinalizer]
        [HarmonyPatch(typeof(EnemyStats), nameof(EnemyStats.GetDamage))]
        private static void GetDamage_Finalizer()
        {
            if (_victimScopeDepth > 0)
                _victimScopeDepth--;
        }
    }
}

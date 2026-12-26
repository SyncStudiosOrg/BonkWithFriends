using System;
using Assets.Scripts.Actors.Enemies;
using Assets.Scripts.Game.Combat.EnemySpecialAttacks;
using Assets.Scripts.Game.Combat.EnemySpecialAttacks.Implementations;
using HarmonyLib;
using Megabonk.BonkWithFriends.Managers.Enemies;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Enemies.SpecialAttacks
{
    internal static class SpecialAttackRetargetBracket
    {
        internal static void Push(Enemy enemy, out bool state)
        {
            // enemy can be null. Push 0 so the hook does nothing.
            uint networkId = 0;
            if (enemy != null)
            {
                if (Networking.Steam.SteamNetworkManager.Mode == Networking.Steam.SteamNetworkMode.Client)
                    Managers.MatchContext.Current?.RemoteEnemies.TryGetNetworkId(enemy, out networkId);
                else
                    networkId = enemy.id;
            }
            EnemyTargetTracker.Push(EnemyTargetTracker.GetTarget(networkId));
            state = true;
        }

        internal static void Pop(ref bool state)
        {
            if (!state)
                return;

            EnemyTargetTracker.Pop();
            state = false;
        }

        internal static Exception Finalize(Exception exception, ref bool state)
        {
            Pop(ref state);
            return exception;
        }
    }

    // Single-shot attacks (Init)

    [HarmonyPatch(typeof(EnemyProjectileMud), "Init")]
    internal static class EnemyProjectileMudRetargetPatch
    {
        [HarmonyPrefix] private static void Prefix(EnemyProjectileMud __instance, out bool __state) => SpecialAttackRetargetBracket.Push(__instance.enemy, out __state);
        [HarmonyPostfix] private static void Postfix(ref bool __state) => SpecialAttackRetargetBracket.Pop(ref __state);
        [HarmonyFinalizer] private static Exception Finalizer(Exception __exception, ref bool __state) => SpecialAttackRetargetBracket.Finalize(__exception, ref __state);
    }

    [HarmonyPatch(typeof(EnemySpecialAttackCactusProjectile), "Init")]
    internal static class EnemySpecialAttackCactusProjectileRetargetPatch
    {
        [HarmonyPrefix] private static void Prefix(EnemySpecialAttackCactusProjectile __instance, out bool __state) => SpecialAttackRetargetBracket.Push(__instance.enemy, out __state);
        [HarmonyPostfix] private static void Postfix(ref bool __state) => SpecialAttackRetargetBracket.Pop(ref __state);
        [HarmonyFinalizer] private static Exception Finalizer(Exception __exception, ref bool __state) => SpecialAttackRetargetBracket.Finalize(__exception, ref __state);
    }

    [HarmonyPatch(typeof(EnemySpecialAttackPrefabSingle), "Init")]
    internal static class EnemySpecialAttackPrefabSingleRetargetPatch
    {
        [HarmonyPrefix] private static void Prefix(EnemySpecialAttackPrefabSingle __instance, out bool __state) => SpecialAttackRetargetBracket.Push(__instance.enemy, out __state);
        [HarmonyPostfix] private static void Postfix(ref bool __state) => SpecialAttackRetargetBracket.Pop(ref __state);
        [HarmonyFinalizer] private static Exception Finalizer(Exception __exception, ref bool __state) => SpecialAttackRetargetBracket.Finalize(__exception, ref __state);
    }

    // Coroutine attacks (MoveNext)

    [HarmonyPatch(typeof(EnemySpecialAttackFollowing._DoAttack_d__5), "MoveNext")]
    internal static class EnemySpecialAttackFollowingRetargetPatch
    {
        [HarmonyPrefix]
        private static void Prefix(EnemySpecialAttackFollowing._DoAttack_d__5 __instance, out bool __state)
            => SpecialAttackRetargetBracket.Push(__instance.__4__this?.enemy, out __state);

        [HarmonyPostfix] private static void Postfix(ref bool __state) => SpecialAttackRetargetBracket.Pop(ref __state);
        [HarmonyFinalizer] private static Exception Finalizer(Exception __exception, ref bool __state) => SpecialAttackRetargetBracket.Finalize(__exception, ref __state);
    }

    [HarmonyPatch(typeof(EnemySpecialAttackHitscanMultiple._DoAttack_d__7), "MoveNext")]
    internal static class EnemySpecialAttackHitscanMultipleRetargetPatch
    {
        [HarmonyPrefix]
        private static void Prefix(EnemySpecialAttackHitscanMultiple._DoAttack_d__7 __instance, out bool __state)
            => SpecialAttackRetargetBracket.Push(__instance.__4__this?.enemy, out __state);

        [HarmonyPostfix] private static void Postfix(ref bool __state) => SpecialAttackRetargetBracket.Pop(ref __state);
        [HarmonyFinalizer] private static Exception Finalizer(Exception __exception, ref bool __state) => SpecialAttackRetargetBracket.Finalize(__exception, ref __state);
    }

    [HarmonyPatch(typeof(EnemySpecialAttackManyRandom._DoAttack_d__8), "MoveNext")]
    internal static class EnemySpecialAttackManyRandomRetargetPatch
    {
        [HarmonyPrefix]
        private static void Prefix(EnemySpecialAttackManyRandom._DoAttack_d__8 __instance, out bool __state)
            => SpecialAttackRetargetBracket.Push(__instance.__4__this?.enemy, out __state);

        [HarmonyPostfix] private static void Postfix(ref bool __state) => SpecialAttackRetargetBracket.Pop(ref __state);
        [HarmonyFinalizer] private static Exception Finalizer(Exception __exception, ref bool __state) => SpecialAttackRetargetBracket.Finalize(__exception, ref __state);
    }

    [HarmonyPatch(typeof(EnemySpecialAttackPrefabMulti._DoAttack_d__7), "MoveNext")]
    internal static class EnemySpecialAttackPrefabMultiRetargetPatch
    {
        [HarmonyPrefix]
        private static void Prefix(EnemySpecialAttackPrefabMulti._DoAttack_d__7 __instance, out bool __state)
            => SpecialAttackRetargetBracket.Push(__instance.__4__this?.enemy, out __state);

        [HarmonyPostfix] private static void Postfix(ref bool __state) => SpecialAttackRetargetBracket.Pop(ref __state);
        [HarmonyFinalizer] private static Exception Finalizer(Exception __exception, ref bool __state) => SpecialAttackRetargetBracket.Finalize(__exception, ref __state);
    }

    // Attacks that track every tick (FixedUpdate)

    [HarmonyPatch(typeof(EnemySpecialAttackTargetLaser), "FixedUpdate")]
    internal static class EnemySpecialAttackTargetLaserRetargetPatch
    {
        [HarmonyPrefix] private static void Prefix(EnemySpecialAttackTargetLaser __instance, out bool __state) => SpecialAttackRetargetBracket.Push(__instance.enemy, out __state);
        [HarmonyPostfix] private static void Postfix(ref bool __state) => SpecialAttackRetargetBracket.Pop(ref __state);
        [HarmonyFinalizer] private static Exception Finalizer(Exception __exception, ref bool __state) => SpecialAttackRetargetBracket.Finalize(__exception, ref __state);
    }
}

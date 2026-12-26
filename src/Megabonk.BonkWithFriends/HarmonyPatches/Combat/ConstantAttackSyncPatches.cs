using Megabonk.BonkWithFriends.Steam;
using HarmonyLib;
using Assets.Scripts.Game.Combat.ConstantAttacks;
using Megabonk.BonkWithFriends.Managers.Combat;
using Megabonk.BonkWithFriends.Managers.Player;
using Megabonk.BonkWithFriends.Networking.Steam;
using Steamworks;
using System.Collections.Generic;
using System.Reflection;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Combat
{
    [HarmonyPatch]
    public static class ConstantAttackSyncPatches
    {
        // Runs constant-attack ticks in the owner's context, so beam origin, breath position and
        // aim come from the remote avatar instead of the local player.
        [HarmonyPatch]
        public static class ConstantAttackUpdate_RemoteOwner_Patch
        {
            static IEnumerable<MethodBase> TargetMethods()
            {
                yield return AccessTools.Method(typeof(LaserBeamAttack), "Update");
                yield return AccessTools.Method(typeof(LaserBeamAttack), "FixedUpdate");
                yield return AccessTools.Method(typeof(ProjectileDragonsBreath), "Update");
                yield return AccessTools.Method(typeof(ProjectileDragonsBreath), "FixedUpdate");
            }

            [HarmonyPrefix]
            public static void Prefix(ConstantAttack __instance, out bool __state)
            {
                __state = false;

                if (!TryGetRemoteOwner(__instance, out ulong ownerId))
                    return;

                RemotePlayerContext.PushUnscoped(ownerId);
                __state = true;
            }

            [HarmonyPostfix]
            public static void Postfix(ref bool __state)
            {
                if (!__state)
                    return;

                RemotePlayerContext.Pop();
                __state = false;
            }

            [HarmonyFinalizer]
            public static System.Exception Finalizer(System.Exception __exception, ref bool __state)
            {
                if (__state)
                {
                    RemotePlayerContext.Pop();
                    __state = false;
                }

                return __exception;
            }
        }

        // Only the owner's attack does damage. Their hits already reach everyone through
        // EnemyDamagedMessage, so a local hit from our copy would double it and broadcast again.
        [HarmonyPatch]
        public static class ConstantAttackHitEnemy_RemoteSkip_Patch
        {
            static IEnumerable<MethodBase> TargetMethods()
            {
                yield return AccessTools.Method(typeof(LaserBeamAttack), "HitEnemy");
                yield return AccessTools.Method(typeof(ProjectileDragonsBreath), "HitEnemy");
            }

            [HarmonyPrefix]
            public static bool Prefix(ConstantAttack __instance)
            {
                return !TryGetRemoteOwner(__instance, out _);
            }
        }

        private static bool TryGetRemoteOwner(ConstantAttack attack, out ulong ownerId)
        {
            ownerId = 0;

            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return false;

            if (attack == null)
                return false;

            ulong localId = LocalSteamIdentity.UserId.m_SteamID;
            if (WeaponOwnerRegistry.TryGetWeaponOwner(attack.weaponBase, out ownerId) && ownerId != 0)
                return ownerId != localId;

            // A copied constant attack sits under its remote avatar. Use that parent even if the
            // weapon owner is missing or wrong, otherwise the copy falls back to MyPlayer.Instance
            // and hits as us.
            var player = attack.GetComponentInParent<MonoBehaviours.Player.NetworkedPlayer>();
            if (player == null || player.IsLocalPlayer || player.SteamId == 0
                || player.SteamId == localId)
                return false;

            ownerId = player.SteamId;
            return true;
        }
    }
}

using Megabonk.BonkWithFriends.Steam;
using HarmonyLib;
using Assets.Scripts.Actors.Player;
using Assets.Scripts.Inventory__Items__Pickups.Weapons.Projectiles;
using Assets.Scripts.Inventory__Items__Pickups.Weapons;
using Megabonk.BonkWithFriends.Managers.Combat;
using Megabonk.BonkWithFriends.Managers.Player;
using Megabonk.BonkWithFriends.Networking.Steam;
using Steamworks;
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Combat
{
    [HarmonyPatch]
    public static class ProjectileSyncPatches
    {
        // Before vanilla TryInit runs on a remote projectile, make local-player transform reads use
        // the remote owner and place it at their anchor.
        [HarmonyPatch]
        public static class ProjectileTryInit_RemoteOwner_Patch
        {
            static IEnumerable<MethodBase> TargetMethods()
            {
                foreach (var type in CandidateProjectileTypes())
                {
                    var method = AccessTools.Method(type, "TryInit");
                    if (method != null)
                        yield return method;
                }
            }

            [HarmonyPrefix]
            public static void Prefix(ProjectileBase __instance)
            {
                if (!TryGetRemoteProjectileOwner(__instance, out ulong ownerId))
                    return;

                if (!TryGetRemotePlayerPose(ownerId, out var position, out var rotation))
                    return;

                var transform = __instance.transform;
                if (transform == null)
                    return;

                transform.position = position;
                transform.rotation = rotation;
            }
        }

        // The transform redirects are in TransformRemotePlayerContextDetours (raw native detours).

        // Pushes the owner's RemotePlayerContext around projectile updates and mine explosions.
        [HarmonyPatch]
        public static class ProjectileUpdate_Unified_Patch
        {
            static IEnumerable<MethodBase> TargetMethods()
            {
                yield return AccessTools.Method(typeof(ProjectileMelee), "MyUpdate");
                yield return AccessTools.Method(typeof(ProjectileCringeSword), "MyUpdate");
                yield return AccessTools.Method(typeof(ProjectileHeroSword), "MyUpdate");
                yield return AccessTools.Method(typeof(ProjectileScythe), "MyUpdate");
                yield return AccessTools.Method(typeof(ProjectileDexecutioner), "MyUpdate");

                yield return AccessTools.Method(typeof(ProjectileBanana), "MyFixedUpdate");
                yield return AccessTools.Method(typeof(ProjectileCringeSword), "MyFixedUpdate");
                yield return AccessTools.Method(typeof(ProjectileHeroSword), "MyFixedUpdate");
                yield return AccessTools.Method(typeof(ProjectileMines), "Explode");
            }

            [HarmonyPrefix]
            public static bool Prefix(ProjectileBase __instance, out bool __state)
            {
                __state = false;

                if (!WeaponOwnerRegistry.TryGetProjectileOwner(__instance, out ulong playerId))
                    return true;

                if (playerId == LocalSteamIdentity.UserId.m_SteamID)
                    return true;

                var remotePlayer = Managers.MatchContext.Current?.RemotePlayers.GetPlayer(new CSteamID(playerId));
                if (!remotePlayer)
                {
                    UnityEngine.Object.Destroy(__instance.gameObject);
                    WeaponOwnerRegistry.UnregisterProjectile(__instance);
                    return false;
                }

                RemotePlayerContext.PushUnscoped(playerId);
                __state = true;
                return true;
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
            public static Exception Finalizer(Exception __exception, ref bool __state)
            {
                if (__state)
                {
                    RemotePlayerContext.Pop();
                    __state = false;
                }

                return __exception;
            }
        }

        [HarmonyPatch(typeof(ProjectileDexecutioner), nameof(ProjectileDexecutioner.CheckZone))]
        public static class DexecutionerOwnerDamage_Patch
        {
            [HarmonyPrefix]
            public static bool Prefix(ProjectileDexecutioner __instance, WeaponBase __0)
            {
                if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                    return true;

                ulong localId = LocalSteamIdentity.UserId.m_SteamID;
                if (!WeaponOwnerRegistry.TryGetProjectileOwner(__instance, out ulong ownerId)
                    && !WeaponOwnerRegistry.TryGetWeaponOwner(__0, out ownerId)
                    && !RemotePlayerContext.TryGetCurrent(out ownerId))
                    ownerId = localId;

                // Copies keep animating and following, but never do the hit query, execution rolls
                // or damage. The owner's machine does that.
                if (ownerId != localId)
                    return false;

                // The execution branch uses dcExecute directly and skips
                // WeaponUtility.GetDamageContainer, where we normally stamp the owner (IDA).
                WeaponOwnerRegistry.RegisterDamageContainer(__instance.dcExecute, ownerId);
                return true;
            }
        }

        // RemoteCombatState.SpawnProjectile pushes RemotePlayerContext before projectile.Set(), so
        // the patches above see the owner during init.

        private static IEnumerable<Type> CandidateProjectileTypes()
        {
            yield return typeof(ProjectileBase);
            yield return typeof(ProjectileAxe);
            yield return typeof(ProjectileBanana);
            yield return typeof(ProjectileBlackHole);
            yield return typeof(ProjectileCringeSword);
            yield return typeof(ProjectileDexecutioner);
            yield return typeof(ProjectileHeroSword);
            yield return typeof(ProjectileLightningBolt);
            yield return typeof(ProjectileMelee);
            yield return typeof(ProjectileMines);
            yield return typeof(ProjectileRocket);
            yield return typeof(ProjectileScythe);
            yield return typeof(ProjectileShotgun);
        }

        private static bool TryGetRemoteProjectileOwner(ProjectileBase projectile, out ulong ownerId)
        {
            ownerId = 0;

            if (projectile == null)
                return false;

            if (!RemotePlayerContext.TryGetCurrent(out ulong contextOwner))
                return false;

            if (!WeaponOwnerRegistry.TryGetProjectileOwner(projectile, out ownerId))
                return false;

            return ownerId == contextOwner;
        }

        private static bool TryGetRemotePlayerPose(ulong ownerId, out Vector3 position, out Quaternion rotation)
        {
            position = default;
            rotation = Quaternion.identity;

            var remotePlayer = Managers.MatchContext.Current?.RemotePlayers.GetPlayer(new CSteamID(ownerId));
            if (!remotePlayer)
                return false;

            var transform = remotePlayer.transform;
            if (!transform)
                return false;

            position = transform.position;
            rotation = transform.rotation;
            return true;
        }


    }
}

using Megabonk.BonkWithFriends.Steam;
using System;
using System.Collections.Generic;
using HarmonyLib;
using Assets.Scripts.Actors;
using Assets.Scripts.Actors.Enemies;
using Assets.Scripts.Actors.Player;
using Assets.Scripts.Inventory__Items__Pickups.Weapons;
using Assets.Scripts.Inventory__Items__Pickups.Weapons.Attacks;
using Assets.Scripts.Inventory__Items__Pickups.Weapons.Projectiles;
using Assets.Scripts.Menu.Shop;
using Assets.Scripts.Objects.Pooling;
using Megabonk.BonkWithFriends.Managers.Combat;
using Megabonk.BonkWithFriends.Managers.Player;
using Megabonk.BonkWithFriends.HarmonyPatches.Player;
using Megabonk.BonkWithFriends.Networking.Steam;
using Steamworks;
using UnityEngine;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Combat
{
    [HarmonyPatch]
    public static class WeaponSyncPatches
    {
        private static uint _nextProjectileId = 1;

        // The entries keep the wrapper alive.
        private static readonly Dictionary<IntPtr, (WeaponAttack Attack, uint Id)> _localAttackIds = new();

        private static readonly Dictionary<IntPtr, (WeaponAttack Attack, int Index)> _projectileIndices = new();

        // Limits the untracked-projectile warning, some weapons fire every frame.
        private static long _nextUntrackedWarnTick;

        private static void WarnUntrackedProjectile(WeaponAttack attack)
        {
            var now = Environment.TickCount64;
            if (now < _nextUntrackedWarnTick)
                return;
            _nextUntrackedWarnTick = now + 5000;

            string weapon = "unknown";
            var weaponData = attack?.weaponBase?.weaponData;
            if (weaponData != null)
                weapon = weaponData.eWeapon.ToString();

            ModLogger.Warning($"[{nameof(WeaponSyncPatches)}] Projectile spawned without prefix tracking (weapon: {weapon}) — it will not be replicated to remote players.");
        }

        // PhysicsTick keeps firing weapons after a death you can be revived from.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(WeaponInventory), nameof(WeaponInventory.Tick))]
        private static bool WeaponInventory_Tick_Prefix(WeaponInventory __instance)
        {
            if (!PlayerHealthPatches.IsLocalPlayerDeadForCombat())
                return true;

            var localInventory = Managers.MatchContext.Current?.LocalPlayer?
                .GetPlayerInventory()?.weaponInventory;
            return localInventory == null || __instance.Pointer != localInventory.Pointer;
        }

        // Items and effects can call this directly without going through WeaponInventory.Tick.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(WeaponUtility), nameof(WeaponUtility.WeaponAttack))]
        private static bool WeaponUtility_WeaponAttack_Prefix(WeaponBase weapon)
        {
            if (!PlayerHealthPatches.IsLocalPlayerDeadForCombat())
                return true;

            return WeaponOwnerRegistry.TryGetWeaponOwner(weapon, out ulong ownerId)
                && ownerId != LocalSteamIdentity.UserId.m_SteamID;
        }

        // Stops a burst when the player dies, so its pooled attack is returned.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(WeaponAttack), nameof(WeaponAttack.FixedUpdateAttack))]
        private static bool FixedUpdateAttack_Prefix(WeaponAttack __instance)
        {
            if (!PlayerHealthPatches.IsLocalPlayerDeadForCombat() || !IsLocalPlayerAttack(__instance))
                return true;

            if (__instance.isAttacking)
                __instance.StopAttackNoCoroutine();

            IntPtr attackPointer = __instance.Pointer;
            _projectileIndices.Remove(attackPointer);
            _localAttackIds.Remove(attackPointer);
            return false;
        }

        #region Local Projectile Index Tracking

        [HarmonyPrefix]
        [HarmonyPatch(typeof(WeaponAttack), nameof(WeaponAttack.SpawnProjectile))]
        private static void SpawnProjectile_Prefix(WeaponAttack __instance, int projectileIndex)
        {
            if (!ShouldSynchronize()) return;
            if (!IsLocalPlayerAttack(__instance)) return;

            _projectileIndices[__instance.Pointer] = (__instance, projectileIndex);
        }

        #endregion

        #region Local Player Attack Detection

        [HarmonyPostfix]
        [HarmonyPatch(typeof(WeaponAttack), nameof(WeaponAttack.SuccessfullySpawnedProjectile))]
        private static void SuccessfullySpawnedProjectile_Postfix(
            WeaponAttack __instance,
            ProjectileBase projectile)
        {
            if (!ShouldSynchronize()) return;
            if (!IsLocalPlayerAttack(__instance)) return;
            if (projectile == null) return;

            IntPtr attackPointer = __instance.Pointer;
            if (!_projectileIndices.TryGetValue(attackPointer, out var indexEntry))
            {
                // The prefix never saw this attack, so teammates won't see it.
                WarnUntrackedProjectile(__instance);
                return;
            }

            int projectileIndex = indexEntry.Index;

            try
            {
                uint projectileId = _nextProjectileId++;

                ulong localSteamId = LocalSteamIdentity.UserId.m_SteamID;
                WeaponOwnerRegistry.RegisterProjectile(projectile, localSteamId);
                WeaponOwnerRegistry.RegisterProjectileId(projectileId, projectile);

                uint attackId;

                if (projectileIndex == 0)
                {
                    attackId = Managers.MatchContext.Current?.LocalPlayer.SendAttackStarted(
                        __instance.weaponBase,
                        projectile.transform.position,
                        projectile.transform.rotation
                    ) ?? 0;
                    _localAttackIds[attackPointer] = (__instance, attackId);
                }
                else if (_localAttackIds.TryGetValue(attackPointer, out var attackEntry))
                {
                    attackId = attackEntry.Id;
                }
                else
                {
                    return;
                }

                var position = projectile.transform.position;
                var rotation = projectile.transform.rotation;
                // The owner's full size (global * weapon, capped). The prefix returns 1.0 for
                // teammates.
                float size = WeaponUtility.GetAttackSizeMultiplier(__instance.weaponBase);

                Managers.MatchContext.Current?.LocalPlayer.SendProjectileSpawned(
                    attackId,
                    projectileId,
                    (int)__instance.weaponBase.weaponData.eWeapon,
                    projectileIndex,
                    position,
                    rotation,
                    size
                );

                if (IsLastProjectile(__instance, projectileIndex))
                {
                    _projectileIndices.Remove(attackPointer);
                    _localAttackIds.Remove(attackPointer);
                }
            }
            catch (Exception ex)
            {
                ModLogger.Warning($"[WeaponSync] SuccessfullySpawnedProjectile error: {ex}");
            }
        }

        #endregion

        #region Ownership Tracking

        [HarmonyPostfix]
        [HarmonyPatch(typeof(PoolManager), nameof(PoolManager.GetAttack))]
        private static void PoolManager_GetAttack_Postfix(ref WeaponAttack __result, WeaponBase weaponBase)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return;

            if (weaponBase == null || __result == null)
                return;

            if (WeaponOwnerRegistry.TryGetWeaponOwner(weaponBase, out ulong ownerId))
            {
                WeaponOwnerRegistry.RegisterAttack(__result, ownerId);
            }
        }

        #endregion

        #region Remote Attack Stats

        // 1.0 for teammates' weapons, the message already has their size.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(WeaponUtility), nameof(WeaponUtility.GetAttackSizeMultiplier))]
        private static bool GetAttackSizeMultiplier_Prefix(WeaponBase weaponBase, ref float __result)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return true;

            ulong localSteamId = LocalSteamIdentity.UserId.m_SteamID;
            if (WeaponOwnerRegistry.TryGetWeaponOwner(weaponBase, out ulong ownerId) &&
                ownerId != localSteamId)
            {
                __result = 1.0f;
                return false;
            }

            return true;
        }

        // Teammates' copies use the owner's count. Vanilla would add our Projectiles stat. Hot
        // path.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(WeaponUtility), nameof(WeaponUtility.GetAttackQuantity))]
        private static bool GetAttackQuantity_Prefix(WeaponBase weaponBase, ref int __result)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None || weaponBase is null)
                return true;

            if (!RemoteAttackQuantities.TryGet(weaponBase.Pointer, out int quantity))
                return true;

            __result = quantity;
            return false;
        }

        #endregion

        #region Damage Attribution (ownerId stamping)

        // Teammates' weapon copies hit enemies here too, but those hits get dropped later anyway.
        // Skip vanilla's damage calculation (IDA 0x180434A50: weapon stats, crit roll, the local
        // player's ItemInventory.PreAttack) and return zero damage stamped with the owner.
        //
        // Safe because ProjectileBase.HitEnemy only passes the container on. Pierce, bounce and
        // despawn never read it.
        internal static bool GetDamageContainer_Weapon_Prefix(WeaponBase weaponBase, ref DamageContainer __result, out ulong __state)
        {
            ulong localId = LocalSteamIdentity.UserId.m_SteamID;
            // Unregistered weapons are ours.
            if (!WeaponOwnerRegistry.TryGetWeaponOwner(weaponBase, out __state))
                __state = localId;

            if (SteamNetworkManager.Mode == SteamNetworkMode.None || __state == localId)
                return true;

            __result = WeaponOwnerRegistry.GetTeammateDamageContainer(__state);
            return false;
        }

        // Stamps the owner found by the prefix. Kill, money and stat credit all depend on it.
        // Always stamp, or a reused container keeps its old owner.
        internal static void GetDamageContainer_Weapon_Postfix(DamageContainer __result, ulong __state, bool __runOriginal)
        {
            // GetTeammateDamageContainer already stamped it.
            if (!__runOriginal || SteamNetworkManager.Mode == SteamNetworkMode.None || __result == null)
                return;

            WeaponOwnerRegistry.RegisterDamageContainer(__result, __state);
        }

        // The overload without a weapon is only used for local damage (items, effects).
        internal static void GetDamageContainer_Recycle_Postfix(DamageContainer __result)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return;

            if (__result == null)
                return;

            WeaponOwnerRegistry.RegisterDamageContainer(__result, LocalSteamIdentity.UserId.m_SteamID);
        }

        // LightningStrike isn't replayed. Its damage syncs, only the bounce effect is missing.

        #endregion

        #region Helper Methods

        private static bool IsLocalPlayerAttack(WeaponAttack attack)
        {
            if (attack == null) return false;

            // A pooled attack can still point at MyPlayer, so check the registered owner first.
            if (WeaponOwnerRegistry.TryGetWeaponOwner(attack.weaponBase, out ulong ownerId))
                return ownerId == LocalSteamIdentity.UserId.m_SteamID;

            bool isMyWeapon = Managers.MatchContext.Current?.LocalPlayer.GetPlayerInventory()
                ?.weaponInventory.weapons.ContainsValue(attack.weaponBase) ?? false;

            bool isMyPlayer = MyPlayer.Instance != null && attack.player == MyPlayer.Instance;

            return isMyWeapon || isMyPlayer;
        }

        private static bool ShouldSynchronize()
        {
            return SteamNetworkLobbyManager.State == SteamNetworkLobbyState.Joined;
        }

        private static bool IsLastProjectile(WeaponAttack attack, int projectileIndex)
        {
            // Same count we sent in WeaponAttackStarted.
            int totalProjectiles = attack?.weaponBase != null
                ? WeaponUtility.GetAttackQuantity(attack.weaponBase)
                : 1;
            return projectileIndex >= totalProjectiles - 1;
        }


        #endregion

        #region Cleanup

        public static void OnLeaveLobby()
        {
            _localAttackIds.Clear();
            _projectileIndices.Clear();
            _nextProjectileId = 1;

            WeaponOwnerRegistry.Clear();
            RemoteAttackQuantities.Clear();
            RemotePlayerContext.Clear();

            ModLogger.Msg("[WeaponSync] Cleaned up attack tracking");
        }

        #endregion
    }
}

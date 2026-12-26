using System;
using System.Collections.Generic;
using Assets.Scripts.Inventory__Items__Pickups.Weapons;
using Assets.Scripts.Inventory__Items__Pickups.Weapons.Attacks;
using Assets.Scripts.Inventory__Items__Pickups.Weapons.Projectiles;
using Assets.Scripts.Objects.Pooling;
using Assets.Scripts.Utility;
using Megabonk.BonkWithFriends.Managers.Combat;
using Megabonk.BonkWithFriends.Managers.Player;
using UnityEngine;

namespace Megabonk.BonkWithFriends.MonoBehaviours.Player
{
    [RegisterTypeInIl2Cpp]
    public class RemoteCombatState : MonoBehaviour
    {
        // Il2CppInterop needs this public IntPtr constructor.
        public RemoteCombatState(IntPtr ptr) : base(ptr) { }
        public RemoteCombatState()
            : base(Il2CppInterop.Runtime.Injection.ClassInjector.DerivedConstructorPointer<RemoteCombatState>())
            => Il2CppInterop.Runtime.Injection.ClassInjector.DerivedConstructorBody(this);

        public ulong SteamId { get; private set; }

        // Also used for the visual model.
        public PlayerInventory Inventory { get; set; }

        // Our copies of their weapons, reused for every attack.
        private readonly Dictionary<EWeapon, WeaponBase> _weapons = new();

        private struct PendingAttack
        {
            public WeaponAttack Attack;
            public int ProjectileCount;

            // When to end the attack no matter what, in MyTime.time.
            public float Deadline;
        }

        private readonly Dictionary<uint, PendingAttack> _activeAttacks = new();

        // In case the last projectile never arrives. Uses MyTime, so pausing doesn't count.
        private const float PendingAttackTimeoutSeconds = 5f;

        private float _nextStaleSweepTime;
        private readonly List<uint> _staleAttackIds = new();

        private readonly object _lock = new();

        public void Initialize(ulong steamId, PlayerInventory inventory)
        {
            SteamId = steamId;
            Inventory = inventory;
        }

        // Our copy if there is one, then the weapon from their inventory, then a new one. Always
        // registered as theirs.
        public WeaponBase GetOrCreateWeapon(WeaponData weaponData)
        {
            if (weaponData == null)
                throw new ArgumentNullException(nameof(weaponData));

            lock (_lock)
            {
                if (_weapons.TryGetValue(weaponData.eWeapon, out var existing))
                    return existing;

                WeaponBase weapon = null;

                // The inventory weapon has the real upgrades and stats.
                var weaponInv = Inventory?.weaponInventory;
                if (weaponInv?.weapons != null)
                {
                    try
                    {
                        if (weaponInv.weapons.ContainsKey(weaponData.eWeapon))
                            weapon = weaponInv.weapons[weaponData.eWeapon];
                    }
                    catch
                    {
                        // The Il2Cpp dictionary can throw, just continue.
                    }
                }

                if (weapon == null)
                {
                    // So the weapon passive created in the constructor counts as theirs.
                    using (RemotePlayerContext.Push(SteamId))
                    {
                        weapon = new WeaponBase(weaponData);
                    }

                    // Add it to the inventory, so everything uses the same one.
                    weaponInv?.weapons?.Add(weaponData.eWeapon, weapon);
                }

                _weapons[weaponData.eWeapon] = weapon;

                WeaponOwnerRegistry.RegisterWeapon(weapon, SteamId);

                return weapon;
            }
        }

        public bool TryGetWeapon(EWeapon eWeapon, out WeaponBase weapon)
        {
            lock (_lock)
            {
                return _weapons.TryGetValue(eWeapon, out weapon);
            }
        }

        // Sets up the attack. SpawnProjectile adds the projectiles as they arrive.
        public void StartAttack(
            uint attackId,
            int weaponType,
            int projectileCount,
            float burstInterval,
            float projectileSize,
            Vector3 position,
            Quaternion rotation)
        {
            lock (_lock)
            {
                // Already have it, don't take a second one from the pool.
                if (_activeAttacks.ContainsKey(attackId))
                    return;
            }

            if (PoolManager.Instance == null)
            {
                ModLogger.Error("[RemoteCombatState] PoolManager not available");
                return;
            }

            if (AlwaysManager.Instance?.dataManager == null)
            {
                ModLogger.Error("[RemoteCombatState] DataManager not available");
                return;
            }

            var weaponData = AlwaysManager.Instance.dataManager.GetWeapon((EWeapon)weaponType);
            if (weaponData == null)
            {
                ModLogger.Error($"[RemoteCombatState] Unknown weapon type: {weaponType}");
                return;
            }

            var weaponBase = GetOrCreateWeapon(weaponData);
            if (weaponBase == null)
            {
                ModLogger.Warning($"[RemoteCombatState] Failed to get/create mirrored weapon {weaponType}");
                return;
            }

            RemoteAttackQuantities.Set(weaponBase, projectileCount);

            var attack = PoolManager.Instance.GetAttack(weaponBase);
            if (attack == null)
            {
                ModLogger.Warning($"[RemoteCombatState] Failed to get attack for {weaponType}");
                return;
            }

            attack.weaponBase = weaponBase;
            attack.attackDone = false;
            attack.transform.SetPositionAndRotation(position, rotation);

            if (attack.muzzle != null)
            {
                attack.muzzle.Set(projectileCount, burstInterval);
            }

            lock (_lock)
            {
                _activeAttacks[attackId] = new PendingAttack
                {
                    Attack = attack,
                    ProjectileCount = Math.Max(1, projectileCount),
                    Deadline = MyTime.time + PendingAttackTimeoutSeconds
                };
            }

            SweepStaleAttacks();

            ModLogger.Msg($"[RemoteCombatState] Attack initialized: {weaponType} x{projectileCount}, AttackId={attackId}");
        }

        public ProjectileBase SpawnProjectile(
            uint attackId,
            WeaponBase weapon,
            int projectileIndex,
            Vector3 position,
            Quaternion rotation,
            float size,
            uint projectileId)
        {
            var poolManager = PoolManager.Instance;
            if (poolManager == null) return null;

            WeaponAttack attack;
            lock (_lock)
            {
                attack = _activeAttacks.TryGetValue(attackId, out var pending) ? pending.Attack : null;
            }

            if (attack == null)
            {
                ModLogger.Warning($"[RemoteCombatState] No active attack for AttackId={attackId}; initializing fallback attack.");

                attack = poolManager.GetAttack(weapon);
                if (attack == null)
                {
                    ModLogger.Warning($"[RemoteCombatState] Failed to get fallback attack for AttackId={attackId}");
                    return null;
                }

                attack.weaponBase = weapon;
                attack.attackDone = false;
                attack.transform.SetPositionAndRotation(position, rotation);

                lock (_lock)
                {
                    _activeAttacks[attackId] = new PendingAttack
                    {
                        Attack = attack,
                        ProjectileCount = Math.Max(1, projectileIndex + 1),
                        Deadline = MyTime.time + PendingAttackTimeoutSeconds
                    };
                }

                SweepStaleAttacks();
            }

            ProjectileBase projectile;
            try
            {
                projectile = poolManager.GetProjectile(attack);
            }
            catch (Exception ex)
            {
                ModLogger.Warning($"[RemoteCombatState] GetProjectile failed for AttackId={attackId}.", ex);
                return null;
            }

            if (projectile == null)
            {
                ModLogger.Warning("[RemoteCombatState] GetProjectile returned null");
                return null;
            }

            var go = projectile.gameObject;
            if (go == null) return null;

            go.SetActive(true);
            var transform = projectile.transform;

            if (attack.prefabProjectile?.transform != null)
            {
                transform.localScale = attack.prefabProjectile.transform.localScale * size;
            }

            transform.position = position;
            transform.rotation = rotation;

            WeaponOwnerRegistry.RegisterProjectile(projectile, SteamId);
            WeaponOwnerRegistry.RegisterProjectileId(projectileId, projectile);

            using (RemotePlayerContext.Push(SteamId))
            {
                projectile.Set(weapon, attack, projectileIndex);
            }

            HarmonyPatches.Combat.RemoteProjectileVisualPatches.Register(projectile, projectileId);

            try
            {
                attack.A_SpawnedProjectile?.Invoke();
            }
            catch (Exception ex)
            {
                ModLogger.Warning($"[RemoteCombatState] A_SpawnedProjectile callback error.", ex);
            }

            if (IsLastProjectile(attackId, projectileIndex))
            {
                WeaponAttack finished = null;
                lock (_lock)
                {
                    if (_activeAttacks.TryGetValue(attackId, out var pending))
                    {
                        finished = pending.Attack;
                        _activeAttacks.Remove(attackId);
                    }
                }

                RetireAttack(finished);
            }

            return projectile;
        }

        public void ClearState()
        {
            List<WeaponAttack> pendingAttacks = null;

            lock (_lock)
            {
                foreach (var weapon in _weapons.Values)
                {
                    WeaponOwnerRegistry.UnregisterWeapon(weapon);
                }
                _weapons.Clear();

                if (_activeAttacks.Count > 0)
                {
                    pendingAttacks = new List<WeaponAttack>(_activeAttacks.Count);
                    foreach (var pending in _activeAttacks.Values)
                        pendingAttacks.Add(pending.Attack);

                    _activeAttacks.Clear();
                }
            }

            // An attack that's never marked done never goes back to the pool.
            if (pendingAttacks != null)
            {
                foreach (var attack in pendingAttacks)
                    RetireAttack(attack);
            }
        }

        private bool IsLastProjectile(uint attackId, int projectileIndex)
        {
            int totalProjectiles;
            lock (_lock)
            {
                totalProjectiles = _activeAttacks.TryGetValue(attackId, out var pending)
                    ? pending.ProjectileCount
                    : 1;
            }

            return projectileIndex >= totalProjectiles - 1;
        }

        // Gives the attack back to its pool. The pool has a limit, so losing them would stop our
        // own weapon from firing. Sets attackDone and expirationTime like StartAttack would, since
        // we skip that.
        private static void RetireAttack(WeaponAttack attack)
        {
            if (attack == null) return;

            try
            {
                // Do this before reading stats, which may already be gone.
                float now = MyTime.time;
                attack.attackDone = true;
                attack.expirationTime = now + 0.5f;
                try
                {
                    if (attack.weaponBase != null)
                        attack.expirationTime = now + WeaponUtility.GetDuration(attack.weaponBase) + 0.5f;
                }
                catch (Exception ex)
                {
                    ModLogger.Warning("[RemoteCombatState] Attack retired with 0.5s fallback grace; duration stats were unavailable.", ex);
                }
            }
            catch (Exception ex)
            {
                ModLogger.Warning("[RemoteCombatState] Failed to mark attack retired; its native instance may have been destroyed.", ex);
            }
        }

        // Ends attacks whose last projectile never came. Runs when messages arrive, not in Update.
        private void SweepStaleAttacks()
        {
            float now = MyTime.time;
            if (now < _nextStaleSweepTime) return;
            _nextStaleSweepTime = now + 1f;

            List<WeaponAttack> expired = null;

            lock (_lock)
            {
                if (_activeAttacks.Count == 0) return;

                _staleAttackIds.Clear();
                foreach (var kv in _activeAttacks)
                {
                    if (now >= kv.Value.Deadline)
                        _staleAttackIds.Add(kv.Key);
                }

                if (_staleAttackIds.Count > 0)
                {
                    expired = new List<WeaponAttack>(_staleAttackIds.Count);
                    foreach (uint attackId in _staleAttackIds)
                    {
                        if (_activeAttacks.TryGetValue(attackId, out var pending))
                            expired.Add(pending.Attack);

                        _activeAttacks.Remove(attackId);
                    }
                }
                _staleAttackIds.Clear();
            }

            if (expired == null) return;

            foreach (var attack in expired)
                RetireAttack(attack);

            ModLogger.Msg($"[RemoteCombatState] Retired {expired.Count} stale attack(s) whose last projectile never arrived.");
        }

        void OnDestroy()
        {
            ClearState();
        }
    }
}

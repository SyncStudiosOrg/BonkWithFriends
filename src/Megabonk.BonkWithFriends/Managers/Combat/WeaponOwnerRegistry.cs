using System;
using System.Collections.Generic;
using Assets.Scripts.Actors;
using Assets.Scripts.Inventory__Items__Pickups.Weapons;
using Assets.Scripts.Inventory__Items__Pickups.Weapons.Attacks;
using Assets.Scripts.Inventory__Items__Pickups.Weapons.Projectiles;

namespace Megabonk.BonkWithFriends.Managers.Combat
{
    // Which player owns each weapon, projectile, attack and damage container. Also maps projectile
    // ids to projectiles. Thread-safe.
    public static class WeaponOwnerRegistry
    {
        // Keyed by native pointer because GetHashCode calls into IL2CPP and this runs per hit. Each
        // entry keeps its wrapper alive so the address can't be reused.
        private struct OwnerEntry<T>
        {
            public T Target;
            public ulong SteamId;
        }

        private static readonly Dictionary<IntPtr, OwnerEntry<WeaponBase>> _weaponOwners = new();
        private static readonly Dictionary<IntPtr, OwnerEntry<WeaponAttack>> _attackOwners = new();
        private static readonly Dictionary<IntPtr, OwnerEntry<ProjectileBase>> _projectileOwners = new();
        private struct ProjectileRegistration
        {
            public ProjectileBase Projectile;
            public IntPtr ProjectilePointer;
            public uint? PreviousId;
            public uint? NextId;
        }

        private static readonly Dictionary<uint, ProjectileRegistration> _projectileById = new();
        // Ids are chained per projectile. There's usually just one, and this avoids allocating a
        // list for each.
        private static readonly Dictionary<IntPtr, uint> _firstProjectileId = new();
        // The game reuses DamageContainers, so the last stamp wins. Every GetDamageContainer call
        // stamps again, so an old owner never carries over.
        //
        // A stamp only has to last until its damage call is done. Hits from the network get a new
        // container each time, so the map is capped and the oldest stamps go first.
        private const int MaxDamageContainerOwners = 65536;
        private static readonly Dictionary<IntPtr, (ulong Owner, long Sequence)> _damageContainerOwners = new();
        private static readonly Queue<(IntPtr Key, long Sequence)> _damageContainerOrder = new();
        private static long _damageContainerSequence;
        private static readonly object _lock = new();

        private static uint _nextProjectileId = 1;

        #region Registration

        // `is null` skips Unity's == and still accepts destroyed objects, like UnregisterProjectile
        // needs.
        public static void RegisterWeapon(WeaponBase weapon, ulong steamId)
        {
            if (weapon is null) return;

            lock (_lock)
            {
                _weaponOwners[weapon.Pointer] = new OwnerEntry<WeaponBase> { Target = weapon, SteamId = steamId };
            }
        }

        public static void RegisterAttack(WeaponAttack attack, ulong steamId)
        {
            if (attack is null) return;

            lock (_lock)
            {
                _attackOwners[attack.Pointer] = new OwnerEntry<WeaponAttack> { Target = attack, SteamId = steamId };
            }
        }

        public static void RegisterProjectile(ProjectileBase projectile, ulong steamId)
        {
            if (projectile is null) return;

            lock (_lock)
            {
                _projectileOwners[projectile.Pointer] = new OwnerEntry<ProjectileBase> { Target = projectile, SteamId = steamId };
            }
        }

        public static uint RegisterProjectileWithId(ProjectileBase projectile, ulong steamId)
        {
            if (projectile is null) return 0;

            lock (_lock)
            {
                uint id = _nextProjectileId++;
                _projectileOwners[projectile.Pointer] = new OwnerEntry<ProjectileBase> { Target = projectile, SteamId = steamId };
                RegisterProjectileIdLocked(id, projectile);
                return id;
            }
        }

        public static void RegisterProjectileId(uint id, ProjectileBase projectile)
        {
            if (projectile is null) return;

            lock (_lock)
            {
                RegisterProjectileIdLocked(id, projectile);
            }
        }

        private static void RegisterProjectileIdLocked(uint id, ProjectileBase projectile)
        {
            if (_projectileById.TryGetValue(id, out var existing))
            {
                // The id was used before, so take it out of the old projectile's chain.
                if (existing.PreviousId is uint previousId)
                {
                    var previous = _projectileById[previousId];
                    previous.NextId = existing.NextId;
                    _projectileById[previousId] = previous;
                }
                else if (existing.NextId is uint nextHead)
                    _firstProjectileId[existing.ProjectilePointer] = nextHead;
                else
                    _firstProjectileId.Remove(existing.ProjectilePointer);

                if (existing.NextId is uint nextId)
                {
                    var next = _projectileById[nextId];
                    next.PreviousId = existing.PreviousId;
                    _projectileById[nextId] = next;
                }
            }

            IntPtr pointer = projectile.Pointer;
            var registration = new ProjectileRegistration { Projectile = projectile, ProjectilePointer = pointer };
            if (_firstProjectileId.TryGetValue(pointer, out uint headId))
            {
                var head = _projectileById[headId];
                head.PreviousId = id;
                _projectileById[headId] = head;
                registration.NextId = headId;
            }
            _projectileById[id] = registration;
            _firstProjectileId[pointer] = id;
        }

        private static void RemoveProjectileIdsLocked(IntPtr projectilePointer)
        {
            if (!_firstProjectileId.Remove(projectilePointer, out uint headId)) return;
            uint? id = headId;
            while (id is uint currentId)
            {
                var registration = _projectileById[currentId];
                _projectileById.Remove(currentId);
                id = registration.NextId;
            }
        }

        public static void RegisterDamageContainer(DamageContainer damageContainer, ulong steamId)
        {
            if (damageContainer == null) return;

            IntPtr pointer = damageContainer.Pointer;
            lock (_lock)
            {
                // Most hits reuse the same container, so update it in place. Everything is stamped
                // again right before use, so dropping one early does no harm.
                if (_damageContainerOwners.TryGetValue(pointer, out var existing))
                {
                    if (existing.Owner != steamId)
                        _damageContainerOwners[pointer] = (steamId, existing.Sequence);
                    return;
                }

                long sequence = ++_damageContainerSequence;
                _damageContainerOwners[pointer] = (steamId, sequence);
                _damageContainerOrder.Enqueue((pointer, sequence));

                while (_damageContainerOrder.Count > MaxDamageContainerOwners)
                {
                    var oldest = _damageContainerOrder.Dequeue();
                    // Only drop it if it wasn't stamped again since.
                    if (_damageContainerOwners.TryGetValue(oldest.Key, out var entry)
                        && entry.Sequence == oldest.Sequence)
                    {
                        _damageContainerOwners.Remove(oldest.Key);
                    }
                }
            }
        }

        public static void UnregisterWeapon(WeaponBase weapon)
        {
            if (weapon is null) return;

            lock (_lock)
            {
                _weaponOwners.Remove(weapon.Pointer);
            }
        }

        public static void UnregisterAttack(WeaponAttack attack)
        {
            if (attack is null) return;

            lock (_lock)
            {
                _attackOwners.Remove(attack.Pointer);
            }
        }

        public static void UnregisterProjectile(ProjectileBase projectile)
        {
            // A destroyed object can still be in here, so only check for real null.
            if (projectile is null) return;
            HarmonyPatches.Combat.RemoteProjectileVisualPatches.Unregister(projectile);

            lock (_lock)
            {
                IntPtr pointer = projectile.Pointer;
                _projectileOwners.Remove(pointer);

                RemoveProjectileIdsLocked(pointer);
            }
        }

        public static void RemoveOwner(ulong steamId)
        {
            if (steamId == 0) return;

            lock (_lock)
            {
                RemoveOwnerEntries(_weaponOwners, steamId);
                RemoveOwnerEntries(_attackOwners, steamId);
                RemoveDamageContainerOwners(steamId);

                var removedProjectiles = RemoveOwnerEntries(_projectileOwners, steamId);
                foreach (var removed in removedProjectiles)
                {
                    HarmonyPatches.Combat.RemoteProjectileVisualPatches.Unregister(removed.Value.Target);
                    RemoveProjectileIdsLocked(removed.Key);
                }
            }

            ModLogger.Msg($"[WeaponOwnerRegistry] Cleared ownership state for {steamId}.");
        }

        private static readonly List<IntPtr> _damageContainerRemovalScratch = new(64);

        private static void RemoveDamageContainerOwners(ulong steamId)
        {
            _damageContainerRemovalScratch.Clear();
            foreach (var kv in _damageContainerOwners)
            {
                if (kv.Value.Owner == steamId)
                    _damageContainerRemovalScratch.Add(kv.Key);
            }
            for (int i = 0; i < _damageContainerRemovalScratch.Count; i++)
                _damageContainerOwners.Remove(_damageContainerRemovalScratch[i]);
            _damageContainerRemovalScratch.Clear();

            // Take them out of the queue too, keeping the order.
            int count = _damageContainerOrder.Count;
            for (int i = 0; i < count; i++)
            {
                var entry = _damageContainerOrder.Dequeue();
                if (_damageContainerOwners.ContainsKey(entry.Key))
                    _damageContainerOrder.Enqueue(entry);
            }
        }

        private static List<KeyValuePair<IntPtr, OwnerEntry<T>>> RemoveOwnerEntries<T>(
            Dictionary<IntPtr, OwnerEntry<T>> owners, ulong steamId)
        {
            var removed = new List<KeyValuePair<IntPtr, OwnerEntry<T>>>();

            foreach (var kv in owners)
            {
                if (kv.Value.SteamId == steamId)
                    removed.Add(kv);
            }

            foreach (var kv in removed)
                owners.Remove(kv.Key);

            return removed;
        }

        #endregion

        #region Lookup

        public static bool TryGetWeaponOwner(WeaponBase weapon, out ulong steamId)
        {
            steamId = 0;
            if (weapon is null) return false;

            lock (_lock)
            {
                if (!_weaponOwners.TryGetValue(weapon.Pointer, out var entry)) return false;
                steamId = entry.SteamId;
                return true;
            }
        }

        public static bool TryGetAttackOwner(WeaponAttack attack, out ulong steamId)
        {
            steamId = 0;
            if (attack is null) return false;

            lock (_lock)
            {
                if (!_attackOwners.TryGetValue(attack.Pointer, out var entry)) return false;
                steamId = entry.SteamId;
                return true;
            }
        }

        public static bool TryGetProjectileOwner(ProjectileBase projectile, out ulong steamId)
        {
            steamId = 0;
            if (projectile is null) return false;

            lock (_lock)
            {
                if (!_projectileOwners.TryGetValue(projectile.Pointer, out var entry)) return false;
                steamId = entry.SteamId;
                return true;
            }
        }

        public static bool TryGetProjectileById(uint id, out ProjectileBase projectile)
        {
            lock (_lock)
            {
                if (_projectileById.TryGetValue(id, out var registration))
                {
                    projectile = registration.Projectile;
                    return true;
                }
                projectile = null;
                return false;
            }
        }

        // One zero-damage container per teammate, for hits from their weapon copies
        // (WeaponSyncPatches.GetDamageContainer_Weapon_Prefix). Dropped by Clear.
        private static readonly Dictionary<ulong, DamageContainer> _teammateDamageContainers = new();

        // Main thread.
        public static DamageContainer GetTeammateDamageContainer(ulong steamId)
        {
            if (!_teammateDamageContainers.TryGetValue(steamId, out var container) || container == null)
            {
                container = new DamageContainer(0f, string.Empty);
                _teammateDamageContainers[steamId] = container;
            }
            else
            {
                container.Reuse(0f, string.Empty);
            }
            container.damage = 0f;
            container.flags = default;
            // Stamp it on every use. If it ever lost its owner it would count as our own hit.
            RegisterDamageContainer(container, steamId);
            return container;
        }

        public static bool TryGetDamageContainerOwner(DamageContainer damageContainer, out ulong steamId)
        {
            steamId = 0;
            if (damageContainer == null) return false;

            lock (_lock)
            {
                if (!_damageContainerOwners.TryGetValue(damageContainer.Pointer, out var entry)) return false;
                steamId = entry.Owner;
                return true;
            }
        }

        #endregion

        #region Global Cleanup

        public static void Clear()
        {
            HarmonyPatches.Combat.RemoteProjectileVisualPatches.ClearState();
            lock (_lock)
            {
                _weaponOwners.Clear();
                _attackOwners.Clear();
                _projectileOwners.Clear();
                _projectileById.Clear();
                _firstProjectileId.Clear();
                _damageContainerOwners.Clear();
                _damageContainerOrder.Clear();
                _teammateDamageContainers.Clear();
                _damageContainerRemovalScratch.Clear();
                _nextProjectileId = 1;
            }

            ModLogger.Msg("[WeaponOwnerRegistry] Cleared all ownership state.");
        }

        #endregion
    }
}

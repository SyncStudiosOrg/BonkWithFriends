using System;
using System.Collections.Generic;
using Assets.Scripts.Inventory__Items__Pickups.Weapons;

namespace Megabonk.BonkWithFriends.Managers.Combat
{
    // Projectile count for each teammate's weapon copy, from WeaponAttackStartedMessage. Main
    // thread only. Entries keep the wrapper so the pointer can't be reused.
    internal static class RemoteAttackQuantities
    {
        private struct Entry
        {
            public WeaponBase Weapon;
            public int Quantity;
        }

        private static readonly Dictionary<IntPtr, Entry> _quantities = new();

        internal static void Set(WeaponBase weapon, int quantity)
        {
            if (weapon is null || quantity < 1)
                return;

            _quantities[weapon.Pointer] = new Entry { Weapon = weapon, Quantity = quantity };
        }

        internal static bool TryGet(IntPtr weapon, out int quantity)
        {
            if (_quantities.TryGetValue(weapon, out var entry))
            {
                quantity = entry.Quantity;
                return true;
            }

            quantity = 0;
            return false;
        }

        internal static void Clear() => _quantities.Clear();
    }
}

using Assets.Scripts.Inventory__Items__Pickups.Weapons.Attacks;
using Assets.Scripts.Inventory__Items__Pickups.Weapons.Projectiles;
using HarmonyLib;
using Megabonk.BonkWithFriends.Managers.Combat;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Combat;

// WeaponAttack.ProjectileDone returns the projectile to PoolManager. Drop our registry entries
// before the pool can reuse it.
[HarmonyPatch(typeof(WeaponAttack), nameof(WeaponAttack.ProjectileDone))]
internal static class ProjectileCleanupPatches {
    [HarmonyPrefix]
    internal static void Prefix(ProjectileBase __0) {
        WeaponOwnerRegistry.UnregisterProjectile(__0);
    }
}

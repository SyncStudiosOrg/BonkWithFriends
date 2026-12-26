using HarmonyLib;
using Assets.Scripts.Actors;
using Assets.Scripts.Inventory__Items__Pickups;
using Assets.Scripts.Inventory__Items__Pickups.AbilitiesPassive.Implementations;
using Assets.Scripts.Inventory__Items__Pickups.Items.ItemImplementations;
using Assets.Scripts.Inventory__Items__Pickups.Weapons.WeaponPassives;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Combat
{
    // Our hit and kill listeners should only react to our own hits and kills. Every hit is applied
    // on several machines and each one raises the static A_Damage / A_EnemyDied.
    // ItemCursedDoll.OnEnemyDied is only bookkeeping, so it isn't patched.
    [HarmonyPatch]
    internal static class HitListenerOwnershipPatches
    {
        [HarmonyPrefix]
        [HarmonyPatch(typeof(PlayerHealth), nameof(PlayerHealth.OnEnemyDamaged))]
        private static bool PlayerHealth_OnEnemyDamaged_Prefix(DamageContainer __1) => !KillAttributionPatches.IsRemoteHit(__1);

        [HarmonyPrefix]
        [HarmonyPatch(typeof(PlayerHealth), nameof(PlayerHealth.TryLifestealHit))]
        private static bool PlayerHealth_TryLifestealHit_Prefix(DamageContainer __1) => !KillAttributionPatches.IsRemoteHit(__1);

        [HarmonyPrefix]
        [HarmonyPatch(typeof(ItemDemonBlade), nameof(ItemDemonBlade.OnEnemyDamaged))]
        private static bool DemonBlade_OnEnemyDamaged_Prefix(DamageContainer __1) => !KillAttributionPatches.IsRemoteHit(__1);

        [HarmonyPrefix]
        [HarmonyPatch(typeof(ItemKevin), nameof(ItemKevin.OnEnemyDamaged))]
        private static bool Kevin_OnEnemyDamaged_Prefix(DamageContainer __1) => !KillAttributionPatches.IsRemoteHit(__1);

        [HarmonyPrefix]
        [HarmonyPatch(typeof(ItemJoesDagger), nameof(ItemJoesDagger.OnEnemyDamage))]
        private static bool JoesDagger_OnEnemyDamage_Prefix(DamageContainer __1) => !KillAttributionPatches.IsRemoteHit(__1);

        [HarmonyPrefix]
        [HarmonyPatch(typeof(ItemDemonicSoul), nameof(ItemDemonicSoul.OnEnemyDied))]
        private static bool DemonicSoul_OnEnemyDied_Prefix(DamageContainer __1) => !KillAttributionPatches.IsRemoteKill(__1);

        [HarmonyPrefix]
        [HarmonyPatch(typeof(ItemDemonicBlood), nameof(ItemDemonicBlood.OnEnemyDied))]
        private static bool DemonicBlood_OnEnemyDied_Prefix(DamageContainer __1) => !KillAttributionPatches.IsRemoteKill(__1);

        [HarmonyPrefix]
        [HarmonyPatch(typeof(ItemBorgor), nameof(ItemBorgor.OnEnemyDied))]
        private static bool Borgor_OnEnemyDied_Prefix(DamageContainer __1) => !KillAttributionPatches.IsRemoteKill(__1);

        [HarmonyPrefix]
        [HarmonyPatch(typeof(PassiveAbilityBullseye), nameof(PassiveAbilityBullseye.OnEnemyDamaged))]
        private static bool Bullseye_OnEnemyDamaged_Prefix(DamageContainer __1) => !KillAttributionPatches.IsRemoteHit(__1);

        [HarmonyPrefix]
        [HarmonyPatch(typeof(PassiveAbilityZooma), nameof(PassiveAbilityZooma.OnEnemyDamage))]
        private static bool Zooma_OnEnemyDamage_Prefix(DamageContainer __1) => !KillAttributionPatches.IsRemoteHit(__1);

        [HarmonyPrefix]
        [HarmonyPatch(typeof(PassiveAbilityPlague), nameof(PassiveAbilityPlague.OnEnemyDied))]
        private static bool Plague_OnEnemyDied_Prefix(DamageContainer __1) => !KillAttributionPatches.IsRemoteKill(__1);

        [HarmonyPrefix]
        [HarmonyPatch(typeof(WeaponPassiveBloodMagic), nameof(WeaponPassiveBloodMagic.OnEnemyDied))]
        private static bool BloodMagic_OnEnemyDied_Prefix(DamageContainer __1) => !KillAttributionPatches.IsRemoteKill(__1);
    }
}

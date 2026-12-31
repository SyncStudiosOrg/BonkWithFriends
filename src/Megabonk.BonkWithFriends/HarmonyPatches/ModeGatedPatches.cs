using System;
using Actors.Enemies;
using Assets.Scripts.Actors;
using Assets.Scripts.Actors.Enemies;
using Assets.Scripts.Inventory__Items__Pickups.Chests;
using Assets.Scripts.Inventory__Items__Pickups.GoldAndMoney;
using Assets.Scripts.Inventory__Items__Pickups.Weapons;
using Assets.Scripts.Inventory__Items__Pickups.Weapons.Projectiles;
using Assets.Scripts.Saves___Serialization.Progression.Stats;
using Megabonk.BonkWithFriends.HarmonyPatches.Combat;
using HarmonyLib;
using Megabonk.BonkWithFriends.HarmonyPatches.Enemies;
using Megabonk.BonkWithFriends.HarmonyPatches.Items;
using Megabonk.BonkWithFriends.Networking.Steam;
using UnityEngine;

namespace Megabonk.BonkWithFriends.HarmonyPatches;

// Patches that only matter in one network mode, installed the first time we enter it. They run per
// enemy per frame and even a prefix that does nothing costs time, so other modes shouldn't pay for
// them.
//
// Never removed, unpatching isn't reliable under Il2CppInterop. A client who hosts later keeps the
// client patches, so every prefix must still check the mode.
//
// Main thread only, game code may be running while the detours are written.
internal static class ModeGatedPatches
{
    private static Harmony _harmony;
    private static bool _multiplayerApplied;
    private static bool _clientApplied;
    private static bool _serverApplied;

    internal static void Init(Harmony harmony) => _harmony = harmony;

    internal static void EnsureForMode(SteamNetworkMode mode)
    {
        if (mode == SteamNetworkMode.None || _harmony == null)
            return;

        if (!_multiplayerApplied)
        {
            _multiplayerApplied = true;
            // Pathing calls these per enemy per step.
            Prefix(typeof(Enemy), nameof(Enemy.IsRunningFromPlayer), typeof(EnemyPatches), nameof(EnemyPatches.IsRunningFromPlayer_Prefix));
            Prefix(typeof(Enemy), nameof(Enemy.IsStationary), typeof(EnemyPatches), nameof(EnemyPatches.IsStationary_Prefix));

            // Runs on every weapon hit: stamps the owner and skips the work for teammates' copies.
            Patch(AccessTools.Method(typeof(WeaponUtility), nameof(WeaponUtility.GetDamageContainer),
                    new[] { typeof(WeaponBase), typeof(ProjectileBase), typeof(Enemy), typeof(Vector3), typeof(float) }),
                typeof(WeaponSyncPatches), nameof(WeaponSyncPatches.GetDamageContainer_Weapon_Prefix),
                nameof(WeaponSyncPatches.GetDamageContainer_Weapon_Postfix));
            Patch(AccessTools.Method(typeof(WeaponUtility), nameof(WeaponUtility.GetDamageContainer),
                    new[] { typeof(DamageContainer), typeof(float), typeof(float), typeof(string), typeof(Vector3), typeof(Enemy) }),
                typeof(WeaponSyncPatches), null, nameof(WeaponSyncPatches.GetDamageContainer_Recycle_Postfix));
            ModLogger.Diag("[ModeGatedPatches] Installed multiplayer enemy patches.");

            var chestPrice = typeof(SharedChestPatches);
            Patch(AccessTools.Method(typeof(MoneyUtility), nameof(MoneyUtility.GetChestPrice)),
                chestPrice, null, nameof(SharedChestPatches.GetChestPrice_Postfix));
            Bracket(typeof(InteractableChest), nameof(InteractableChest.CanAfford), chestPrice,
                nameof(SharedChestPatches.ChestPriceScope_Prefix), nameof(SharedChestPatches.ChestPriceScope_Finalizer));
            Bracket(typeof(InteractableChest), nameof(InteractableChest.GetInteractString), chestPrice,
                nameof(SharedChestPatches.ChestPriceScope_Prefix), nameof(SharedChestPatches.ChestPriceScope_Finalizer));
            Bracket(typeof(InteractableChest), nameof(InteractableChest.OnChestWindowClose), chestPrice,
                nameof(SharedChestPatches.ChestPriceScope_Prefix), nameof(SharedChestPatches.ChestPriceScope_Finalizer));
            Bracket(typeof(KillsAndGoldCounter), nameof(KillsAndGoldCounter.OnChestPriceIncreased), chestPrice,
                nameof(SharedChestPatches.ChestPriceScope_Prefix), nameof(SharedChestPatches.ChestPriceScope_Finalizer));
            ModLogger.Diag("[ModeGatedPatches] Installed shared-chest price patches.");

            var endless = typeof(Managers.EndlessRun);
            Bracket(typeof(Assets.Scripts.Inventory.Stats.EnemyStats), nameof(Assets.Scripts.Inventory.Stats.EnemyStats.GetHp), endless,
                nameof(Managers.EndlessRun.ThirdStageStats_Prefix), nameof(Managers.EndlessRun.Hp_Finalizer));
            Bracket(typeof(Assets.Scripts.Inventory.Stats.EnemyStats), nameof(Assets.Scripts.Inventory.Stats.EnemyStats.GetDamage), endless,
                nameof(Managers.EndlessRun.ThirdStageStats_Prefix), nameof(Managers.EndlessRun.Damage_Finalizer));

            var challenges = typeof(Managers.CoopChallenges);
            Patch(AccessTools.Method(typeof(Assets.Scripts.Inventory.Stats.EnemyStats), nameof(Assets.Scripts.Inventory.Stats.EnemyStats.GetHp)),
                challenges, null, nameof(Managers.CoopChallenges.GetHp_Postfix));
            Patch(AccessTools.Method(typeof(Assets.Scripts.Inventory.Stats.EnemyStats), nameof(Assets.Scripts.Inventory.Stats.EnemyStats.GetDamage)),
                challenges, null, nameof(Managers.CoopChallenges.GetDamage_Postfix));

            Prefix(typeof(Assets.Scripts.Inventory__Items__Pickups.PlayerHealth), nameof(Assets.Scripts.Inventory__Items__Pickups.PlayerHealth.Damage),
                typeof(Player.PlayerInvulnerabilityPatches), nameof(Player.PlayerInvulnerabilityPatches.Damage_Prefix));
        }

        if (mode == SteamNetworkMode.Client && !_clientApplied)
        {
            _clientApplied = true;
            var movement = typeof(EnemyMovementRbPatches);
            Prefix(typeof(EnemyMovementRb), nameof(EnemyMovementRb.MyFixedUpdate), movement, nameof(EnemyMovementRbPatches.MyFixedUpdate_Prefix));
            Prefix(typeof(EnemyMovementRb), nameof(EnemyMovementRb.TryClimbWall), movement, nameof(EnemyMovementRbPatches.TryClimbWall_Prefix));
            Prefix(typeof(EnemyMovementRb), nameof(EnemyMovementRb.CheckGrounded), movement, nameof(EnemyMovementRbPatches.CheckGrounded_Prefix));
            Prefix(typeof(EnemyMovementRb), nameof(EnemyMovementRb.DashStart), movement, nameof(EnemyMovementRbPatches.DashStart_Prefix));
            Prefix(typeof(EnemyMovementRb), nameof(EnemyMovementRb.StartMovement), movement, nameof(EnemyMovementRbPatches.StartMovement_Prefix));
            Prefix(typeof(EnemyMovementRb), nameof(EnemyMovementRb.FindNextPosition), movement, nameof(EnemyMovementRbPatches.FindNextPosition_Prefix));

            // Teleports and healing are up to the host.
            Prefix(typeof(Enemy), nameof(Enemy.TeleportToPlayer), typeof(EnemyPatches), nameof(EnemyPatches.Enemy_TeleportToPlayer_Prefix));
            Prefix(typeof(Enemy), nameof(Enemy.StartTeleporting), typeof(EnemyPatches), nameof(EnemyPatches.Enemy_StartTeleporting_Prefix));
            Prefix(typeof(Enemy), nameof(Enemy.TryTeleport), typeof(EnemyPatches), nameof(EnemyPatches.Enemy_TryTeleport_Prefix));
            Prefix(typeof(Enemy), nameof(Enemy.Heal), typeof(EnemyPatches), nameof(EnemyPatches.Heal_Prefix));

            var throttle = typeof(EnemyVisualThrottlingPatches);
            Prefix(typeof(Enemy), nameof(Enemy.MyUpdate), throttle, nameof(EnemyVisualThrottlingPatches.Update_Prefix));
            Prefix(typeof(Enemy), nameof(Enemy.MyFixedUpdate), throttle, nameof(EnemyVisualThrottlingPatches.FixedUpdate_Prefix));

            Patch(AccessTools.Method(typeof(TrackStats), nameof(TrackStats.AddValue), new[] { typeof(EMyStat), typeof(int) }),
                typeof(KillAttributionPatches), nameof(KillAttributionPatches.TrackStats_AddValue_Prefix), null);
            ModLogger.Diag("[ModeGatedPatches] Installed client enemy patches.");
        }

        if (mode == SteamNetworkMode.Server && !_serverApplied)
        {
            _serverApplied = true;
            // Enemies walk to the nearest player (SmartSpatialTargeting).
            Prefix(typeof(EnemyMovementRb), nameof(EnemyMovementRb.GetTargetPosition), typeof(EnemyPatches), nameof(EnemyPatches.GetTargetPosition_Smart));
            ModLogger.Diag("[ModeGatedPatches] Installed host enemy patches.");
        }
    }

    private static void Prefix(Type targetType, string targetMethod, Type patchType, string patchMethod) =>
        Patch(AccessTools.Method(targetType, targetMethod), patchType, patchMethod, null,
            $"{targetType.Name}.{targetMethod}");

    // Prefix plus finalizer. The finalizer also runs if the game method throws.
    private static void Bracket(Type targetType, string targetMethod, Type patchType, string prefixName,
        string finalizerName)
    {
        string label = $"{targetType.Name}.{targetMethod}";
        try
        {
            var original = AccessTools.Method(targetType, targetMethod);
            var prefix = AccessTools.Method(patchType, prefixName);
            var finalizer = AccessTools.Method(patchType, finalizerName);
            if (original == null || prefix == null || finalizer == null)
            {
                ModLogger.Error($"[ModeGatedPatches] Missing method for {label} -> {patchType.Name}.{prefixName}/{finalizerName}");
                return;
            }
            _harmony.Patch(original, prefix: new HarmonyMethod(prefix), finalizer: new HarmonyMethod(finalizer));
        }
        catch (Exception ex)
        {
            ModLogger.Error($"[ModeGatedPatches] Failed to patch {label}", ex);
        }
    }

    private static void Patch(System.Reflection.MethodBase original, Type patchType, string prefixName,
        string postfixName, string label = null)
    {
        label ??= original != null ? $"{original.DeclaringType?.Name}.{original.Name}" : "?";
        try
        {
            var prefix = prefixName != null ? AccessTools.Method(patchType, prefixName) : null;
            var postfix = postfixName != null ? AccessTools.Method(patchType, postfixName) : null;
            if (original == null || (prefixName != null && prefix == null) || (postfixName != null && postfix == null))
            {
                ModLogger.Error($"[ModeGatedPatches] Missing method for {label} -> {patchType.Name}.{prefixName ?? postfixName}");
                return;
            }
            _harmony.Patch(original,
                prefix: prefix != null ? new HarmonyMethod(prefix) : null,
                postfix: postfix != null ? new HarmonyMethod(postfix) : null);
        }
        catch (Exception ex)
        {
            ModLogger.Error($"[ModeGatedPatches] Failed to patch {label}", ex);
        }
    }
}

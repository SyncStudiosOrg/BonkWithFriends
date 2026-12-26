using Megabonk.BonkWithFriends.Steam;
using HarmonyLib;
using Assets.Scripts.Actors;
using Assets.Scripts.Actors.Enemies;
using Assets.Scripts.Actors.Player;
using Assets.Scripts.Inventory__Items__Pickups.GoldAndMoney;
using Assets.Scripts.Inventory__Items__Pickups.Items;
using Assets.Scripts.Inventory__Items__Pickups.Items.ItemImplementations;
using Assets.Scripts.Saves___Serialization.Progression.Stats;
using Megabonk.BonkWithFriends.Managers.Combat;
using Megabonk.BonkWithFriends.Networking.Steam;
using Steamworks;
using System;
using System.Collections.Generic;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Combat
{
    [HarmonyPatch]
    internal static class KillAttributionPatches
    {
        // Killer of the death being replayed. EnemyDied() without parameters builds a container
        // with no owner (IDA).
        private static ulong _authoritativeKillerId;
        private static bool _hasAuthoritativeKiller;

        // Kills must count even if we have no copy of the enemy. Cleared per floor.
        private static readonly HashSet<uint> _creditedClientKills = new();

        internal static void RecordClientKill(uint enemyId, ulong killerSteamId)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client || enemyId == 0 ||
                killerSteamId != LocalSteamIdentity.UserId.m_SteamID ||
                !_creditedClientKills.Add(enemyId))
                return;

            // Updates progression stats and RunStats, which refreshes the HUD (IDA).
            TrackStats.AddValue(EMyStat.kills, 1);
        }

        // AddValue runs for every stat change and only clients replaying a death need this, so
        // ModeGatedPatches installs it on clients only.
        internal static bool TrackStats_AddValue_Prefix(EMyStat stat)
        {
            // The host's message already counted this kill. Other kill stats go through.
            return stat != EMyStat.kills || SteamNetworkManager.Mode != SteamNetworkMode.Client ||
                !_hasAuthoritativeKiller;
        }

        // The end-of-run damage panel should only count our hits.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(RunStats), nameof(RunStats.OnEnemyDamaged))]
        private static bool RunStats_OnEnemyDamaged_Prefix(DamageContainer dc)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None ||
                !WeaponOwnerRegistry.TryGetDamageContainerOwner(dc, out ulong ownerId) || ownerId == 0)
                return true;

            return ownerId == LocalSteamIdentity.UserId.m_SteamID;
        }

        // Soul Harvester runs on A_EnemyReleasedFromPool, after the replay is over. Keyed by
        // pointer.
        private static readonly HashSet<IntPtr> _localKillsAwaitingRelease = new();

        internal static void RememberKillForRelease(Enemy enemy, ulong killerSteamId)
        {
            if (enemy is null)
                return;

            if (killerSteamId == LocalSteamIdentity.UserId.m_SteamID)
                _localKillsAwaitingRelease.Add(enemy.Pointer);
            else
                _localKillsAwaitingRelease.Remove(enemy.Pointer);
        }

        internal static void ClearState()
        {
            EndAuthoritativeKill();
            _creditedClientKills.Clear();
            _localKillsAwaitingRelease.Clear();
        }

        internal static void BeginAuthoritativeKill(ulong killerSteamId)
        {
            _authoritativeKillerId = killerSteamId;
            _hasAuthoritativeKiller = true;
        }

        // Ends the death replay only. Credit waiting for the pool release stays.
        internal static void EndAuthoritativeKill()
        {
            _hasAuthoritativeKiller = false;
            _authoritativeKillerId = 0;
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(MoneyUtility), nameof(MoneyUtility.OnEnemyDied))]
        private static bool MoneyUtility_OnEnemyDied_Prefix(DamageContainer deathSource)
        {
            return !IsRemoteKill(deathSource);
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(TrackStats), nameof(TrackStats.OnEnemyDied))]
        private static bool TrackStats_OnEnemyDied_Prefix(DamageContainer deathSource)
        {
            return !IsRemoteKill(deathSource);
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(ItemSoulHarvester), nameof(ItemSoulHarvester.OnEnemyDied))]
        private static bool SoulHarvester_OnEnemyDied_Prefix(ItemSoulHarvester __instance, Enemy enemy)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return true;

            var player = MyPlayer.Instance;
            var localItem = player ? player.inventory?.itemInventory?.GetItem(EItem.SoulHarvester) : null;
            if (localItem == null || localItem.Pointer != __instance.Pointer || !enemy)
                return false;

            // True once per local kill. Despawns and teammates' kills have no entry.
            return _localKillsAwaitingRelease.Remove(enemy.Pointer);
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(Enemy), nameof(Enemy.InitEnemy))]
        private static void Enemy_InitEnemy_Prefix(Enemy __instance)
        {
            if (__instance is not null)
                _localKillsAwaitingRelease.Remove(__instance.Pointer);
        }

        [HarmonyFinalizer]
        [HarmonyPatch(typeof(Enemy), nameof(Enemy.ReleaseToPool))]
        private static void Enemy_ReleaseToPool_Finalizer(Enemy __instance)
        {
            // Runs after the pool event, even if a subscriber threw.
            if (__instance is not null)
                _localKillsAwaitingRelease.Remove(__instance.Pointer);
        }

        // True for a teammate's hit. Hits with no owner are ours or not from a player.
        internal static bool IsRemoteHit(DamageContainer dc)
        {
            return SteamNetworkManager.Mode != SteamNetworkMode.None
                && WeaponOwnerRegistry.TryGetDamageContainerOwner(dc, out ulong ownerId)
                && ownerId != 0
                && ownerId != LocalSteamIdentity.UserId.m_SteamID;
        }

        internal static bool IsRemoteKill(DamageContainer deathSource)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return false;

            // During a replayed death, trust the killer id from the message.
            if (_hasAuthoritativeKiller)
                return _authoritativeKillerId != LocalSteamIdentity.UserId.m_SteamID;

            if (deathSource == null)
                return false;

            if (!WeaponOwnerRegistry.TryGetDamageContainerOwner(deathSource, out ulong ownerId))
                return false;

            return ownerId != LocalSteamIdentity.UserId.m_SteamID;
        }
    }
}

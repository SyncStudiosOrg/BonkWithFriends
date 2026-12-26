using HarmonyLib;
using Megabonk.BonkWithFriends.Managers.Enemies;
using Megabonk.BonkWithFriends.Managers.Items;
using Megabonk.BonkWithFriends.Managers.Player;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Models;
using Megabonk.BonkWithFriends.Networking.Steam;
using System.Linq;
using Megabonk.BonkWithFriends.Managers.World;
using Megabonk.BonkWithFriends.MonoBehaviours.Player;
using UnityEngine;

namespace Megabonk.BonkWithFriends.HarmonyPatches.FinalBoss
{
    [HarmonyPatch(typeof(FinalFightController))]
    internal static class FinalFightControllerPatches
    {
        private static readonly System.Collections.Generic.List<NetworkedPlayer> _alivePlayers = new(Preferences.MaxPlayers?.Value ?? 4);

        // Only the host picks pylons. Clients use the ones it picked.
        [HarmonyPrefix]
        [HarmonyPatch(nameof(FinalFightController.StartPylons))]
        private static bool StartPylons_Prefix()
        {
            return SteamNetworkManager.Mode != SteamNetworkMode.Client;
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(FinalFightController.StartPylons))]
        private static void StartPylons_Postfix(FinalFightController __instance)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return;

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
                Managers.MatchContext.Current?.FinalBossSync.PylonsStarted(__instance);
        }

        // Don't spawn the boss until everyone has loaded the arena.
        [HarmonyPrefix]
        [HarmonyPatch(nameof(FinalFightController.SpawnBoss))]
        private static bool SpawnBoss_Prefix(FinalFightController __instance)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return true;

            return Managers.MatchContext.Current?.FinalBossSync.TrySpawnBoss(__instance) == true;
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(FinalFightController.SpawnBoss))]
        private static void SpawnBoss_Postfix(FinalFightController __instance) =>
            Managers.MatchContext.Current?.FinalBossSync.FinishBossSpawn(__instance);

        [HarmonyFinalizer]
        [HarmonyPatch(nameof(FinalFightController.SpawnBoss))]
        private static void SpawnBoss_Finalizer() =>
            Managers.MatchContext.Current?.FinalBossSync.EndSpawnAttempt();

        [HarmonyPostfix]
        [HarmonyPatch(nameof(FinalFightController.OnPylonCharged))]
        private static void OnPylonCharged_Postfix()
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
                Managers.MatchContext.Current?.FinalBossSync.PylonCharged();
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(FinalFightController.OnEnemyReleasedFromPool))]
        private static void OnEnemyReleasedFromPool_Prefix(Assets.Scripts.Actors.Enemies.Enemy enemy) =>
            Managers.MatchContext.Current?.FinalBossSync.EnemyReleased(enemy);

        // Damage on a client must not start the next phase before the host's pylons arrive, or pick
        // different ones.
        [HarmonyPrefix]
        [HarmonyPatch(nameof(FinalFightController.OnEnemyDamage))]
        private static bool OnEnemyDamage_Prefix() => SteamNetworkManager.Mode != SteamNetworkMode.Client;

        // No special attacks on clients, the server sends the orb spawns.
        [HarmonyPrefix]
        [HarmonyPatch(nameof(FinalFightController.SpecialAttacks))]
        private static bool SpecialAttacks_Prefix()
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return true;

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
                return true;

            return false;
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(FinalFightController.SpawnOrbsBleed))]
        private static void SpawnOrbsBleed_Prefix()
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return;

            _alivePlayers.Clear();
            Managers.MatchContext.Current?.RemotePlayers.FillAlivePlayers(_alivePlayers);

            if (_alivePlayers.Count > 0)
            {
                var randomIndex = UnityEngine.Random.Range(0, _alivePlayers.Count);
                var targetPlayer = _alivePlayers[randomIndex];
                Managers.MatchContext.Current?.FinalBossOrbs.QueueNextTarget(targetPlayer.SteamId);
            }
            else
            {
                Managers.MatchContext.Current?.FinalBossOrbs.QueueNextTarget(Managers.MatchContext.Current?.LocalPlayer.LocalPlayer?.SteamId ?? 0);
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(FinalFightController.SpawnOrbsBleed))]
        private static void SpawnOrbsBleed_Postfix()
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return;

            BroadcastOrbSpawn(OrbType.Bleed);
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(FinalFightController.SpawnOrbsFollowing))]
        private static void SpawnOrbsFollowing_Prefix()
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return;

            _alivePlayers.Clear();
            Managers.MatchContext.Current?.RemotePlayers.FillAlivePlayers(_alivePlayers);

            if (_alivePlayers.Count > 0)
            {
                var randomIndex = Random.Range(0, _alivePlayers.Count);
                var targetPlayer = _alivePlayers[randomIndex];
                Managers.MatchContext.Current?.FinalBossOrbs.QueueNextTarget(targetPlayer.SteamId);
            }
            else
            {
                Managers.MatchContext.Current?.FinalBossOrbs.QueueNextTarget(Managers.MatchContext.Current?.LocalPlayer.LocalPlayer?.SteamId ?? 0);
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(FinalFightController.SpawnOrbsFollowing))]
        private static void SpawnOrbsFollowing_Postfix()
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return;

            BroadcastOrbSpawn(OrbType.Following);
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(FinalFightController.SpawnOrbsShooty))]
        private static void SpawnOrbsShooty_Prefix()
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return;

            _alivePlayers.Clear();
            Managers.MatchContext.Current?.RemotePlayers.FillAlivePlayers(_alivePlayers);

            if (_alivePlayers.Count > 0)
            {
                var randomIndex = Random.Range(0, _alivePlayers.Count);
                var targetPlayer = _alivePlayers[randomIndex];
                Managers.MatchContext.Current?.FinalBossOrbs.QueueNextTarget(targetPlayer.SteamId);
            }
            else
            {
                Managers.MatchContext.Current?.FinalBossOrbs.QueueNextTarget(Managers.MatchContext.Current?.LocalPlayer.LocalPlayer?.SteamId ?? 0);
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(FinalFightController.SpawnOrbsShooty))]
        private static void SpawnOrbsShooty_Postfix()
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return;

            BroadcastOrbSpawn(OrbType.Shooty);
        }

        private static void BroadcastOrbSpawn(OrbType orbType)
        {
            var nextTarget = Managers.MatchContext.Current?.FinalBossOrbs.GetNextTargetAndOrbId();

            if (nextTarget == null)
            {
                ModLogger.Warning($"[FinalFightController] No target found for {orbType} orb spawn");
                return;
            }

            while (nextTarget != null)
            {
                var (targetId, orbId) = nextTarget.Value;

                var message = new FinalBossOrbSpawnedMessage
                {
                    OrbType = orbType,
                    TargetId = targetId,
                    OrbId = orbId
                };

                SteamNetworkServer.Instance?.BroadcastMessage(message);
                ModLogger.Msg($"[FinalFightController] Broadcast {orbType} orb spawn (ID: {orbId}, Target: {targetId})");

                nextTarget = Managers.MatchContext.Current?.FinalBossOrbs.GetNextTargetAndOrbId();
            }

            Managers.MatchContext.Current?.FinalBossOrbs.ClearQueueNextTarget();
        }
    }
}

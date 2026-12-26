using HarmonyLib;
using Assets.Scripts.Game.Combat.EnemySpecialAttacks;
using Megabonk.BonkWithFriends.Managers.Enemies;
using Megabonk.BonkWithFriends.Managers.Player;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Steam;
using System.Linq;
using Megabonk.BonkWithFriends.MonoBehaviours.Player;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Enemies.SpecialAttacks
{
    // The host picks a random living target before the attack runs and broadcasts it afterwards.
    // Attacks read MyPlayer.Instance.transform and never enemy.target, so
    // SpecialAttackRetargetBrackets redirects them.
    //
    // Clients block every attack unless EnemySystem triggers it with _allowFromNetwork set.
    [HarmonyPatch(typeof(SpecialAttackController))]
    internal static class EnemySpecialAttackPatches
    {
        private static bool _allowFromNetwork = false;

        internal static void SetAllowFromNetwork(bool allow) => _allowFromNetwork = allow;

        [HarmonyPrefix]
        [HarmonyPatch(nameof(SpecialAttackController.UseSpecialAttack))]
        private static bool UseSpecialAttack_Prefix(SpecialAttackController __instance, EnemySpecialAttack attack)
        {
            if (SteamNetworkLobbyManager.State != SteamNetworkLobbyState.Joined)
                return true;

            if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
                return _allowFromNetwork;

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
                PickAndStoreTarget(__instance, attack);

            return true;
        }

        private static readonly System.Collections.Generic.List<NetworkedPlayer> _alivePlayers = new(Preferences.MaxPlayers?.Value ?? 4);

        private static void PickAndStoreTarget(SpecialAttackController controller, EnemySpecialAttack attack)
        {
            var enemy = controller.enemy;
            if (enemy == null)
            {
                ModLogger.Warning("[SpecialAttack] enemy is null in prefix");
                return;
            }

            uint enemyId = enemy.id;
            if (Managers.MatchContext.Current?.HostEnemies.GetTrackedEnemy(enemyId) == null)
            {
                // Enemy not tracked (a boss, or unregistered), skip it.
                return;
            }

            if (!AlivePlayerPool.Fill(_alivePlayers))
                return;

            var target = _alivePlayers[UnityEngine.Random.Range(0, _alivePlayers.Count)];

            if (target.CachedRigidbody != null)
                enemy.target = target.CachedRigidbody;
            EnemyTargetTracker.SetTarget(enemyId, target.SteamId);
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(SpecialAttackController.UseSpecialAttack))]
        private static void UseSpecialAttack_Postfix(SpecialAttackController __instance, EnemySpecialAttack attack)
        {
            if (SteamNetworkLobbyManager.State != SteamNetworkLobbyState.Joined)
                return;

            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return;

            var enemy = __instance.enemy;
            if (enemy == null)
                return;

            uint enemyId = enemy.id;
            if (Managers.MatchContext.Current?.HostEnemies.GetTrackedEnemy(enemyId) == null)
                return;

            ulong targetSteam = EnemyTargetTracker.GetTarget(enemyId);
            if (targetSteam == 0)
                return; // nobody was alive in the prefix

            var msg = new EnemySpecialAttackMessage
            {
                SessionId = Managers.Enemies.EnemyMessageStamp.SessionId,
                RoundId = Managers.Enemies.EnemyMessageStamp.RoundId,
                EnemyId = enemyId,
                AttackName = attack.attackName,
                TargetSteamId = targetSteam
            };

            SteamNetworkServer.Instance?.BroadcastMessage(msg);

            ModLogger.Msg(
                $"[SpecialAttack] Enemy {enemyId} used '{attack.attackName}' targeting player {targetSteam}");
        }
    }
}

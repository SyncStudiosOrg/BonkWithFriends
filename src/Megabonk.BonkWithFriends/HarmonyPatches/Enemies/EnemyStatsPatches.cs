using HarmonyLib;
using Assets.Scripts.Actors.Enemies;
using Assets.Scripts.Inventory.Stats;
using Megabonk.BonkWithFriends.Networking.Steam;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Enemies
{
    [HarmonyPatch(typeof(EnemyStats))]
    internal static class EnemyStatsPatches
    {
        // Host only. Same multiplier as RunConfig.
        [HarmonyPostfix]
        [HarmonyPatch(nameof(EnemyStats.GetHp))]
        private static void GetHp_Postfix(Enemy enemy, ref float __result)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return;

            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return;

            __result *= Preferences.EnemyHpModifer.Value;

            // Extra per-type scaling (tougher bosses and elites) that grows with player count and
            // stage. Off by default, stacks with the flat modifier above.
            if (Preferences.EnemyHpPlayerScaling.Value)
                __result *= Managers.GameBalance.EnemyHpPlayerScaling(enemy.enemyFlag);
        }
    }
}

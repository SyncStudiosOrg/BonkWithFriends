using HarmonyLib;
using Assets.Scripts.Actors.Enemies;
using Megabonk.BonkWithFriends.Networking.Steam;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Enemies
{
    // How often ghosts and bosses pick a new target, stored by enemy id. Never AddComponent here:
    // enemies are pooled, so components would pile up with every respawn.
    [HarmonyPatch(typeof(Enemy))]
    internal static class GhostEnemyPatches
    {
        private const float GraveGhostMinInterval = 7f;
        private const float GraveGhostMaxInterval = 12f;
        private const float GraveGhostRange = 30f;

        private const float FinalBossMinInterval = 30f;
        private const float FinalBossMaxInterval = 50f;
        private const float StageBossMinInterval = 20f;
        private const float StageBossMaxInterval = 40f;
        private const float BossRange = 300f;

        // The host sets retarget profiles. Clients follow EnemyRetargetBatchMessage and only hook
        // up the Ghost King here.
        [HarmonyPostfix]
        [HarmonyPatch(nameof(Enemy.InitEnemy))]
        private static void InitEnemy_Postfix(Enemy __instance)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.Client && __instance != null)
            {
                Items.GraveyardCryptPatches.OnClientEnemyInit(__instance);
                return;
            }

            if (SteamNetworkManager.Mode != SteamNetworkMode.Server || __instance == null)
                return;

            var retarget = Managers.MatchContext.Current?.EnemyRetarget;
            if (retarget == null)
                return;

            uint id = __instance.id;
            if (id == 0)
                return;

            // Grave ghosts only chase players close by, so they stay near their grave.
            if (IsGraveGhost(__instance.enemyData != null ? __instance.enemyData.enemyName : (Actors.Enemies.EEnemy)(-1)))
            {
                retarget.RegisterProfile(id, GraveGhostMinInterval, GraveGhostMaxInterval, GraveGhostRange);
                return;
            }

            switch (__instance.enemyFlag)
            {
                case EEnemyFlag.FinalBoss:
                    retarget.RegisterProfile(id, FinalBossMinInterval, FinalBossMaxInterval, BossRange);
                    break;

                case EEnemyFlag.StageBoss:
                    retarget.RegisterProfile(id, StageBossMinInterval, StageBossMaxInterval, BossRange);
                    break;

                default:
                    retarget.ClearProfile(id);
                    break;
            }
        }

        // Compares enums because ToString() would allocate on every spawn.
        private static bool IsGraveGhost(Actors.Enemies.EEnemy enemyName)
        {
            return enemyName == Actors.Enemies.EEnemy.GhostGrave1
                || enemyName == Actors.Enemies.EEnemy.GhostGrave2
                || enemyName == Actors.Enemies.EEnemy.GhostGrave3
                || enemyName == Actors.Enemies.EEnemy.GhostGrave4;
        }
    }
}

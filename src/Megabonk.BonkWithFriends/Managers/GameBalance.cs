using Assets.Scripts.Actors.Enemies;
using Assets.Scripts.Managers;

namespace Megabonk.BonkWithFriends.Managers
{
    internal static class GameBalance
    {
        // Connected players including us. 1 outside a match.
        internal static int PlayerCount =>
            (MatchContext.Current?.RemotePlayers?.PlayerCount ?? 0) + 1;

        private static int StageIndex
        {
            get
            {
                try
                {
                    var mapData = MapController.runConfig?.mapData;
                    if (mapData?.stages == null || MapController.currentStage == null)
                        return 0;

                    int index = mapData.stages.IndexOf(MapController.currentStage);
                    return index < 0 ? 0 : index;
                }
                catch
                {
                    return 0;
                }
            }
        }

        private static float StageMultiplier(float stage1, float stage2)
        {
            return StageIndex switch
            {
                1 => stage1,
                2 => stage2,
                _ => 1.0f
            };
        }

        // How much faster waves earn credits. Host only.
        internal static float CreditsTimerMultiplier()
        {
            float byPlayers = PlayerCount switch
            {
                2 => 1.02f,
                3 => 1.05f,
                4 => 1.10f,
                5 => 1.15f,
                >= 6 => 1.30f,
                _ => 1.0f
            };

            return byPlayers * StageMultiplier(1.10f, 1.20f);
        }

        // Not MyRandom, or rounding XP would change the game's seeded rolls.
        private static readonly System.Random XpRounding = new();

        // Kill XP with LevelSync off. Orbs go to the killer and there are about as many enemies as
        // in solo, so each player gets about 1/N of the kills. 0.8 x N per kill gives everyone
        // about 80% of solo speed. Rounding is random so small orbs (1 XP) come out right on
        // average.
        internal static int ScaleKillXp(int value)
        {
            int players = PlayerCount;
            if (players <= 1 || value <= 0)
                return value;

            float scaled = value * 0.8f * players;
            int whole = (int)scaled;
            return XpRounding.NextDouble() < scaled - whole ? whole + 1 : whole;
        }

        // The host rolls the chests.
        internal static float FreeChestRateMultiplier()
        {
            float byPlayers = PlayerCount switch
            {
                2 => 1.5f,
                3 => 1.8f,
                4 => 2.0f,
                5 => 2.2f,
                >= 6 => 2.4f,
                _ => 1.0f
            };

            return byPlayers * StageMultiplier(1.1f, 1.15f);
        }

        // Only depends on the player count, so every machine gets the same value.
        internal static float BossLampChargeMultiplier()
        {
            return PlayerCount switch
            {
                2 => 2.0f,
                3 => 2.5f,
                4 => 3.0f,
                5 => 3.5f,
                >= 6 => 4.0f,
                _ => 1.0f
            };
        }

        // Extra HP per enemy type, on top of EnemyHpModifer. Off unless EnemyHpPlayerScaling is
        // set.
        internal static float EnemyHpPlayerScaling(EEnemyFlag enemyFlag)
        {
            float byFlag = enemyFlag switch
            {
                EEnemyFlag.Boss => 1.2f,
                EEnemyFlag.Elite => 1.05f,
                EEnemyFlag.FinalBoss => 1.25f,
                EEnemyFlag.SummonerMiniboss => 1.1f,
                EEnemyFlag.AnyBoss => 1.1f,
                EEnemyFlag.Challenge => 1.15f,
                _ => 1f
            };

            float byPlayers = 1f + (PlayerCount - 1) * 0.1f;

            return byFlag * byPlayers * StageMultiplier(1.1f, 1.2f);
        }
    }
}

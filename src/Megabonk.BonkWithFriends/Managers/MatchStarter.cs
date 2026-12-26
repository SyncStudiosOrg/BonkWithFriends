using System.Linq;

using Assets.Scripts._Data.MapsAndStages;
using Assets.Scripts.Game.Other;
using Assets.Scripts.Managers;
using Megabonk.BonkWithFriends.HarmonyPatches.Game;

namespace Megabonk.BonkWithFriends.Managers
{
    internal static class MatchStarter
    {
        internal static void StartFromConfig(EMap eMap, int tierIndex, int seed, string challengeName)
        {
            var mapData = DataManager.Instance?.GetMap(eMap);
            if (mapData == null)
            {
                ModLogger.Error($"[MatchStarter] Cannot start match — no map data for '{eMap}'.");
                return;
            }

            var stages = mapData.stages;
            if (stages == null || stages.Count == 0)
            {
                ModLogger.Error($"[MatchStarter] Cannot start match — map '{eMap}' has no stages.");
                return;
            }

            if (tierIndex < 0 || tierIndex >= stages.Count)
            {
                ModLogger.Warning(
                    $"[MatchStarter] Tier {tierIndex} out of range for '{eMap}' ({stages.Count} stages) — falling back to tier 0.");
                tierIndex = 0;
            }

            var stageData = stages[tierIndex];

            ChallengeData challenge = null;
            if (!string.IsNullOrEmpty(challengeName) && stageData.challenges != null)
            {
                challenge = stageData.challenges.FirstOrDefault(c => c != null && c.name == challengeName);
                if (challenge == null)
                    ModLogger.Warning(
                        $"[MatchStarter] Challenge '{challengeName}' not found on {eMap} tier {tierIndex} — starting without it.");
            }

            var runConfig = new RunConfig
            {
                mapData = mapData,
                stageData = stageData,
                mapTierIndex = tierIndex,
                challenge = challenge,
                musicTrackIndex = -1
            };

            // MapControllerStartNewMap_Prefix reseeds with this. The lobby data may be out of date.
            GameStatePatches.SetAuthoritativeSeed(seed);

            ModLogger.Msg(
                $"[MatchStarter] Starting match — map={eMap}, tier={tierIndex}, seed={seed}, challenge={(challenge != null ? challengeName : "none")}");

            MapController.StartNewMap(runConfig);

            GameStatePatches.PrintGeneratedMapList();
        }
    }
}

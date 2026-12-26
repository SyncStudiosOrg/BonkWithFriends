using HarmonyLib;
using Assets.Scripts.Steam;
using Megabonk.BonkWithFriends.Networking.Steam;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Game
{
    [HarmonyPatch]
    internal static class SteamUploadPatches
    {
        private static bool BlockDuringNetplay()
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return true;

            ModLogger.Msg("[SteamUploadPatches] Blocked Steam score/stat/achievement upload during netplay");
            return false;
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(Leaderboards), nameof(Leaderboards.UploadScore))]
        private static bool UploadScore_Prefix() => BlockDuringNetplay();

        [HarmonyPrefix]
        [HarmonyPatch(typeof(SteamAchievementsManager), nameof(SteamAchievementsManager.QueueUpload))]
        private static bool AchievementsQueueUpload_Prefix() => BlockDuringNetplay();

        [HarmonyPrefix]
        [HarmonyPatch(typeof(SteamAchievementsManager), nameof(SteamAchievementsManager.TryUploadAchievements))]
        private static bool TryUploadAchievements_Prefix() => BlockDuringNetplay();

        [HarmonyPrefix]
        [HarmonyPatch(typeof(SteamStatsManager), nameof(SteamStatsManager.QueueUpload))]
        private static bool StatsQueueUpload_Prefix() => BlockDuringNetplay();

        [HarmonyPrefix]
        [HarmonyPatch(typeof(SteamStatsManager), nameof(SteamStatsManager.TryUploadStats))]
        private static bool TryUploadStats_Prefix() => BlockDuringNetplay();
    }
}

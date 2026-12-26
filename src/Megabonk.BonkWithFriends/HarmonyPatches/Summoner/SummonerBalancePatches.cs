using HarmonyLib;
using Assets.Scripts.Game.Spawning.New;
using Assets.Scripts.Managers;
using Assets.Scripts.Utility;
using Megabonk.BonkWithFriends.Managers;
using Megabonk.BonkWithFriends.Networking.Steam;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Spawning
{
    [HarmonyPatch]
    internal static class SummonerBalancePatches
    {
        [HarmonyPrefix]
        [HarmonyPatch(typeof(BaseSummoner), nameof(BaseSummoner.Tick))]
        private static void BaseSummoner_Tick_Prefix(BaseSummoner __instance)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return;

            if (!Preferences.PlayerCountBalance.Value)
                return;

            float multiplier = GameBalance.CreditsTimerMultiplier();
            if (multiplier <= 1f)
                return;

            // Like vanilla, clear an expired slowmode before the timer moves on.
            float slowmode = __instance.slowmode && MyTime.time < __instance.slowmodeOverAtTime
                ? __instance.slowmodeMultiplier
                : 1f;
            if (slowmode * MyTime.fixedDeltaTime + __instance.giveCreditsTimer < 1f)
                return;

            var enemyManager = EnemyManager.Instance;
            if (!enemyManager || enemyManager.HasMaxEnemies())
                return;

            __instance.credits += __instance.GetCreditsPerSecond() * (multiplier - 1f);
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(BossLamp), nameof(BossLamp.Awake))]
        private static void BossLamp_Awake_Postfix(BossLamp __instance)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return;

            if (!Preferences.PlayerCountBalance.Value)
                return;

            __instance.chargeTime *= GameBalance.BossLampChargeMultiplier();
        }
    }
}

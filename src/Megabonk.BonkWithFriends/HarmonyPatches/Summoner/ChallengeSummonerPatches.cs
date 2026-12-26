using HarmonyLib;
using Assets.Scripts.Actors.Enemies;
using Assets.Scripts.Game.Spawning.New.Summoners;
using Megabonk.BonkWithFriends.Networking.Steam;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Spawning
{
    [HarmonyPatch(typeof(ChallengeSummoner))]
    internal static class ChallengeSummonerPatches
    {
        [HarmonyPrefix]
        [HarmonyPatch(nameof(ChallengeSummoner.SpendCredits))]
        private static bool SpendCredits_Prefix(ref Il2CppSystem.Collections.Generic.List<Enemy> __result)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
                return true;

            // Empty, not null. The challenge shrine loops over it.
            __result = new Il2CppSystem.Collections.Generic.List<Enemy>();
            ModLogger.Msg("[ChallengeSummonerPatches] Client skipped SpendCredits (server-authoritative)");
            return false;
        }

        // Vanilla also adds failed spawns to the list as null, and then the shrine throws and can
        // never be cleared.
        [HarmonyPostfix]
        [HarmonyPatch(nameof(ChallengeSummoner.SpendCredits))]
        private static void SpendCredits_Postfix(Il2CppSystem.Collections.Generic.List<Enemy> __result)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server || __result == null)
                return;

            for (int i = __result.Count - 1; i >= 0; i--)
            {
                if (__result[i] == null)
                    __result.RemoveAt(i);
            }
        }
    }
}

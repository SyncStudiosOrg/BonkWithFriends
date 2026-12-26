using HarmonyLib;
using Megabonk.BonkWithFriends.Networking.Steam;

namespace Megabonk.BonkWithFriends.HarmonyPatches.FinalBoss
{
    // The server moves the orb. Clients follow with BossOrbInterpolator.
    [HarmonyPatch(typeof(BossOrbBleed))]
    internal static class BossOrbBleedPatches
    {
        [HarmonyPrefix]
        [HarmonyPatch(nameof(BossOrbBleed.FloatMovement))]
        private static bool FloatMovement_Prefix() => SteamNetworkManager.Mode != SteamNetworkMode.Client;
    }
}

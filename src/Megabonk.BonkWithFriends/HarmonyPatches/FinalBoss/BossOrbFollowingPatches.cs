using HarmonyLib;
using Megabonk.BonkWithFriends.Networking.Steam;

namespace Megabonk.BonkWithFriends.HarmonyPatches.FinalBoss
{
    // The server moves the orb. Clients follow with BossOrbInterpolator.
    [HarmonyPatch(typeof(BossOrb))]
    internal static class BossOrbFollowingPatches
    {
        [HarmonyPrefix]
        [HarmonyPatch(nameof(BossOrb.FloatMovement))]
        private static bool FloatMovement_Prefix() => SteamNetworkManager.Mode != SteamNetworkMode.Client;
    }
}

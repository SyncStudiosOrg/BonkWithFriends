using HarmonyLib;
using Megabonk.BonkWithFriends.Networking.Steam;

namespace Megabonk.BonkWithFriends.HarmonyPatches.FinalBoss
{
    // The server moves the orb. Clients follow with BossOrbInterpolator.
    [HarmonyPatch(typeof(BossOrbShooty))]
    internal static class BossOrbShootyPatches
    {
        [HarmonyPrefix]
        [HarmonyPatch(nameof(BossOrbShooty.FloatMovement))]
        private static bool FloatMovement_Prefix() => SteamNetworkManager.Mode != SteamNetworkMode.Client;
    }
}

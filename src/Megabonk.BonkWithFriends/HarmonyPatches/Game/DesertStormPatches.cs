using HarmonyLib;
using Assets.Scripts.Game.MapGeneration.MapEvents;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Steam;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Game
{
    [HarmonyPatch]
    internal static class DesertStormPatches
    {
        private static bool _applyingNetworkStorm;

        internal static void SetApplyingNetworkStorm(bool value) => _applyingNetworkStorm = value;

        [HarmonyPrefix]
        [HarmonyPatch(typeof(MapEventsDesert), nameof(MapEventsDesert.TickStorms))]
        private static bool TickStorms_Prefix()
        {
            return SteamNetworkManager.Mode != SteamNetworkMode.Client;
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(DesertStorm), nameof(DesertStorm.FadeIn))]
        private static bool FadeIn_Prefix()
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
                return true;

            return _applyingNetworkStorm;
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(DesertStorm), nameof(DesertStorm.FadeOut))]
        private static bool FadeOut_Prefix()
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
                return true;

            return _applyingNetworkStorm;
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(DesertStorm), nameof(DesertStorm.FadeIn))]
        private static void FadeIn_Postfix()
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return;

            SteamNetworkServer.Instance?.BroadcastMessage(new DesertStormStateMessage { IsStart = true });
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(DesertStorm), nameof(DesertStorm.FadeOut))]
        private static void FadeOut_Postfix()
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return;

            SteamNetworkServer.Instance?.BroadcastMessage(new DesertStormStateMessage { IsStart = false });
        }
    }
}

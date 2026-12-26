using HarmonyLib;
using Assets.Scripts.MapGeneration.ProceduralTiles;
using Megabonk.BonkWithFriends.Networking.Steam;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Game
{
    [HarmonyPatch(typeof(MazeHeightGenerator))]
    public static class MazeHeightGeneratorPatches
    {
        [HarmonyPrefix]
        [HarmonyPatch(typeof(MazeHeightGenerator), nameof(MazeHeightGenerator.GenerateHeight))]
        public static void GenerateHeights_Prefix(ref int seed)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None) return;

            seed = SteamNetworkLobby.Instance.Seed;
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(MazeHeightGenerator), nameof(MazeHeightGenerator.GenerateHeightHein))]
        public static void GenerateHeightHein_Prefix(ref int seed)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None) return;

            seed = SteamNetworkLobby.Instance.Seed;
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(MazeHeightGenerator), nameof(MazeHeightGenerator.GenerateHeightMe))]
        public static void GenerateHeightMe_Prefix(ref int seed)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None) return;

            seed = SteamNetworkLobby.Instance.Seed;
        }
    }
}
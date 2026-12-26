using HarmonyLib;
using Assets.Scripts.MapGeneration.ProceduralTiles;
using Megabonk.BonkWithFriends.Networking.Steam;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Game
{
    [HarmonyPatch(typeof(Maze))]
    public static class MazePatches
    {
        [HarmonyPrefix]
        [HarmonyPatch(typeof(Maze), nameof(Maze.Generate))]
        public static void Generate_Prefix(ref int seed)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None) return;

            seed = SteamNetworkLobby.Instance.Seed;
        }
    }
}
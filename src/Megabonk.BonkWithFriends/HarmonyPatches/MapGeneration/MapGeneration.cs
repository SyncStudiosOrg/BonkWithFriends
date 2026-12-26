using HarmonyLib;

using Megabonk.BonkWithFriends.Networking.Steam;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Game
{
    [HarmonyPatch(typeof(MapGenerator))]
    public static class MapGeneratorPatches
    {
        [HarmonyPrefix]
        [HarmonyPatch(typeof(MapGenerator), nameof(MapGenerator.GenerateMap), [typeof(int)])]
        public static void GenerateMap_Prefix(ref int seed)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None) return;

            seed = SteamNetworkLobby.Instance.Seed;
        }
    }
}
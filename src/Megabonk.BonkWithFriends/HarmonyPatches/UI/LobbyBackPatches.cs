using HarmonyLib;
using Megabonk.BonkWithFriends.Managers;
using Megabonk.BonkWithFriends.Networking.Steam;
using Megabonk.BonkWithFriends.UI.Networking;

namespace Megabonk.BonkWithFriends.HarmonyPatches.UI;

// The game's own back/cancel doesn't go through our buttons, so handle it here.
[HarmonyPatch(typeof(MainMenu), nameof(MainMenu.GoToMenu))]
internal static class LobbyBackPatches
{
    [HarmonyPrefix]
    private static void Prefix(MainMenu __instance)
    {
        var lobbyWindow = NetworkLobbyWindowUi.Instance;
        if (!lobbyWindow || __instance.currentTab != lobbyWindow.gameObject)
            return;

        if (MatchContext.Current?.GameState.HasGameStarted == true)
            return;

        SteamNetworkLobbyManager.LeaveLobby();
    }
}

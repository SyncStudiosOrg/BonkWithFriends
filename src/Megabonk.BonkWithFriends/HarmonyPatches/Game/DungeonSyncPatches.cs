using Megabonk.BonkWithFriends.Steam;
using HarmonyLib;
using Megabonk.BonkWithFriends.Managers.Player;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Networking.Steam;
using Steamworks;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Game
{
    [HarmonyPatch]
    internal static class DungeonSyncPatches
    {
        private static bool _dungeonTimerSynced;

        internal static void SetDungeonTimerSynced(bool value) => _dungeonTimerSynced = value;
        internal static bool DungeonTimerSynced => _dungeonTimerSynced;

        // With a RemotePlayerContext active, return that player's inventory copy instead of ours.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(GameManager), nameof(GameManager.GetPlayerInventory))]
        private static bool GetPlayerInventory_Prefix(ref PlayerInventory __result)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return true;

            if (!RemotePlayerContext.TryGetCurrent(out ulong steamId))
                return true;

            if (steamId == LocalSteamIdentity.UserId.m_SteamID)
                return true;

            var remotePlayer = Managers.MatchContext.Current?.RemotePlayers.GetPlayer(new CSteamID(steamId));
            var inventory = remotePlayer?.Inventory;
            if (inventory == null)
                return true;

            __result = inventory;
            return false;
        }

        // The first machine to see its dungeon timer start tells the others. Clients send it to the
        // host, which relays it.
        [HarmonyPostfix]
        [HarmonyPatch(typeof(GameManager), nameof(GameManager.Update))]
        private static void GameManager_Update_Postfix(GameManager __instance)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return;

            if (_dungeonTimerSynced)
                return;

            if (!__instance.isDungeonTimerStarted)
                return;

            _dungeonTimerSynced = true;

            var msg = new DungeonTimerStartedMessage();
            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
                SteamNetworkServer.Instance?.BroadcastMessage(msg);
            else
                SteamNetworkClient.Instance?.SendMessage(msg);

            ModLogger.Msg("[DungeonSyncPatches] Dungeon timer started — broadcasting");
        }
    }
}


using Assets.Scripts.Game.Other;
using Megabonk.BonkWithFriends.Networking.Messages;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Networking.Steam;
using Assets.Scripts.Managers;
using Megabonk.BonkWithFriends.HarmonyPatches.Game;

namespace Megabonk.BonkWithFriends.Systems
{
    public static class MapControllerSystem
    {
        [NetworkMessageHandler(MessageType.LoadStage)]
        private static void HandleLoadStage(SteamNetworkMessage message)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client) return;

            var msg = message.Deserialize<LoadStageMessage>();

            ModLogger.Msg($"[Client] Host ordered load to Stage Index: {msg.StageIndex}");

            if (Managers.EndlessRun.Active && msg.MapsCleared != Managers.EndlessRun.MapsCleared &&
                !Managers.EndlessRun.EnterMap((Assets.Scripts._Data.MapsAndStages.EMap)msg.Map, msg.MapsCleared))
                return;

            MapController.index = msg.StageIndex - 1;

            // We may have died after the portal's revive. Don't start the next floor dead.
            Managers.MatchContext.Current?.LocalPlayer.ReviveLocalPlayer();

            MapControllerPatches.SetNetworkLoading(true);
            try
            {
                MapController.LoadNextStage();
            }
            finally
            {
                // The postfix clears this, but not if vanilla throws. Otherwise a later load on
                // this client would be let through.
                MapControllerPatches.SetNetworkLoading(false);
            }
        }

        // The host entered the final boss stage. Each player normally gets there through the
        // portal's own coroutine, so without this a client that missed the portal message couldn't
        // follow. LoadFinalStage_Prefix makes sure it only runs once.
        [NetworkMessageHandler(MessageType.LoadFinalStage)]
        private static void HandleLoadFinalStage(SteamNetworkMessage message)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client) return;

            ModLogger.Msg("[Client] Host ordered load of the final boss stage");

            // We may have missed the portal's revive too, and vanilla doesn't load the stage while
            // dead.
            Managers.MatchContext.Current?.LocalPlayer.ReviveLocalPlayer();

            MapController.LoadFinalStage();
        }
    }
}

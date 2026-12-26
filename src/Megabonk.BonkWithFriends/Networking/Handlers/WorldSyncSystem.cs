using Assets.Scripts.Game.MapGeneration.MapEvents;
using Megabonk.BonkWithFriends.HarmonyPatches.Game;
using Megabonk.BonkWithFriends.Networking.Messages;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Networking.Steam;

namespace Megabonk.BonkWithFriends.Networking.Handlers
{
    public static class WorldSyncSystem
    {
        [NetworkMessageHandler(MessageType.SpawnedObjectDespawned)]
        private static void HandleSpawnedObjectDespawned(SteamNetworkMessage message)
        {
            var msg = message.Deserialize<SpawnedObjectDespawnedMessage>();
            Managers.MatchContext.Current?.SpawnedObjects.HandleObjectDespawned(msg);
        }

        [NetworkMessageHandler(MessageType.TumbleWeedState)]
        private static void HandleTumbleWeedState(SteamNetworkMessage message)
        {
            var msg = message.Deserialize<TumbleWeedStateMessage>();

            var go = Managers.MatchContext.Current?.SpawnedObjects.GetObject(msg.ObjectId);
            if (!go)
                return;

            go.transform.position = msg.Position;

            var tumbleWeed = go.GetComponent<InteractableTumbleWeed>();
            var rb = tumbleWeed?.rb;
            if (rb != null)
            {
                rb.position = msg.Position;
                rb.velocity = msg.Velocity;
            }
        }

        [NetworkMessageHandler(MessageType.DesertStormState)]
        private static void HandleDesertStormState(SteamNetworkMessage message)
        {
            var msg = message.Deserialize<DesertStormStateMessage>();

            var storm = EffectManager.Instance?.GetDesertStorm();
            if (storm == null)
            {
                ModLogger.Warning("[WorldSyncSystem] DesertStorm not found for storm state");
                return;
            }

            DesertStormPatches.SetApplyingNetworkStorm(true);
            try
            {
                if (msg.IsStart)
                    storm.FadeIn();
                else
                    storm.FadeOut();
            }
            finally
            {
                DesertStormPatches.SetApplyingNetworkStorm(false);
            }

            ModLogger.Msg($"[WorldSyncSystem] Desert storm {(msg.IsStart ? "started" : "stopped")} (host-authoritative)");
        }

        [NetworkMessageHandler(MessageType.DungeonTimerStarted)]
        private static void HandleDungeonTimerStarted(SteamNetworkMessage message)
        {
            var msg = message.Deserialize<DungeonTimerStartedMessage>();

            // Set this before starting the timer, or our GameManager.Update postfix sends the start
            // again.
            if (!DungeonSyncPatches.DungeonTimerSynced)
            {
                DungeonSyncPatches.SetDungeonTimerSynced(true);
                GameManager.Instance?.StartDungeonTimer();
                ModLogger.Msg("[WorldSyncSystem] Dungeon timer started from network");
            }

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
                SteamNetworkServer.Instance?.BroadcastMessageExcept(msg, message.SteamUserId);
        }
    }
}

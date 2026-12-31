
using Actors.Enemies;
using Assets.Scripts._Data.MapsAndStages;
using Assets.Scripts.Game.Spawning.New.Timelines;
using Assets.Scripts.Managers;
using Assets.Scripts.Game.Spawning.New;
using Assets.Scripts.Utility;
using Megabonk.BonkWithFriends.Managers.Enemies;
using Megabonk.BonkWithFriends.Managers;
using Megabonk.BonkWithFriends.Managers.Player;
using Megabonk.BonkWithFriends.MonoBehaviours.Player;
using Megabonk.BonkWithFriends.Networking.Messages;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Networking.Steam;
using Megabonk.BonkWithFriends.Player;
using Steamworks;


namespace Megabonk.BonkWithFriends.Networking.Handlers
{
    public static class WorldSystem
    {
        // The host started the match. Use the settings from this message, not our copy of the lobby
        // data, which can be behind. The host starts itself in
        // NetworkGameActionButtonsUi.StartMatch.
        [NetworkMessageHandler(MessageType.GameStarted)]
        private static void HandleGameStarted(SteamNetworkMessage steamNetworkMessage) {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
                return;

            var msg = steamNetworkMessage.Deserialize<GameStartedMessage>();

            ModLogger.Msg($"[Client] GameStarted — map={(EMap)msg.Map}, tier={msg.Tier}, seed={msg.Seed}, challenge='{msg.ChallengeName}'");

            Managers.ChestSharing.Configure(msg.SharedChests, msg.ChestPricePerExtraPlayer);
            Managers.EndlessRun.Configure(msg.Endless, (EMap)msg.Map);
            Managers.CoopChallenges.Configure(msg.CoopChallenge);
            Managers.SharedUnlocks.Apply(msg.Unlocks);
            MatchStarter.StartFromConfig((EMap)msg.Map, msg.Tier, msg.Seed, msg.ChallengeName);
        }

        [NetworkMessageHandler(MessageType.WaveCue)]
        private static void HandleWaveCue(SteamNetworkMessage message)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
                return;

            var msg = message.Deserialize<WaveCueMessage>();

            var waveType = (ETimelineEvent)msg.WaveType;

            if (waveType != ETimelineEvent.ESwarm)
                return;

            if (!EnemyManager.Instance || EnemyManager.Instance.summonerController == null)
            {
                ModLogger.Warning("[SummonerSystem] EnemyManager or SummonerController not available");
                return;
            }

            var timelineEvent = new TimelineEvent
            {
                duration = msg.Duration,
                enemies = new Il2CppSystem.Collections.Generic.List<EEnemy>(),
                eTimelineEvent = ETimelineEvent.ESwarm
            };

            EnemyManager.Instance.summonerController.EventSwarm(timelineEvent);

            ModLogger.Msg($"[SummonerSystem] Client triggered swarm event, duration: {msg.Duration}");
        }

        [NetworkMessageHandler(MessageType.WaveFinalCue)]
        private static void HandleWaveFinalCue(SteamNetworkMessage message)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
                return;

            var msg = message.Deserialize<WaveFinalCueMessage>();
            if (!EnemyMessageStamp.IsCurrent(msg.SessionId, msg.RoundId) ||
                !float.IsFinite(msg.StageTimer) || !float.IsFinite(msg.FinalSwarmTimer))
                return;

            if (!EnemyManager.Instance || EnemyManager.Instance.summonerController == null)
            {
                ModLogger.Warning("[SummonerSystem] EnemyManager or SummonerController not available");
                return;
            }

            var controller = EnemyManager.Instance.summonerController;
            bool wasStarted = controller.isFinalSwarmStarted;
            MyTime.stageTimer = msg.StageTimer;
            MyTime.finalSwarmTimer = msg.FinalSwarmTimer;
            controller.isFinalSwarmStarted = true;
            // HUD and music need this event, but clients must not create a ghost summoner for it.
            if (!wasStarted)
                SummonerController.A_FinalSwarmStarted?.Invoke();
            ModLogger.Diag($"[SwarmSync] Applied host final swarm; stageTimer={msg.StageTimer}, " +
                $"ghostTimer={msg.FinalSwarmTimer}, round={msg.RoundId}.");
        }

        [NetworkMessageHandler(MessageType.BossDied)]
        private static void HandleBossDied(SteamNetworkMessage message)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
                return;
            var msg = message.Deserialize<BossDiedMessage>();
            if (!EnemyMessageStamp.IsCurrent(msg.SessionId, msg.RoundId) || !float.IsFinite(msg.StageTimer))
                return;
            HarmonyPatches.UI.BossObjectiveSyncPatches.Receive(msg.IsOpeningPortal, msg.SessionId, msg.RoundId);
            var controller = EnemyManager.Instance?.summonerController;
            if (controller == null)
            {
                ModLogger.Warning($"[SwarmSync] Cannot apply boss death: summoner unavailable; round={msg.RoundId}.");
                return;
            }
            // Marks the boss as dead and stops the summoners. Doesn't fire the global boss-defeated
            // event.
            controller.OnBossDied(msg.IsOpeningPortal);
            MyTime.stageTimer = msg.StageTimer;
            ModLogger.Diag($"[SwarmSync] Applied host boss death; openingPortal={msg.IsOpeningPortal}, " +
                $"stageTimer={msg.StageTimer}, round={msg.RoundId}.");
        }

        [NetworkMessageHandler(MessageType.TimelineEvent)]
        private static void HandleTimelineEvent(SteamNetworkMessage message)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
                return;

            var msg = message.Deserialize<TimelineEventMessage>();

            ModLogger.Msg($"[SummonerSystem] Client received timeline event {msg.EventIndex}");
        }
    }
}

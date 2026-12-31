using HarmonyLib;
using UnityEngine;
using Assets.Scripts.Game.Spawning.New;
using Assets.Scripts.Game.Spawning.New.Timelines;
using Assets.Scripts.Actors.Enemies;
using Assets.Scripts.Utility;
using Megabonk.BonkWithFriends.Managers.Enemies;
using Megabonk.BonkWithFriends.Net;
using Megabonk.BonkWithFriends.Networking.Steam;
using Megabonk.BonkWithFriends.Networking.Messages.Server;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Spawning
{
    [HarmonyPatch]
    internal static class SummonerPatches
    {
        private static SummonerController _timelineController;
        private static int _lastBroadcastTimelineEvent = -1;
        private static SummonerController _finalSwarmBroadcastController;

        // Clients replay the spawner use for its visuals only. The host spawns the boss and its
        // spawn message brings the right ids.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(SummonerController), nameof(SummonerController.SpawnStageBoss))]
        private static bool SpawnStageBoss_ClientPrefix(
            ref Il2CppSystem.Collections.Generic.List<Enemy> __result)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
                return true;

            __result = new Il2CppSystem.Collections.Generic.List<Enemy>();
            return false;
        }

        internal static void ResetTimelineBroadcastState()
        {
            _timelineController = null;
            _lastBroadcastTimelineEvent = -1;
            _finalSwarmBroadcastController = null;
        }

        #region Block Client-Side Summoner Ticking

        [HarmonyPrefix]
        [HarmonyPatch(typeof(SummonerController), nameof(SummonerController.Tick))]
        private static bool BlockClientTick()
            => SteamNetworkLobbyManager.State != SteamNetworkLobbyState.Joined || SteamNetworkManager.Mode == SteamNetworkMode.Server;

        [HarmonyPrefix]
        [HarmonyPatch(typeof(SummonerController), nameof(SummonerController.TickTimeline))]
        private static bool BlockClientTimeline()
            => SteamNetworkLobbyManager.State != SteamNetworkLobbyState.Joined || SteamNetworkManager.Mode == SteamNetworkMode.Server;

        [HarmonyPostfix]
        [HarmonyPatch(typeof(SummonerController), nameof(SummonerController.TickTimeline))]
        private static void OnTimelineAdvanced(SummonerController __instance)
        {
            PublishFinalSwarmState(__instance);
            if (SteamNetworkLobbyManager.State != SteamNetworkLobbyState.Joined)
                return;
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return;

            int eventIndex = __instance.currentTimelineEvent;
            if (eventIndex < 0)
                return;

            if (_timelineController != __instance)
            {
                _timelineController = __instance;
                _lastBroadcastTimelineEvent = -1;
            }

            if (eventIndex == _lastBroadcastTimelineEvent)
                return;

            _lastBroadcastTimelineEvent = eventIndex;

            SteamNetworkServer.Instance?.BroadcastMessage(new TimelineEventMessage
            {
                EventIndex = eventIndex,
                HostTime = Time.time
            });

            ModLogger.Msg($"[SummonerPatches] Host timeline event {eventIndex}");
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(SummonerController), nameof(SummonerController.TryAddNewEnemyCard))]
        private static bool BlockClientAddCard()
            => SteamNetworkLobbyManager.State != SteamNetworkLobbyState.Joined || SteamNetworkManager.Mode == SteamNetworkMode.Server;

        [HarmonyPrefix]
        [HarmonyPatch(typeof(SummonerController), nameof(SummonerController.CanAddNewEnemyCard))]
        private static bool BlockClientCanAddCard(ref bool __result) {
            if (SteamNetworkLobbyManager.State != SteamNetworkLobbyState.Joined || SteamNetworkManager.Mode == SteamNetworkMode.Server)
                return true;

            __result = false;
            return false;
        }

        #endregion

        #region Timeline Event Broadcasting (Optional)

        // Host: timeline events are only UI and sound. Enemy spawns are sent separately.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(SummonerController), nameof(SummonerController.StartEvent))]
        private static void OnTimelineEvent(int eventIndex) {

            if (SteamNetworkLobbyManager.State != SteamNetworkLobbyState.Joined || SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return;


            SteamNetworkServer.Instance?.BroadcastMessage(new TimelineEventMessage() {
                EventIndex = eventIndex,
                HostTime = Time.time
            });

            ModLogger.Msg($"[MP Host] Timeline event {eventIndex} started");
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(SummonerController), nameof(SummonerController.EventSwarm))]
        private static void OnSwarmEvent(TimelineEvent timelineEvent)
        {
            if (SteamNetworkLobbyManager.State != SteamNetworkLobbyState.Joined)
                return;
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return;

            SteamNetworkServer.Instance?.BroadcastMessage(new WaveCueMessage
            {
                WaveType = (int)timelineEvent.eTimelineEvent,
                Duration = timelineEvent.duration
            });

            ModLogger.Msg($"[SummonerPatches] Host swarm event, duration: {timelineEvent.duration}");
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(SummonerController), nameof(SummonerController.StartFinalSwarm))]
        private static void OnFinalSwarm(SummonerController __instance) => PublishFinalSwarmState(__instance);

        [HarmonyPostfix]
        [HarmonyPatch(typeof(SummonerController), nameof(SummonerController.Tick))]
        private static void OnSummonerTicked(SummonerController __instance) => PublishFinalSwarmState(__instance);

        private static void PublishFinalSwarmState(SummonerController controller)
        {
            if (SteamNetworkLobbyManager.State != SteamNetworkLobbyState.Joined)
                return;
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return;
            // TickTimeline has an inlined StartFinalSwarm in 1.0.69, so check the flag as well as
            // the method.
            if (controller == null || !controller.isFinalSwarmStarted || _finalSwarmBroadcastController == controller)
                return;
            _finalSwarmBroadcastController = controller;
            SteamNetworkServer.Instance?.BroadcastMessage(new WaveFinalCueMessage {
                SessionId = EnemyMessageStamp.SessionId,
                RoundId = EnemyMessageStamp.RoundId,
                StageTimer = MyTime.stageTimer,
                FinalSwarmTimer = MyTime.finalSwarmTimer
            });
            ModLogger.Diag($"[SwarmSync] Host entered final swarm; stageTimer={MyTime.stageTimer}, " +
                $"ghostTimer={MyTime.finalSwarmTimer}, round={EnemyMessageStamp.RoundId}.");
        }

        #endregion

        #region Boss Lifecycle Events

        [HarmonyPostfix]
        [HarmonyPatch(typeof(SummonerController), nameof(SummonerController.OnBossDied))]
        private static void OnBossDied(bool __0)
        {
            // Also runs on clients, when the host tells them.
            Managers.CoopChallenges.OnStageBossDied();

            if (SteamNetworkLobbyManager.State != SteamNetworkLobbyState.Joined || SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return;


            SteamNetworkServer.Instance?.BroadcastMessage(new BossDiedMessage() {
                IsOpeningPortal = __0,
                HostTime = Time.time,
                SessionId = EnemyMessageStamp.SessionId,
                RoundId = EnemyMessageStamp.RoundId,
                StageTimer = MyTime.stageTimer
            });

            ModLogger.Diag($"[SwarmSync] Host boss defeated; openingPortal={__0}, " +
                $"stageTimer={MyTime.stageTimer}, round={EnemyMessageStamp.RoundId}.");
        }

        #endregion
    }
}

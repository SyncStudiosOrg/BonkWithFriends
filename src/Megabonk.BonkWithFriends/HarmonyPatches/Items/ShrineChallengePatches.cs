using System.Collections.Generic;
using HarmonyLib;
using Assets.Scripts.Actors.Enemies;
using Assets.Scripts.Inventory__Items__Pickups.Interactables;
using Megabonk.BonkWithFriends.Managers;
using Megabonk.BonkWithFriends.Managers.Enemies;
using Megabonk.BonkWithFriends.Networking.Messages;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Steam;
using UnityEngine;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Items
{
    // Only the host has the challenge enemies, so it decides when the shrine is cleared. Each
    // client then spawns its own chest, since vanilla's is only spawned locally (IDA).
    //
    // Vanilla tells every used shrine about every enemy death. On clients `enemies` is null or
    // empty, so EnemyDied would throw or hand out the chest right away.
    [HarmonyPatch(typeof(InteractableShrineChallenge))]
    internal static class ShrineChallengePatches
    {
        private static readonly HashSet<int> Completed = new();

        [HarmonyPrefix]
        [HarmonyPatch(nameof(InteractableShrineChallenge.EnemyDied))]
        private static bool EnemyDied_Prefix(InteractableShrineChallenge __instance, out bool __state)
        {
            __state = false;

            // Interact() sets `done` before creating `enemies`. If it stops in between, or a client
            // skipped it, vanilla would throw on every enemy death. This also happens after
            // leaving the lobby, so check it first.
            if (__instance.done && __instance.enemies == null)
                return false;

            if (SteamNetworkLobbyManager.State != SteamNetworkLobbyState.Joined)
                return true;

            // The host handles progress and reward. A client never has the challenge enemies.
            if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
                return false;

            __state = SteamNetworkManager.Mode == SteamNetworkMode.Server
                && __instance.done && !__instance.hasGivenReward;
            return true;
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(InteractableShrineChallenge.EnemyDied))]
        private static void EnemyDied_Postfix(InteractableShrineChallenge __instance, Enemy enemy, bool __state)
        {
            // Only the call that gave the reward broadcasts it.
            if (!__state || !__instance.hasGivenReward || !enemy)
                return;
            if (!EnemyMessageStamp.IsCurrent(EnemyMessageStamp.SessionId, EnemyMessageStamp.RoundId))
                return;
            if (MatchContext.Current?.SpawnedObjects.TryGetObjectId(__instance.gameObject, out int id) != true)
            {
                ModLogger.Warning("[ChallengeReward] Cleared host challenge shrine has no network ID; clients get no chest.");
                return;
            }
            if (!Completed.Add(id))
                return;

            var msg = new ChallengeShrineCompletedMessage
            {
                SessionId = EnemyMessageStamp.SessionId,
                RoundId = EnemyMessageStamp.RoundId,
                ShrineId = id,
                ChestPosition = enemy.GetCenterPosition()
            };
            SteamNetworkServer.Instance?.BroadcastMessage(msg);
            ModLogger.Diag($"[ChallengeReward] Host cleared challenge shrine and published reward; shrine={id}, chest={msg.ChestPosition}.");
        }

        [NetworkMessageHandler(MessageType.ChallengeShrineCompleted)]
        private static void Receive(SteamNetworkMessage message)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
                return;
            var msg = message.Deserialize<ChallengeShrineCompletedMessage>();
            if (!EnemyMessageStamp.IsCurrent(msg.SessionId, msg.RoundId) || msg.ShrineId < 0 || !Completed.Add(msg.ShrineId))
                return;

            var effects = EffectManager.Instance;
            if (effects && effects.openChestNormal)
                effects.SpawnChest(effects.openChestNormal, msg.ChestPosition);
            else
                ModLogger.Warning($"[ChallengeReward] No chest prefab available; shrine={msg.ShrineId} reward lost on this client.");

            // The shrine stays but can't be used again: `done` blocks interaction and
            // `hasGivenReward` turns EnemyDied off.
            var go = MatchContext.Current?.SpawnedObjects.GetObject(msg.ShrineId);
            var shrine = go ? go.GetComponentInChildren<InteractableShrineChallenge>(true) : null;
            if (shrine)
            {
                shrine.done = true;
                shrine.hasGivenReward = true;
            }

            // Counts for this client's shrine stats and quests
            // (TrackStats.OnChallengeShrineCompleted).
            InteractableShrineChallenge.A_Completed?.Invoke();
            ModLogger.Diag($"[ChallengeReward] Spawned client reward chest; shrine={msg.ShrineId}, chest={msg.ChestPosition}, replicaFound={shrine != null}.");
        }

        internal static void ClearState() => Completed.Clear();
    }
}

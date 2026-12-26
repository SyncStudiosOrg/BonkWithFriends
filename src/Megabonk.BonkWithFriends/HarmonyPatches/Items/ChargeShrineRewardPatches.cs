using System.Collections.Generic;
using Assets.Scripts.Actors.Player;
using Assets.Scripts.Inventory__Items__Pickups.Items;
using Assets.Scripts.Inventory__Items__Pickups.Items.ItemImplementations;
using Assets.Scripts.Inventory__Items__Pickups.Upgrades;
using Assets.Scripts.UI.InGame.Levelup;
using Assets.Scripts.UI.InGame.Rewards;
using Assets.Scripts.Utility;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Megabonk.BonkWithFriends.Managers;
using Megabonk.BonkWithFriends.Managers.Enemies;
using Megabonk.BonkWithFriends.Networking.Messages;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Steam;
using UnityEngine;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Items;

// When the host finishes a charge shrine, every player gets one reward.
[HarmonyPatch]
internal static class ChargeShrineRewardPatches
{
    private sealed class Reward
    {
        internal int ShrineId;
        internal bool Golden;
        internal float Due;
    }

    private static readonly HashSet<int> Completed = new();
    private static readonly Queue<Reward> Pending = new();
    // Only RandomStats entries need this. Vanilla only removes LevelUp entries at max level, so the
    // two queues stay in step.
    private static readonly Queue<Reward> QueuedContexts = new();
    private static Reward _active;

    internal static bool IsTransitioning =>
        Game.MapControllerPatches.IsNetworkLoading || PlayerSceneManager.HasPendingSceneLoad(out _) ||
        MatchContext.Current?.SpawnedObjects?.IsStageTransitionCommitted == true;

    [HarmonyPrefix]
    [HarmonyPatch(typeof(ChargeShrine), nameof(ChargeShrine.Complete))]
    private static void CompletePrefix(ChargeShrine __instance, out bool __state)
    {
        __state = SteamNetworkManager.Mode == SteamNetworkMode.Server && !__instance.completed;
        if (SteamNetworkManager.Mode != SteamNetworkMode.None)
            __instance.rewardGiven = true;
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(ChargeShrine), nameof(ChargeShrine.Complete))]
    private static void CompletePostfix(ChargeShrine __instance, bool __state)
    {
        if (!__state || !__instance.completed ||
            !EnemyMessageStamp.IsCurrent(EnemyMessageStamp.SessionId, EnemyMessageStamp.RoundId)) return;
        var objects = MatchContext.Current?.SpawnedObjects;
        if (objects?.TryGetObjectId(__instance.gameObject, out int id) != true)
        {
            ModLogger.Warning("[ChargeReward] Completed host shrine has no network ID; reward cannot be shared.");
            return;
        }
        var msg = new ChargeShrineCompletedMessage
        {
            SessionId = EnemyMessageStamp.SessionId, RoundId = EnemyMessageStamp.RoundId,
            ShrineId = id, Golden = __instance.isGolden
        };
        if (!Accept(msg)) return;
        SteamNetworkServer.Instance?.BroadcastMessage(msg);
        ModLogger.Diag($"[ChargeReward] Host completed shrine and published reward; shrine={id}, golden={msg.Golden}, round={msg.RoundId}.");
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(ChargeShrine), nameof(ChargeShrine.Update))]
    private static void UpdatePrefix(ChargeShrine __instance)
    {
        // Update has an inlined copy of Reward in game 1.0.69.
        if (SteamNetworkManager.Mode != SteamNetworkMode.None)
            __instance.rewardGiven = true;
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(ChargeShrine), nameof(ChargeShrine.Reward))]
    private static bool RewardPrefix() => SteamNetworkManager.Mode == SteamNetworkMode.None;

    [NetworkMessageHandler(MessageType.ChargeShrineCompleted)]
    private static void Receive(SteamNetworkMessage message)
    {
        if (SteamNetworkManager.Mode != SteamNetworkMode.Client) return;
        var msg = message.Deserialize<ChargeShrineCompletedMessage>();
        if (!Accept(msg)) return;
        // Our own charging may have finished this already. Don't play it twice.
        var go = MatchContext.Current?.SpawnedObjects.GetObject(msg.ShrineId);
        var shrine = go ? go.GetComponentInChildren<ChargeShrine>(true) : null;
        if (shrine)
        {
            shrine.isGolden = msg.Golden;
            shrine.rewardGiven = true;
            shrine.chargeProgress = 1f;
            if (!shrine.completed) shrine.Complete();
        }
        ModLogger.Diag($"[ChargeReward] Received host completion; shrine={msg.ShrineId}, golden={msg.Golden}, round={msg.RoundId}, replicaReady={shrine != null}.");
    }

    private static bool Accept(ChargeShrineCompletedMessage msg)
    {
        if (!EnemyMessageStamp.IsCurrent(msg.SessionId, msg.RoundId) || msg.ShrineId < 0 ||
            !Completed.Add(msg.ShrineId)) return false;
        Pending.Enqueue(new Reward { ShrineId = msg.ShrineId, Golden = msg.Golden, Due = MyTime.time + 0.5f });
        return true;
    }

    internal static void Tick()
    {
        if (Pending.Count == 0 || SteamNetworkManager.Mode == SteamNetworkMode.None || IsTransitioning) return;
        var encounters = UiManager.Instance?.encounterWindows;
        if (!encounters || !MyPlayer.Instance || MyTime.time < Pending.Peek().Due) return;
        // Use the native queue so rewards keep their order. Don't call AddEncounter: during crypt
        // and portal travel (isTeleporting) it puts them in nextMapQueue instead.
        var reward = Pending.Peek();
        QueuedContexts.Enqueue(reward);
        encounters.rewardQueue.Enqueue(EEncounter.RandomStats);
        Pending.Dequeue();
        ModLogger.Diag($"[ChargeReward] Enqueued reward; shrine={reward.ShrineId}, golden={reward.Golden}, queueDepth={encounters.rewardQueue.Count}, popupOpen={encounters.encounterInProgress}.");
        if (!encounters.encounterInProgress && !MyPlayer.Instance.IsDead()) encounters.PopReward();
    }

    internal static void TrackNativeEncounter(EEncounter type)
    {
        if (type != EEncounter.RandomStats) return;
        var shrine = ChargeShrine.lastRewardShrine;
        QueuedContexts.Enqueue(new Reward { Golden = shrine && shrine.isGolden });
    }

    internal static void PrepareOpen(EncounterWindows encounters)
    {
        _active = null;
        if (encounters.rewardQueue.Count == 0 || encounters.rewardQueue.Peek() != EEncounter.RandomStats) return;
        if (QueuedContexts.Count == 0)
        {
            ModLogger.Warning("[ChargeReward] RandomStats queue entry has no shrine context; using normal shrine rewards.");
            _active = new Reward();
        }
        else _active = QueuedContexts.Dequeue();
        ModLogger.Diag($"[ChargeReward] Opening queued reward; shrine={_active.ShrineId}, golden={_active.Golden}.");
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(EncounterData), nameof(EncounterData.GetOffers))]
    private static bool GetOffersPrefix(EncounterData __instance, ref Il2CppReferenceArray<EncounterOffer> __result)
    {
        if (SteamNetworkManager.Mode == SteamNetworkMode.None || _active == null ||
            __instance.encounterType != EEncounter.RandomStats) return true;
        // GetOffers reads one global lastRewardShrine. Use the queued values, but keep the player's
        // Wrench multiplier from when the popup opens.
        var offers = EncounterUtility.GetRandomStatOffers(3, _active.Golden, true).ToArray();
        var wrench = MyPlayer.Instance?.inventory?.itemInventory?.GetItem(EItem.Wrench)?.TryCast<ItemWrench>();
        if (wrench != null)
        {
            float multiplier = wrench.GetChargeRewardMultiplier();
            foreach (var offer in offers)
                foreach (var effect in offer.effects)
                    effect.statModifier.modification *= multiplier;
        }
        __result = new Il2CppReferenceArray<EncounterOffer>(offers.Length);
        for (int i = 0; i < offers.Length; i++) __result[i] = offers[i];
        return false;
    }

    internal static void ClearState()
    {
        Completed.Clear(); Pending.Clear(); QueuedContexts.Clear(); _active = null;
    }
}

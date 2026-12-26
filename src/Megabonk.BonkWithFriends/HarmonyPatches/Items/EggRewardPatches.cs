using System.Collections.Generic;
using Assets.Scripts.Actors.Enemies;
using Assets.Scripts.Inventory__Items__Pickups.Interactables;
using Assets.Scripts.Saves___Serialization.Progression.Unlocks;
using HarmonyLib;
using Megabonk.BonkWithFriends.Managers;
using Megabonk.BonkWithFriends.Managers.Enemies;
using Megabonk.BonkWithFriends.Networking.Messages;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Steam;
using UnityEngine;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Items;

// The egg spawns three frogs. When the last one is released, OnEnemyReleasedFromPool spawns a chest
// if `unlockAchievement` is already unlocked, or else unlocks it (IDA). Only the host runs
// Interact, so it broadcasts the result and each client applies the same rule to its own save.
[HarmonyPatch(typeof(InteractableEgg))]
internal static class EggRewardPatches
{
    private static readonly HashSet<int> Completed = new();

    [HarmonyPrefix]
    [HarmonyPatch(nameof(InteractableEgg.OnEnemyReleasedFromPool))]
    private static void OnEnemyReleasedFromPool_Prefix(InteractableEgg __instance, out bool __state)
    {
        var frogs = __instance.frogEnemies;
        __state = SteamNetworkManager.Mode == SteamNetworkMode.Server && frogs != null && frogs.Count > 0;
    }

    [HarmonyPostfix]
    [HarmonyPatch(nameof(InteractableEgg.OnEnemyReleasedFromPool))]
    private static void OnEnemyReleasedFromPool_Postfix(InteractableEgg __instance, Enemy enemy, bool __state)
    {
        // Only the release that emptied the frog list gives the reward.
        if (!__state || __instance.frogEnemies == null || __instance.frogEnemies.Count != 0 || !enemy)
            return;
        if (!EnemyMessageStamp.IsCurrent(EnemyMessageStamp.SessionId, EnemyMessageStamp.RoundId))
            return;
        if (!TryGetEggId(__instance, out int id))
        {
            ModLogger.Warning("[EggReward] Completed host egg has no network ID; clients get no reward.");
            return;
        }
        if (!Completed.Add(id))
            return;

        var msg = new EggCompletedMessage
        {
            SessionId = EnemyMessageStamp.SessionId,
            RoundId = EnemyMessageStamp.RoundId,
            EggId = id,
            ChestPosition = enemy.GetHeadPosition() + Vector3.up * 2f
        };
        SteamNetworkServer.Instance?.BroadcastMessage(msg);
        ModLogger.Diag($"[EggReward] Host egg frogs cleared; published reward; egg={id}, chest={msg.ChestPosition}.");
    }

    // HandleObjectUsed looks with GetComponentInChildren, so the registered object can be a parent
    // of the egg.
    private static bool TryGetEggId(InteractableEgg egg, out int id)
    {
        id = -1;
        var objects = MatchContext.Current?.SpawnedObjects;
        if (objects == null) return false;
        for (Transform current = egg.transform; current != null; current = current.parent)
            if (objects.TryGetObjectId(current.gameObject, out id))
                return true;
        return false;
    }

    [NetworkMessageHandler(MessageType.EggCompleted)]
    private static void Receive(SteamNetworkMessage message)
    {
        if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
            return;
        var msg = message.Deserialize<EggCompletedMessage>();
        if (!EnemyMessageStamp.IsCurrent(msg.SessionId, msg.RoundId) || msg.EggId < 0 || !Completed.Add(msg.EggId))
            return;

        var go = MatchContext.Current?.SpawnedObjects.GetObject(msg.EggId);
        var egg = go ? go.GetComponentInChildren<InteractableEgg>(true) : null;
        var achievement = egg ? egg.unlockAchievement : null;

        // Vanilla's rule on this client's save: the first clear unlocks, later ones give a chest.
        if (achievement != null && !MyAchievements.IsUnlocked(achievement))
        {
            MyAchievements.TryUnlock(achievement.internalName);
            ModLogger.Diag($"[EggReward] Host egg cleared; unlocked egg achievement on this client; egg={msg.EggId}.");
            return;
        }

        var effects = EffectManager.Instance;
        if (effects && effects.openChestNormal)
            effects.SpawnChest(effects.openChestNormal, msg.ChestPosition);
        else
            ModLogger.Warning($"[EggReward] No chest prefab available; egg={msg.EggId} reward lost on this client.");
        ModLogger.Diag($"[EggReward] Spawned client egg reward chest; egg={msg.EggId}, chest={msg.ChestPosition}, replicaFound={egg != null}.");
    }

    internal static void ClearState() => Completed.Clear();
}

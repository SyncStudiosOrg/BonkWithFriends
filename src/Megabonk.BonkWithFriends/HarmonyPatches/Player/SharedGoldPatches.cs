using Megabonk.BonkWithFriends.Steam;
using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using Megabonk.BonkWithFriends.Managers;
using Megabonk.BonkWithFriends.Managers.Enemies;
using Megabonk.BonkWithFriends.Networking.Messages;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Networking.Steam;
using Steamworks;
using UnityEngine;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Player;

[HarmonyPatch(typeof(PlayerInventory), nameof(PlayerInventory.ChangeGold))]
internal static class SharedGoldPatches
{
    private static readonly Dictionary<ulong, ulong> LastSequence = new();
    private static bool _applying;
    private static bool _scheduled;
    private static double _pending;
    private static uint _generation;
    private static ulong _sequence;
    private static PlayerInventory LocalInventory => MatchContext.Current?.LocalPlayer?._myPlayer?.inventory;

    [HarmonyPrefix]
    private static void Prefix(PlayerInventory __instance, out float __state)
    {
        __state = __instance.gold;
    }

    [HarmonyPostfix]
    private static void Postfix(PlayerInventory __instance, int amount, float __state)
    {
        if (_applying || amount <= 0 || SteamNetworkManager.Mode == SteamNetworkMode.None
            || MatchContext.Current?.GameState.State != GameLifecycleState.GameStarted)
            return;

        var local = LocalInventory;
        if (local == null || local.Pointer != __instance.Pointer
            || (SteamNetworkManager.Mode == SteamNetworkMode.Server && Preferences.LevelSync?.Value != true))
            return;

        // Share what was really earned after the collector's multiplier and cap. Spending, remote
        // inventories and shared gold don't count.
        float gain = __instance.gold - __state;
        if (!float.IsFinite(gain) || gain <= 0f)
            return;

        _pending += gain;
        if (!_scheduled)
        {
            _scheduled = true;
            CoroutineRunner.Start(FlushAfterDelay(_generation));
        }
    }

    private static IEnumerator FlushAfterDelay(uint generation)
    {
        yield return new WaitForSecondsRealtime(0.1f);
        if (generation != _generation)
            yield break;

        _scheduled = false;
        float gain = (float)Math.Min(_pending, 2147483520d);
        _pending = 0;
        if (gain <= 0 || EnemyMessageStamp.SessionId == 0 || EnemyMessageStamp.RoundId <= 0
            || MatchContext.Current?.GameState.State != GameLifecycleState.GameStarted)
            yield break;

        var msg = new GoldGainedMessage
        {
            SessionId = EnemyMessageStamp.SessionId,
            RoundId = EnemyMessageStamp.RoundId,
            Origin = LocalSteamIdentity.UserId.m_SteamID,
            Sequence = ++_sequence,
            Amount = gain
        };
        if (SteamNetworkManager.Mode == SteamNetworkMode.Server && Preferences.LevelSync?.Value == true)
            SteamNetworkServer.Instance?.BroadcastMessage(msg);
        else if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
            SteamNetworkClient.Instance?.SendMessage(msg);
    }

    [NetworkMessageHandler(MessageType.GoldGained)]
    private static void HandleGoldGained(SteamNetworkMessage message)
    {
        var msg = message.Deserialize<GoldGainedMessage>();
        if (!EnemyMessageStamp.IsCurrent(msg.SessionId, msg.RoundId)
            || MatchContext.Current?.GameState.State != GameLifecycleState.GameStarted
            || msg.Origin == 0 || msg.Sequence == 0 || !float.IsFinite(msg.Amount) || msg.Amount <= 0f)
            return;

        if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            msg.Origin = message.SteamUserId.m_SteamID;
        if (msg.Origin == LocalSteamIdentity.UserId.m_SteamID)
            return;
        if (LastSequence.TryGetValue(msg.Origin, out ulong last) && msg.Sequence <= last)
            return;
        LastSequence[msg.Origin] = msg.Sequence;

        // Only the host's setting matters.
        if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
        {
            if (Preferences.LevelSync?.Value != true)
                return;
            SteamNetworkServer.Instance?.BroadcastMessageExcept(msg, message.SteamUserId);
        }

        var inventory = LocalInventory;
        if (inventory == null)
        {
            ModLogger.Warning($"[GoldSync] Shared gain could not be applied: local inventory unavailable; origin={msg.Origin}, amount={msg.Amount}.");
            return;
        }

        bool cappedThisFrame = inventory.hasHitGoldCap;
        _applying = true;
        try
        {
            // ChangeGold applies GoldIncreaseMultiplier again (IDA). Add the gain directly, then
            // call ChangeGold(0) to update goldInt, the HUD and A_GoldChange. The cap is the
            // largest float below int.MaxValue.
            inventory._gold_k__BackingField = Mathf.Min(inventory.gold + msg.Amount, 2147483520f);
            inventory.hasHitGoldCap = false;
            inventory.ChangeGold(0);
        }
        finally
        {
            inventory.hasHitGoldCap = cappedThisFrame;
            _applying = false;
        }
        if (ModLogger.IsVerboseEnabled)
            ModLogger.Msg($"[GoldSync] Applied shared earned gold; origin={msg.Origin}, sequence={msg.Sequence}, amount={msg.Amount}, balance={inventory.gold}.");
    }

    internal static void ClearState()
    {
        _generation++;
        _scheduled = false;
        _pending = 0;
        _sequence = 0;
        _applying = false;
        LastSequence.Clear();
    }
}

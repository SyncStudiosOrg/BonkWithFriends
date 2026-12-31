using System;
using System.Collections.Generic;
using Assets.Scripts.Inventory__Items__Pickups;
using Assets.Scripts.Managers;
using Assets.Scripts.Utility;
using Megabonk.BonkWithFriends.Networking.Steam;
using Megabonk.BonkWithFriends.UI;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Managers;

// Sent as a number and saved by name in the quest file. Only add at the end.
internal enum CoopChallenge : byte
{
    None,
    OneFall,
    NoRevives,
    StayClose,
    GlassTeam,
    ThickSkin
}

// One extra rule for the whole run. The host picks it in the lobby and it can't change after the
// start. It's won when the last boss of the picked tier dies, like the game's own challenges. The
// silver is paid through TeamQuests.
internal static class CoopChallenges
{
    private const float DamageMultiplier = 3f;
    private const float HpMultiplier = 3f;
    private const float MaxDistance = 80f;
    private const float SecondsUntilDrain = 5f;
    private const float DrainPerSecond = 0.08f;

    private static readonly List<Player.RemotePlayerManager.PlayerTarget> Living = new();
    private static float _nextCheck;
    private static float _farSince = -1f;

    internal static CoopChallenge Current { get; private set; }

    internal static bool IsWon { get; private set; }

    internal static string Name(CoopChallenge challenge) => challenge switch
    {
        CoopChallenge.OneFall => "One Fall",
        CoopChallenge.NoRevives => "No Revives",
        CoopChallenge.StayClose => "Stay Close",
        CoopChallenge.GlassTeam => "Glass Team",
        CoopChallenge.ThickSkin => "Thick Skin",
        _ => "None"
    };

    internal static string Rule(CoopChallenge challenge) => challenge switch
    {
        CoopChallenge.OneFall => "The run ends as soon as one player dies",
        CoopChallenge.NoRevives => "Dead players only come back on the next stage",
        CoopChallenge.StayClose => "You lose health while you're far from your team",
        CoopChallenge.GlassTeam => "Enemies deal 3x damage",
        CoopChallenge.ThickSkin => "Enemies have 3x health",
        _ => ""
    };

    internal static CoopChallenge Parse(string text) =>
        byte.TryParse(text, out byte value) ? FromByte(value) : CoopChallenge.None;

    internal static CoopChallenge FromByte(byte value) =>
        value <= (byte)CoopChallenge.ThickSkin ? (CoopChallenge)value : CoopChallenge.None;

    internal static CoopChallenge Next(CoopChallenge challenge) => FromByte((byte)(challenge + 1));

    internal static void Configure(CoopChallenge challenge)
    {
        ClearState();
        Current = challenge;
        ModLogger.Diag($"[CoopChallenges] This run: {challenge}.");
    }

    internal static void ClearState()
    {
        Current = CoopChallenge.None;
        IsWon = false;
        _farSince = -1f;
    }

    internal static bool IsActive(CoopChallenge challenge) =>
        Current == challenge && SteamNetworkManager.Mode != SteamNetworkMode.None;

    // Runs on every peer when a stage boss is dead.
    internal static void OnStageBossDied()
    {
        if (Current != CoopChallenge.None && MapController.IsTierFinalStage())
            Win();
    }

    internal static void Win()
    {
        if (Current == CoopChallenge.None || IsWon || GameBalance.PlayerCount < 2)
            return;

        IsWon = true;
        ModLogger.Diag($"[CoopChallenges] Won {Current}.");
    }

    internal static void Tick()
    {
        if (Current == CoopChallenge.None)
            return;

        float now = Time.unscaledTime;
        if (now < _nextCheck)
            return;
        _nextCheck = now + 1f;

        if (SteamNetworkManager.Mode == SteamNetworkMode.None ||
            MatchContext.Current?.GameState.State != GameLifecycleState.GameStarted)
        {
            _farSince = -1f;
            return;
        }

        try
        {
            // The Ghost King isn't a stage boss for the summoner, so ask his room.
            if (!IsWon)
            {
                var rooms = RsgController.Instance;
                if (rooms && rooms.roomBoss && rooms.roomBoss.isBossDefeated)
                    OnStageBossDied();
            }

            if (Current == CoopChallenge.StayClose && !MyTime.paused)
                CheckDistance(now);
        }
        catch (Exception ex)
        {
            ModLogger.Warning("[CoopChallenges] Check failed.", ex);
        }
    }

    // Everyone checks themselves. It stops at 1 health, so it never kills on its own.
    private static void CheckDistance(float now)
    {
        var player = GameManager.Instance ? GameManager.Instance.player : null;
        var health = player ? player.inventory?.playerHealth : null;
        if (health == null || health.hp <= 0 || !IsFarFromTeam(player.transform.position))
        {
            _farSince = -1f;
            return;
        }

        if (_farSince < 0f)
        {
            _farSince = now;
            ToastNotification.Show("Stay Close: get back to your team!", SecondsUntilDrain);
            return;
        }

        if (now - _farSince < SecondsUntilDrain || health.hp <= 1)
            return;

        health.hp = Math.Max(1, health.hp - Math.Max(1, (int)(health.maxHp * DrainPerSecond)));
        // Redraws the health bar.
        PlayerHealth.A_OverhealUpdate?.Invoke(health);
    }

    // The last one alive has nobody to stay close to.
    private static bool IsFarFromTeam(Vector3 position)
    {
        MatchContext.Current.RemotePlayers.FillAllPlayerTargets(Living);
        int others = 0;
        foreach (var target in Living)
        {
            if (!target.Transform || target.Transform == GameManager.Instance.player.transform)
                continue;
            others++;
            if ((target.Transform.position - position).sqrMagnitude <= MaxDistance * MaxDistance)
                return false;
        }
        return others > 0;
    }

    // Damage is worked out by the player who gets hit.
    internal static void GetDamage_Postfix(ref float __result)
    {
        if (IsActive(CoopChallenge.GlassTeam))
            __result *= DamageMultiplier;
    }

    // Clients get enemy health from the host.
    internal static void GetHp_Postfix(ref float __result)
    {
        if (Current == CoopChallenge.ThickSkin && SteamNetworkManager.Mode == SteamNetworkMode.Server)
            __result *= HpMultiplier;
    }
}

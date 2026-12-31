using System;
using System.Collections.Generic;
using Assets.Scripts.Utility;
using Megabonk.BonkWithFriends.Networking.Messages;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Networking.Steam;
using Megabonk.BonkWithFriends.Steam;
using Megabonk.BonkWithFriends.UI;
using Steamworks;

namespace Megabonk.BonkWithFriends.Networking.Handlers;

internal enum LocalPauseSource
{
    PauseMenu,
    LevelUp,
    RewardQueue,
    Chest,
    Encounter
}

// Shares pauses during gameplay. The game stays paused until everyone who paused has released it.
// Loading and portal pauses aren't part of this.
internal static class PauseSyncSystem
{
    private const long DuplicateRequestRetryMilliseconds = 1000;

    private static readonly HashSet<ulong> PausedPlayers = new();
    private static readonly HashSet<LocalPauseSource> LocalPauseSources = new();
    private static bool _applyingNetworkState;
    private static bool? _lastLocalRequestState;
    private static long _lastLocalRequestTick;
    private static long _nextBlockedUnpauseLogTick;

    internal static bool IsApplyingNetworkState => _applyingNetworkState;

    internal static bool IsHostPauseSyncEnabled => Preferences.PauseSync?.Value == true;

    internal static bool IsLiveGameplay =>
        Managers.MatchContext.Current?.GameState.HasGameStarted == true;

    // On a client this is only true once the host accepted the pause.
    internal static bool IsLocalPlayerPausing =>
        PausedPlayers.Contains(LocalSteamIdentity.UserId.m_SteamID);

    internal static bool CanLocalPlayerUnpause()
    {
        if (_applyingNetworkState ||
            SteamNetworkManager.Mode == SteamNetworkMode.None ||
            !IsLiveGameplay)
        {
            return true;
        }

        // Keep the pause even if we're the only one. PopReward calls Unpause right after the
        // level-up screen opened, and allowing that would resume the host while clients stay
        // paused. Closing the UI releases it through SetLocalPauseSource.
        bool allowed = PausedPlayers.Count == 0;
        if (!allowed && Environment.TickCount64 >= _nextBlockedUnpauseLogTick)
        {
            _nextBlockedUnpauseLogTick = Environment.TickCount64 + 5000;
            ModLogger.Diag($"[PauseSync] Kept gameplay paused after an Unpause request; role={SteamNetworkManager.Mode}, owners=[{string.Join(", ", PausedPlayers)}], localSources=[{string.Join(", ", LocalPauseSources)}], paused={MyTime.paused}.");
        }
        return allowed;
    }

    // Which local menus are pausing. Others only hear about the first one opening and the last one
    // closing, so overlapping menus don't unpause too early.
    internal static void SetLocalPauseSource(LocalPauseSource source, bool isActive)
    {
        bool wasLocallyPaused = LocalPauseSources.Count > 0;
        bool changed = isActive
            ? LocalPauseSources.Add(source)
            : LocalPauseSources.Remove(source);

        if (!changed)
            return;

        bool isLocallyPaused = LocalPauseSources.Count > 0;
        ModLogger.Diag(
            $"[PauseSync] Local source {source} {(isActive ? "opened" : "closed")}; " +
            $"role={SteamNetworkManager.Mode}, activeSources=[{string.Join(", ", LocalPauseSources)}], paused={MyTime.paused}");

        if (wasLocallyPaused != isLocallyPaused)
            PublishLocalState(isLocallyPaused);
    }

    internal static void PublishLocalState(bool isPaused)
    {
        if (_applyingNetworkState ||
            SteamNetworkManager.Mode == SteamNetworkMode.None ||
            !IsLiveGameplay)
        {
            return;
        }

        ulong localSteamId = LocalSteamIdentity.UserId.m_SteamID;
        if (!ShouldPublishLocalState(localSteamId, isPaused))
            return;

        var pauseMessage = new PauseStateMessage
        {
            SteamUserId = localSteamId,
            IsPaused = isPaused
        };

        if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
        {
            if (!IsHostPauseSyncEnabled)
            {
                ModLogger.Msg($"[PauseSync] Local pause state was not broadcast because host PauseSync is disabled; requestedPause={isPaused}.");
                return;
            }

            if (ApplyPlayerState(localSteamId, isPaused))
                SteamNetworkServer.Instance?.BroadcastMessage(pauseMessage);
        }
        else
        {
            // Only the host knows if pause sync is on, so a client's pause waits for the host's
            // answer. Unpausing can happen right away.
            if (!isPaused)
                ApplyPlayerState(localSteamId, false);
            ModLogger.Diag($"[PauseSync] Sent local pause request to host; player={localSteamId}, requestedPause={isPaused}, paused={MyTime.paused}. Pause activation waits for host acceptance.");
            SteamNetworkClient.Instance?.SendMessage(pauseMessage);
        }
    }

    [NetworkMessageHandler(MessageType.PauseState)]
    private static void HandlePauseState(SteamNetworkMessage message)
    {
        var pauseMessage = message.Deserialize<PauseStateMessage>();

        // Don't trust the id in the message, use the sender's.
        if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            pauseMessage.SteamUserId = message.SteamUserId.m_SteamID;

        // A late message must not pause the lobby or a loading screen. Still remove the entry, but
        // leave loading's own pause alone.
        if (!IsLiveGameplay)
        {
            ModLogger.Msg($"[PauseSync] Received state outside live gameplay; player={pauseMessage.SteamUserId}, requestedPause={pauseMessage.IsPaused}. New pauses are ignored; releases only clear ownership.");
            if (!pauseMessage.IsPaused)
            {
                ApplyPlayerState(pauseMessage.SteamUserId, false, applyTime: false);

                if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
                    SteamNetworkServer.Instance?.BroadcastMessage(pauseMessage);
            }

            return;
        }

        if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
        {
            if (!IsHostPauseSyncEnabled)
            {
                ModLogger.Msg($"[PauseSync] Ignored client pause request because host PauseSync is disabled; player={pauseMessage.SteamUserId}, requestedPause={pauseMessage.IsPaused}.");
                return;
            }

            if (ApplyPlayerState(pauseMessage.SteamUserId, pauseMessage.IsPaused))
                SteamNetworkServer.Instance?.BroadcastMessage(pauseMessage);
        }
        else if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
        {
            ApplyPlayerState(pauseMessage.SteamUserId, pauseMessage.IsPaused);
        }
    }

    internal static void OnPlayerDisconnected(ulong steamUserId)
    {
        bool removed = PausedPlayers.Remove(steamUserId);
        if (removed)
        {
            ApplyAggregateState();
            RefreshPauseOwnerNotification();
            LogOwnerState("removed disconnected owner", steamUserId);
        }

        // Someone left. Tell the clients too, they may notice later than we do.
        if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
        {
            SteamNetworkServer.Instance?.BroadcastMessage(new PauseStateMessage
            {
                SteamUserId = steamUserId,
                IsPaused = false
            });
        }
    }

    internal static void OnHostOptionChanged(bool enabled)
    {
        if (SteamNetworkManager.Mode != SteamNetworkMode.Server || enabled)
            return;

        // The host turned the setting off. Release everything so nobody stays paused.
        foreach (ulong steamUserId in PausedPlayers)
        {
            SteamNetworkServer.Instance?.BroadcastMessage(new PauseStateMessage
            {
                SteamUserId = steamUserId,
                IsPaused = false
            });
        }

        Reset(restoreTime: true);
    }

    internal static void Reset(bool restoreTime)
    {
        PausedPlayers.Clear();
        LocalPauseSources.Clear();
        _lastLocalRequestState = null;
        _lastLocalRequestTick = 0;
        _nextBlockedUnpauseLogTick = 0;
        PauseOwnerNotification.Destroy();

        if (restoreTime && MyTime.paused)
            ApplyTimeState(false);
    }

    private static bool ShouldPublishLocalState(ulong localSteamId, bool isPaused)
    {
        long now = Environment.TickCount64;
        bool locallyConfirmed = PausedPlayers.Contains(localSteamId);

        // If we close the menu before the answer arrives, still send the release. Messages arrive
        // in order, so the host sees pause and then release.
        bool cancelsPendingPause = !isPaused && _lastLocalRequestState == true;
        if (locallyConfirmed == isPaused && !cancelsPendingPause)
        {
            _lastLocalRequestState = isPaused;
            _lastLocalRequestTick = now;
            return false;
        }

        // The game may call Pause again and again while we wait, so ask at most once per second.
        if (_lastLocalRequestState == isPaused &&
            now - _lastLocalRequestTick < DuplicateRequestRetryMilliseconds)
        {
            return false;
        }

        _lastLocalRequestState = isPaused;
        _lastLocalRequestTick = now;
        return true;
    }

    private static bool ApplyPlayerState(ulong steamUserId, bool isPaused, bool applyTime = true)
    {
        if (steamUserId == 0)
            return false;

        bool changed = isPaused
            ? PausedPlayers.Add(steamUserId)
            : PausedPlayers.Remove(steamUserId);

        if (!changed)
            return false;

        if (applyTime)
            ApplyAggregateState();
        RefreshPauseOwnerNotification();
        LogOwnerState(isPaused ? "added owner" : "removed owner", steamUserId);
        return true;
    }

    private static void LogOwnerState(string action, ulong steamUserId)
    {
        ModLogger.Diag(
            $"[PauseSync] {action} {steamUserId}; owners=[{string.Join(", ", PausedPlayers)}], " +
            $"role={SteamNetworkManager.Mode}, MyTime.paused={MyTime.paused}, physics={UnityEngine.Physics.simulationMode}");
    }

    private static void RefreshPauseOwnerNotification()
    {
        if (!IsLiveGameplay || SteamNetworkManager.Mode == SteamNetworkMode.None)
        {
            PauseOwnerNotification.Hide();
            return;
        }

        ulong localSteamId = LocalSteamIdentity.UserId.m_SteamID;
        var remoteOwnerNames = new List<string>();

        foreach (ulong pausedSteamId in PausedPlayers)
        {
            // You don't need a notice about your own pause. Others who paused are still shown.
            if (pausedSteamId == localSteamId)
                continue;

            string personaName = SteamPersonaNameCache.GetOrRequestName(new CSteamID(pausedSteamId));
            remoteOwnerNames.Add(
                string.IsNullOrWhiteSpace(personaName)
                    ? $"Player {pausedSteamId}"
                    : personaName);
        }

        if (remoteOwnerNames.Count == 0)
        {
            PauseOwnerNotification.Hide();
            return;
        }

        string owners = string.Join(", ", remoteOwnerNames);
        PauseOwnerNotification.Show(
            remoteOwnerNames.Count == 1
                ? $"Game paused by {owners}"
                : $"Game paused by: {owners}");
    }

    private static void ApplyAggregateState()
    {
        bool shouldPause = PausedPlayers.Count > 0;
        if (MyTime.paused == shouldPause)
            return;

        ApplyTimeState(shouldPause);
    }

    private static void ApplyTimeState(bool shouldPause)
    {
        _applyingNetworkState = true;
        bool wasPaused = MyTime.paused;
        try
        {
            if (shouldPause)
                MyTime.Pause();
            else
                MyTime.Unpause();
            ModLogger.Diag($"[PauseSync] Applied shared gameplay state; role={SteamNetworkManager.Mode}, requestedPause={shouldPause}, previousPause={wasPaused}, actualPause={MyTime.paused}, physics={UnityEngine.Physics.simulationMode}, owners={PausedPlayers.Count}.");
        }
        finally
        {
            _applyingNetworkState = false;
        }
    }
}

using System;
using System.Collections;
using System.Collections.Generic;
using Assets.Scripts.Managers;
using Megabonk.BonkWithFriends.Managers.Player;
using Megabonk.BonkWithFriends.Managers.Revive;
using Megabonk.BonkWithFriends.MonoBehaviours.Player;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Steam;
using Megabonk.BonkWithFriends.Steam;
using Rewired;
using Steamworks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Megabonk.BonkWithFriends.Managers.BossRally;

// If a living teammate is far away when a stage boss is summoned, the host delays
// InteractableBossSpawner.Interact with a countdown and far players can teleport over with a short
// invulnerability. Then the host calls vanilla Interact, and BossPortalAuthorityPatches syncs it as
// usual.
//
// Main thread only. Cleared every floor by MatchContext.
internal static class BossRallyManager
{
    // Players land in a ring around the spawner so they don't stack.
    private const float LandingRadius = 7f;
    private const float GroundProbeHeight = 40f;
    private const float GroundProbeDistance = 200f;
    private const float LandingLift = 2f;

    private sealed class PendingRally
    {
        public InteractableBossSpawner Spawner; // keeps the object alive so the pointer key stays valid
        public Coroutine Routine;
    }

    // Host: spawners counting down, by native pointer.
    private static readonly Dictionary<IntPtr, PendingRally> _pending = new();
    private static readonly List<NetworkedPlayer> _aliveScratch = new();

    private static Coroutine _promptRoutine;
    private static Coroutine _invulnerabilityRoutine;
    private static GameObject _promptRoot;
    private static TextMeshProUGUI _promptText;

    #region Host

    internal static bool IsPending(InteractableBossSpawner spawner) =>
        spawner != null && _pending.ContainsKey(spawner.Pointer);

    // Host: returns true if the caller should wait because a countdown started or is already
    // running.
    internal static bool TryDeferActivation(InteractableBossSpawner spawner, ulong summonerSteamId)
    {
        if (SteamNetworkManager.Mode != SteamNetworkMode.Server || spawner == null)
            return false;

        if (_pending.ContainsKey(spawner.Pointer))
        {
            ModLogger.Msg("[BossRally] Spawner already counting down; ignoring repeat summon");
            return true;
        }

        if (Preferences.BossRally?.Value != true)
            return false;

        float countdown = Mathf.Clamp(Preferences.BossRallyCountdownSeconds.Value, 1f, 15f);
        float minDistance = Mathf.Max(0f, Preferences.BossRallyDistance.Value);
        float invulnerability = Mathf.Clamp(Preferences.BossRallyInvincibilitySeconds.Value, 0f, 10f);

        var spawnerTransform = spawner.transform;
        Vector3 spawnerPos = spawnerTransform.position;
        if (!AnyLivingPlayerFartherThan(spawnerPos, minDistance))
            return false;

        int objectId = FindObjectId(spawnerTransform);
        var msg = new BossRallyMessage
        {
            ObjectId = objectId,
            SummonerSteamId = summonerSteamId,
            SpawnerPosition = spawnerPos,
            CountdownSeconds = countdown,
            MinDistance = minDistance,
            InvincibilitySeconds = invulnerability
        };

        var pending = new PendingRally { Spawner = spawner };
        _pending[spawner.Pointer] = pending;
        pending.Routine = CoroutineRunner.Start(HostCountdown(pending, countdown));

        SteamNetworkServer.Instance?.BroadcastMessage(msg);
        OnRallyStarted(msg); // the host is a player too

        ModLogger.Diag($"[BossRally] Boss {objectId} summoned by {summonerSteamId}; spawning in {countdown:F0}s (rally distance {minDistance:F0}).");
        return true;
    }

    private static bool AnyLivingPlayerFartherThan(Vector3 position, float distance)
    {
        float distanceSq = distance * distance;
        var ctx = MatchContext.Current;
        if (ctx == null)
            return false;

        var localPlayer = GameManager.Instance?.player;
        if (localPlayer && ctx.LocalPlayer?.LocalPlayerState.IsDead != true &&
            (localPlayer.transform.position - position).sqrMagnitude > distanceSq)
            return true;

        _aliveScratch.Clear();
        ctx.RemotePlayers?.FillAlivePlayers(_aliveScratch);
        try
        {
            for (int i = 0; i < _aliveScratch.Count; i++)
            {
                var remote = _aliveScratch[i];
                if (remote && (remote.transform.position - position).sqrMagnitude > distanceSq)
                    return true;
            }
        }
        finally
        {
            _aliveScratch.Clear();
        }
        return false;
    }

    private static int FindObjectId(Transform spawnerTransform)
    {
        var objects = MatchContext.Current?.SpawnedObjects;
        for (var current = spawnerTransform; current != null && objects != null; current = current.parent)
        {
            if (objects.TryGetObjectId(current.gameObject, out int id))
                return id;
        }
        return -1;
    }

    private static IEnumerator HostCountdown(PendingRally pending, float seconds)
    {
        // Scaled time, so pausing the game pauses the countdown.
        float remaining = seconds;
        while (remaining > 0f)
        {
            yield return null;
            remaining -= Time.deltaTime;
        }

        var spawner = pending.Spawner;
        if (spawner != null)
            _pending.Remove(spawner.Pointer);

        if (SteamNetworkManager.Mode != SteamNetworkMode.Server || spawner == null || !spawner)
        {
            ModLogger.Warning("[BossRally] Spawner gone before the countdown finished; boss not spawned");
            yield break;
        }

        if (spawner.bossEnemies != null)
            yield break; // something else already activated it

        try
        {
            // Vanilla spawn. The BossPortalAuthorityPatches postfix marks the portal and tells
            // every client.
            if (!spawner.Interact())
                ModLogger.Warning("[BossRally] Deferred boss spawner interaction failed");
        }
        catch (Exception ex)
        {
            ModLogger.Error("[BossRally] Deferred boss spawn threw", ex);
        }
    }

    #endregion

    #region All machines

    internal static void HandleRallyMessage(BossRallyMessage msg)
    {
        if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
            return;
        OnRallyStarted(msg);
    }

    private static void OnRallyStarted(BossRallyMessage msg)
    {
        var player = GameManager.Instance?.player;
        if (!player || MatchContext.Current?.LocalPlayer?.LocalPlayerState.IsDead == true)
            return;

        string summoner = SummonerName(msg.SummonerSteamId);
        float distance = Vector3.Distance(player.transform.position, msg.SpawnerPosition);
        if (distance <= msg.MinDistance)
        {
            UI.ToastNotification.Show($"{summoner} summoned the boss - it spawns in {msg.CountdownSeconds:F0}s", Mathf.Min(msg.CountdownSeconds, 4f));
            return;
        }

        StopPrompt();
        _promptRoutine = CoroutineRunner.Start(Prompt(msg, summoner, distance));
    }

    private static string SummonerName(ulong steamId)
    {
        if (steamId == LocalSteamIdentity.UserId.m_SteamID)
            return "You";
        try
        {
            string name = SteamFriends.GetFriendPersonaName(new CSteamID(steamId));
            if (!string.IsNullOrWhiteSpace(name))
                return name;
        }
        catch
        {
            // Steam isn't ready, keep going.
        }
        return "A teammate";
    }

    private static IEnumerator Prompt(BossRallyMessage msg, string summoner, float distance)
    {
        EnsurePromptUi();
        if (_promptRoot == null)
        {
            _promptRoutine = null;
            yield break;
        }

        _promptRoot.SetActive(true);
        string keyName = Preferences.BossRallyTeleportKey.Value == KeyCode.None
            ? "Y / Triangle"
            : $"{Preferences.BossRallyTeleportKey.Value} or Y / Triangle";

        float remaining = msg.CountdownSeconds;
        bool accepted = false;
        while (remaining > 0f)
        {
            if (!_promptText)
                break;

            _promptText.text =
                $"<b>{summoner} summoned the boss</b> ({distance:F0}m away)\n" +
                $"Press <color=#FFD54A>{keyName}</color> to teleport - spawning in {Mathf.CeilToInt(remaining)}s";

            if (TeleportPressed())
            {
                accepted = true;
                break;
            }

            yield return null;
            remaining -= Time.deltaTime;
        }

        HidePrompt();
        _promptRoutine = null;

        if (accepted)
            TeleportToBoss(msg, Mathf.Max(0f, remaining));
    }

    private static bool TeleportPressed()
    {
        try
        {
            if (Input.GetKeyDown(KeyCode.JoystickButton3))
                return true;
        }
        catch
        {
            // Legacy input isn't available, but the keyboard below still works.
        }

        var key = Preferences.BossRallyTeleportKey.Value;
        if (key == KeyCode.None)
            return false;
        try
        {
            // Same Rewired keyboard VoiceChatManager uses for its hotkeys.
            var keyboard = ReInput.players?.AllPlayers?[1]?.controllers?.Keyboard;
            return keyboard != null && keyboard.GetKeyDown(key);
        }
        catch
        {
            return false;
        }
    }

    private static void TeleportToBoss(BossRallyMessage msg, float secondsUntilSpawn)
    {
        var player = GameManager.Instance?.player;
        if (!player || MatchContext.Current?.LocalPlayer?.LocalPlayerState.IsDead == true)
            return;

        var movement = player.playerMovement;
        if (movement == null)
            return;

        Vector3 landing = FindLandingSpot(msg.SpawnerPosition, player.transform.position);
        try
        {
            movement.TeleportPlayer(landing);
        }
        catch (Exception ex)
        {
            ModLogger.Error("[BossRally] Teleport failed", ex);
            return;
        }

        Party.TeamQuests.OnRallyTeleport();
        StartInvulnerability(secondsUntilSpawn + msg.InvincibilitySeconds);
        ModLogger.Diag($"[BossRally] Teleported to boss {msg.ObjectId}; invulnerable for {secondsUntilSpawn + msg.InvincibilitySeconds:F1}s.");
    }

    private static Vector3 FindLandingSpot(Vector3 spawnerPos, Vector3 playerPos)
    {
        // Land on the side the player came from, or try a few other angles.
        Vector3 away = playerPos - spawnerPos;
        away.y = 0f;
        float baseAngle = away.sqrMagnitude > 0.01f ? Mathf.Atan2(away.z, away.x) : 0f;

        for (int i = 0; i < 8; i++)
        {
            float angle = baseAngle + i * (Mathf.PI / 4f);
            var candidate = spawnerPos + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * LandingRadius;
            if (ReviveShrineManager.TryFindGround(candidate + Vector3.up * GroundProbeHeight, GroundProbeDistance, out var ground))
                return ground + Vector3.up * LandingLift;
        }

        if (ReviveShrineManager.TryFindGround(spawnerPos + Vector3.up * GroundProbeHeight, GroundProbeDistance, out var below))
            return below + Vector3.up * LandingLift;

        return spawnerPos + Vector3.up * LandingLift;
    }

    private static void StartInvulnerability(float seconds)
    {
        if (seconds <= 0f)
            return;

        // PlayerInvulnerability ends this on its own. Don't use the game's isTeleporting, or a
        // level-up or chest earned now would wait until the next floor.
        PlayerInvulnerability.Grant(PlayerInvulnerability.Source.BossRally, seconds);

        if (_invulnerabilityRoutine != null)
            CoroutineRunner.Stop(_invulnerabilityRoutine);
        _invulnerabilityRoutine = CoroutineRunner.Start(InvulnerabilityPrompt());
    }

    private static IEnumerator InvulnerabilityPrompt()
    {
        while (GameManager.Instance?.player)
        {
            float remaining = PlayerInvulnerability.Remaining(PlayerInvulnerability.Source.BossRally);
            if (remaining <= 0f)
                break;

            if (EnsurePromptUi())
            {
                _promptRoot.SetActive(true);
                _promptText.text = $"Invulnerable for {remaining:F1}s";
            }

            yield return null;
        }

        HidePrompt();
        _invulnerabilityRoutine = null;

        if (GameManager.Instance?.player)
            UI.ToastNotification.Show("You are now vulnerable!", 1.5f);
    }

    #endregion

    #region UI

    private static bool EnsurePromptUi()
    {
        if (_promptRoot && _promptText)
            return true;

        var canvas = FindCanvas();
        if (canvas == null)
            return false;

        _promptRoot = new GameObject("BWF_BossRallyPrompt");
        _promptRoot.transform.SetParent(canvas.transform, false);
        var rect = _promptRoot.AddComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 0.72f);
        rect.anchorMax = new Vector2(0.5f, 0.72f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(720f, 90f);

        var bg = _promptRoot.AddComponent<Image>();
        bg.color = new Color(0.08f, 0.08f, 0.08f, 0.85f);
        bg.raycastTarget = false;

        var textGo = new GameObject("Text");
        textGo.transform.SetParent(_promptRoot.transform, false);
        var textRect = textGo.AddComponent<RectTransform>();
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = new Vector2(16f, 8f);
        textRect.offsetMax = new Vector2(-16f, -8f);

        _promptText = textGo.AddComponent<TextMeshProUGUI>();
        _promptText.alignment = TextAlignmentOptions.Center;
        _promptText.fontSize = 24f;
        _promptText.color = Color.white;
        _promptText.richText = true;
        _promptText.raycastTarget = false;

        _promptRoot.SetActive(false);
        return true;
    }

    private static Canvas FindCanvas()
    {
        var ui = GameObject.Find("UI");
        var canvas = ui ? ui.GetComponent<Canvas>() : null;
        return canvas ? canvas : UnityEngine.Object.FindObjectOfType<Canvas>();
    }

    private static void HidePrompt()
    {
        if (_promptRoot)
            _promptRoot.SetActive(false);
    }

    private static void StopPrompt()
    {
        if (_promptRoutine != null)
        {
            CoroutineRunner.Stop(_promptRoutine);
            _promptRoutine = null;
        }
        HidePrompt();
    }

    #endregion

    internal static void ClearState()
    {
        foreach (var pending in _pending.Values)
        {
            if (pending.Routine != null)
                CoroutineRunner.Stop(pending.Routine);
        }
        _pending.Clear();
        _aliveScratch.Clear();

        StopPrompt();
        if (_invulnerabilityRoutine != null)
        {
            CoroutineRunner.Stop(_invulnerabilityRoutine);
            _invulnerabilityRoutine = null;
        }
        PlayerInvulnerability.Cancel(PlayerInvulnerability.Source.BossRally);

        // The scene canvas owns this and destroys it with the scene.
        if (_promptRoot)
            UnityEngine.Object.Destroy(_promptRoot);
        _promptRoot = null;
        _promptText = null;
    }
}

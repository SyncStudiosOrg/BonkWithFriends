using System;
using Assets.Scripts.Managers;
using Assets.Scripts.UI.InGame.Levelup;
using Assets.Scripts.UI.InGame.Rewards;
using Megabonk.BonkWithFriends.Networking.Handlers;
using Megabonk.BonkWithFriends.Networking.Steam;
using TMPro;
using UnityEngine;

namespace Megabonk.BonkWithFriends.HarmonyPatches.UI;

// With pause sync on, an open reward holds everyone up. After 30 seconds we pick for the player.
// Once that has happened, their next rewards only get 5 seconds until they touch something again.
internal static class PickTimer
{
    private const float PickSeconds = 30f;
    private const float AwaySeconds = 5f;
    private const float RetrySeconds = 1f;
    // Opening a window frees the cursor, which moves it. Ignore that.
    private const float MouseSettleSeconds = 0.5f;
    private const int MaxAttempts = 3;

    private static bool _open;
    private static float _deadline;
    private static int _attempts;
    private static int _windowVersion;
    private static bool _away;
    private static Vector3? _restingMouse;
    private static float _mouseSettledAt;
    private static EEncounter _encounterType;

    private static TextMeshProUGUI _text;
    private static int _shownSeconds = -1;

    // A reward opened or its choices were re-rolled.
    internal static void Restart()
    {
        _open = true;
        _attempts = 0;
        _windowVersion++;
        _deadline = Time.unscaledTime + (_away ? AwaySeconds : PickSeconds);
        _restingMouse = null;
        _mouseSettledAt = Time.unscaledTime + MouseSettleSeconds;
    }

    // EncounterUi doesn't remember what it was opened for.
    internal static void SetEncounterType(EEncounter type) => _encounterType = type;

    internal static void WindowClosed()
    {
        _open = false;
        HideText();
    }

    internal static void ClearState()
    {
        WindowClosed();
        _away = false;
        _attempts = 0;
    }

    internal static void Tick()
    {
        if (_away && HasInput())
        {
            _away = false;
            if (_open && _attempts == 0)
                _deadline = Time.unscaledTime + PickSeconds;
        }

        if (!_open)
            return;

        var windows = UiManager.Instance != null ? UiManager.Instance.encounterWindows : null;
        if (SteamNetworkManager.Mode == SteamNetworkMode.None || !windows || !windows.encounterInProgress)
        {
            WindowClosed();
            return;
        }

        // Only when we're really holding up the others.
        if (!PauseSyncSystem.IsLocalPlayerPausing || Items.ChargeShrineRewardPatches.IsTransitioning)
        {
            HideText();
            return;
        }

        float remaining = _deadline - Time.unscaledTime;
        if (remaining > 0f)
        {
            ShowText(windows.transform, Mathf.CeilToInt(remaining));
            return;
        }

        PickNow(windows);
    }

    private static void PickNow(EncounterWindows windows)
    {
        int version = _windowVersion;
        _away = true;
        _attempts++;
        _deadline = Time.unscaledTime + RetrySeconds;

        try
        {
            if (_attempts > MaxAttempts)
            {
                ModLogger.Warning("[PickTimer] Could not pick a reward, closing the window instead.");
                windows.RewardFinished();
            }
            else
            {
                Pick(windows);
            }
        }
        catch (Exception ex)
        {
            ModLogger.Error("[PickTimer] Automatic pick failed.", ex);
        }

        // Unchanged means nothing was picked yet, so the next try follows in a second.
        if (version != _windowVersion || !_open)
            ModLogger.Msg("[PickTimer] Picked a reward for the player, they took too long.");
    }

    private static void Pick(EncounterWindows windows)
    {
        var active = windows.activeEncounterWindow;
        if (!active)
            return;

        var levelUp = active.TryCast<LevelupScreen>();
        if (levelUp != null)
        {
            PickUpgrade(levelUp);
            return;
        }

        var chest = active.TryCast<ChestWindowUi>();
        if (chest != null)
        {
            // The button appears once the item is known.
            if (chest.b_take && chest.b_take.gameObject.activeSelf)
                chest.TakeButton();
            return;
        }

        var encounter = active.TryCast<EncounterUi>();
        if (encounter != null)
        {
            PickOffer(encounter);
            return;
        }

        // Putting an item in the microwave uses it up, so leave.
        var microwave = active.TryCast<MicrowaveUi>();
        if (microwave != null)
            microwave.CloseScreen();
    }

    private static void PickUpgrade(LevelupScreen screen)
    {
        // The shady guy costs gold, don't spend it for them.
        if (screen.encounterType == EEncounter.ShadyGuy)
        {
            screen.Leave();
            return;
        }

        var picker = screen.upgradePicker;
        if (picker.banishMode)
            picker.StopBanishMode();

        foreach (var button in picker.buttons)
        {
            if (!button || !button.gameObject.activeSelf)
                continue;
            button.SelectUpgrade();
            return;
        }

        screen.Leave();
    }

    private static void PickOffer(EncounterUi window)
    {
        var offers = window.offers;
        int count = offers != null ? offers.Length : 0;

        // One past the last offer means decline. The other shrines have a downside, so only take
        // charge shrine rewards.
        int choice = count;
        if (_encounterType == EEncounter.RandomStats)
        {
            for (int i = 0; i < count; i++)
            {
                if (offers[i] == null || !offers[i].CanAccept(out _))
                    continue;
                choice = i;
                break;
            }
        }

        window.ChooseOffer(choice);
    }

    private static bool HasInput()
    {
        if (Input.anyKeyDown)
            return true;

        if (_open && Time.unscaledTime >= _mouseSettledAt)
        {
            _restingMouse ??= Input.mousePosition;
            if ((Input.mousePosition - _restingMouse.Value).sqrMagnitude > 25f)
                return true;
        }

        try
        {
            var player = MyInputManager.GetPlayer();
            return player != null && (player.GetAnyButtonDown() || player.GetAnyNegativeButtonDown());
        }
        catch
        {
            // Rewired isn't ready during some scene changes.
            return false;
        }
    }

    private static void ShowText(Transform parent, int seconds)
    {
        if (!_text)
        {
            var textObject = new GameObject("BWF_PickTimer");
            textObject.transform.SetParent(parent, false);
            _text = textObject.AddComponent<TextMeshProUGUI>();
            _text.fontSize = 24f;
            _text.alignment = TextAlignmentOptions.Left;
            _text.enableWordWrapping = false;
            _text.raycastTarget = false;
            // Right below the invulnerability countdown.
            var rect = _text.rectTransform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.zero;
            rect.pivot = Vector2.zero;
            rect.anchoredPosition = new Vector2(100f, 60f);
            rect.sizeDelta = new Vector2(500f, 36f);
            _shownSeconds = -1;
        }

        if (!_text.enabled)
            _text.enabled = true;
        if (_shownSeconds == seconds)
            return;

        _shownSeconds = seconds;
        _text.transform.SetAsLastSibling();
        _text.color = seconds <= 10 ? new Color(1f, 0.45f, 0.35f) : Color.white;
        _text.text = $"Automatic pick in {seconds}s";
    }

    private static void HideText()
    {
        _shownSeconds = -1;
        if (_text && _text.enabled)
            _text.enabled = false;
    }
}

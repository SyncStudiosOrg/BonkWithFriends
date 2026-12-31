using System;
using System.Collections;
using System.Collections.Generic;

using Assets.Scripts.UI;

using BepInEx.Configuration;

using HarmonyLib;
using Megabonk.BonkWithFriends.Managers.Party;

using Il2CppInterop.Runtime;

using TMPro;

using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Localization.Components;
using UnityEngine.UI;

namespace Megabonk.BonkWithFriends.UI;

// Adds a BWF section to the game's settings window. Uses the game's own prefabs so it looks the
// same and works with a controller. Their BetterSetting scripts are off, because we save to the
// BepInEx config.
[HarmonyPatch(typeof(Settings), "Start")]
internal static class ModSettingsUi
{
    private const string SettingsRootPath =
        "UI/Tabs/W_Settings/WindowLayers/Content/Settings/SettingsMask";
    private const string TabButtonGroupPath =
        "UI/Tabs/W_Settings/WindowLayers/TabButtons/ButtonGroups";

    private static readonly List<UnityAction> ButtonActions = new();
    private static readonly List<UnityAction<float>> SliderActions = new();

    private static readonly KeyCode[] PingKeyChoices =
    {
        KeyCode.None,
        KeyCode.Mouse2,
        KeyCode.Mouse3,
        KeyCode.Mouse4,
        KeyCode.G,
        KeyCode.H,
        KeyCode.Z,
        KeyCode.X,
        KeyCode.C,
        KeyCode.V,
        KeyCode.B,
    };

    private static readonly KeyCode[] VoiceKeyChoices =
    {
        KeyCode.None,
        KeyCode.V,
        KeyCode.B,
        KeyCode.C,
        KeyCode.X,
        KeyCode.Z,
        KeyCode.LeftAlt,
        KeyCode.LeftControl,
        KeyCode.LeftShift,
        KeyCode.CapsLock,
        KeyCode.F6,
        KeyCode.F7,
        KeyCode.F8,
        KeyCode.F9,
        KeyCode.F10,
        KeyCode.F11,
        KeyCode.F12,
        KeyCode.Mouse0,
        KeyCode.Mouse1,
        KeyCode.Mouse2,
        KeyCode.Mouse3,
        KeyCode.Mouse4
    };

    private static readonly List<(TeamQuests.Quest Quest, TMP_Text Text)> QuestTexts = new();
    private static GameObject _modContent;
    private static Transform _modSettingsContent;
    private static ScrollRect _modScrollRect;
    private static AutoScrollRect _modAutoScrollRect;

    [HarmonyPostfix]
    private static void Settings_Start_Postfix(Settings __instance)
    {
        try
        {
            Build(__instance);
        }
        catch (Exception ex)
        {
            ModLogger.Error("[ModSettingsUi] Failed to build the BWF settings section", ex);
        }
    }

    private static void Build(Settings settings)
    {
        if (settings == null || settings.otherContent == null || settings.enumPrefab == null ||
            settings.sliderPrefab == null || settings.headerPrefab == null)
        {
            ModLogger.Error("[ModSettingsUi] Native settings references were not ready");
            return;
        }

        Transform settingsRoot = GameObject.Find(SettingsRootPath)?.transform;
        if (settingsRoot == null)
            settingsRoot = settings.otherContent.parent;
        if (settingsRoot == null)
        {
            ModLogger.Error($"[ModSettingsUi] Could not find {SettingsRootPath}");
            return;
        }

        Transform otherPage = settingsRoot.Find("Other");
        if (otherPage == null)
        {
            // If the path above wasn't found, settingsRoot can be the page itself.
            var nativeScrollRect = settings.otherContent.GetComponentInParent<ScrollRect>(true);
            if (nativeScrollRect != null && nativeScrollRect.transform.parent != null)
            {
                otherPage = nativeScrollRect.transform;
                settingsRoot = otherPage.parent;
            }
        }

        if (otherPage == null)
        {
            ModLogger.Error("[ModSettingsUi] Could not find the native Other scroll page");
            return;
        }

        var existing = settingsRoot.Find("Mod");
        if (existing != null)
            UnityEngine.Object.DestroyImmediate(existing.gameObject);

        ButtonActions.Clear();
        SliderActions.Clear();

        _modContent = UnityEngine.Object.Instantiate(otherPage.gameObject, settingsRoot, false);
        _modContent.name = "Mod";
        _modContent.SetActive(false);
        _modContent.transform.SetAsLastSibling();

        _modScrollRect = _modContent.GetComponent<ScrollRect>() ??
            _modContent.GetComponentInChildren<ScrollRect>(true);
        if (_modScrollRect == null || _modScrollRect.content == null)
        {
            UnityEngine.Object.DestroyImmediate(_modContent);
            _modContent = null;
            ModLogger.Error("[ModSettingsUi] Cloned Other page has no configured ScrollRect");
            return;
        }

        _modSettingsContent = _modScrollRect.content;
        for (int i = _modSettingsContent.childCount - 1; i >= 0; i--)
            UnityEngine.Object.DestroyImmediate(_modSettingsContent.GetChild(i).gameObject);

        _modAutoScrollRect = _modContent.GetComponent<AutoScrollRect>() ??
            _modContent.GetComponentInChildren<AutoScrollRect>(true);
        if (_modAutoScrollRect == null)
        {
            UnityEngine.Object.DestroyImmediate(_modContent);
            _modContent = null;
            _modSettingsContent = null;
            _modScrollRect = null;
            ModLogger.Error("[ModSettingsUi] Cloned Other page has no AutoScrollRect");
            return;
        }

        _modAutoScrollRect.scrollRect = _modScrollRect;
        _modAutoScrollRect.viewport = _modScrollRect.viewport;
        _modAutoScrollRect.content = _modScrollRect.content;
        _modScrollRect.horizontal = false;
        _modScrollRect.vertical = true;
        _modScrollRect.verticalNormalizedPosition = 1f;

        AddHeader(settings, "Bonk With Friends");
        AddSlider(settings, "Maximum players", Preferences.MaxPlayers, 2, 16, 1, true);
        AddBool(settings, "Shared progress (level / gold)", Preferences.LevelSync);
        AddBool(settings, "Synchronize pauses", Preferences.PauseSync);
        AddSlider(settings, "Reward input grace (seconds)", Preferences.RewardInputGraceSeconds, 0f, 2f, 0.1f);
        AddChoice(settings, "Ping key", Preferences.PingKey, PingKeyChoices, FormatKeyCode);

        AddHeader(settings, "Boss rally");
        AddBool(settings, "Offer teleport to distant teammates", Preferences.BossRally);
        AddSlider(settings, "Rally distance", Preferences.BossRallyDistance, 50f, 1000f, 25f, true);
        AddSlider(settings, "Boss spawn countdown (seconds)", Preferences.BossRallyCountdownSeconds, 1f, 15f, 1f, true);
        AddSlider(settings, "Invulnerability after spawn (seconds)", Preferences.BossRallyInvincibilitySeconds, 0f, 10f, 0.5f);

        AddHeader(settings, "Party panel");
        AddBool(settings, "Show party panel", Preferences.PartyHud);
        AddSlider(settings, "Party panel size", Preferences.PartyHudScale, 0.6f, 1.6f, 0.05f);
        AddChoice(settings, "Party panel side", Preferences.PartyHudPosition,
            new[] { PartyHudSide.Left, PartyHudSide.Right },
            side => side == PartyHudSide.Left ? "Left" : "Right");

        AddHeader(settings, "Multiplayer balance");
        AddSlider(settings, "Enemy spawn multiplier", Preferences.EnemySpawnRate, 0.25f, 5f, 0.25f, false);
        AddSlider(settings, "Enemy health multiplier", Preferences.EnemyHpModifer, 0.25f, 10f, 0.25f, false);
        AddSlider(settings, "Enemy damage multiplier", Preferences.EnemyDmgModifer, 0.25f, 10f, 0.25f, false);
        AddSlider(settings, "Enemy speed multiplier", Preferences.EnemySpeedModifer, 0.25f, 5f, 0.25f, false);
        AddSlider(settings, "Enemy retarget interval", Preferences.EnemyRetargetInterval, 0f, 60f, 1f, true);
        AddBool(settings, "Player-count balancing", Preferences.PlayerCountBalance);
        AddBool(settings, "Chests open for everyone (next match)", Preferences.SharedChests);
        AddSlider(settings, "Chest price per extra player (next match)", Preferences.ChestPricePerExtraPlayer, 0f, 2f, 0.05f);
        AddBool(settings, "Share unlocks with the team (next match)", Preferences.SharedUnlocks);
        AddBool(settings, "Extra enemy health scaling", Preferences.EnemyHpPlayerScaling);

        AddHeader(settings, "Team quests");
        QuestTexts.Clear();
        foreach (var quest in TeamQuests.Quests)
            AddQuest(settings, quest);

        AddHeader(settings, "Co-op challenges");
        foreach (var challenge in TeamQuests.Challenges)
            AddQuest(settings, challenge);

        AddHeader(settings, "Host performance");
        AddBool(settings, "Budget ordinary enemy spawns", Preferences.HostEnemySpawnBudgeting);
        AddSlider(settings, "Enemy spawn attempts per frame", Preferences.HostEnemySpawnsPerFrame, 1f, 64f, 1f, true);
        AddSlider(settings, "Enemy spawn budget (milliseconds)", Preferences.HostEnemySpawnBudgetMs, 0.1f, 10f, 0.1f);

        AddHeader(settings, "Voice chat");
        AddBool(settings, "Voice chat enabled", Preferences.VoiceChatEnabled);
        AddChoice(settings, "Microphone mode", Preferences.VoiceMode,
            new[] { VoiceChatMode.OpenMic, VoiceChatMode.PushToTalk, VoiceChatMode.Disabled },
            mode => mode switch
            {
                VoiceChatMode.OpenMic => "Open mic",
                VoiceChatMode.PushToTalk => "Push to talk",
                _ => "Disabled"
            });
        AddChoice(settings, "Push-to-talk key", Preferences.VoicePushToTalkKey, VoiceKeyChoices,
            FormatKeyCode);
        AddChoice(settings, "Push-to-talk controller button", Preferences.VoicePushToTalkButton,
            (VoiceGamepadButton[])Enum.GetValues(typeof(VoiceGamepadButton)), FormatGamepadButton);
        AddChoice(settings, "Mute microphone key", Preferences.VoiceMuteSelfKey, VoiceKeyChoices,
            FormatKeyCode);
        AddBool(settings, "Microphone muted", Preferences.VoiceSelfMuted);
        AddSlider(settings, "Voice volume", Preferences.VoiceVolume, 0f, 4f, 0.1f);
        AddSlider(settings, "Full-volume distance", Preferences.VoiceProximityMinDistance, 0f, 50f, 1f, true);
        AddSlider(settings, "Silent distance", Preferences.VoiceProximityMaxDistance, 1f, 150f, 1f, true);

        AddHeader(settings, "Diagnostics");
        AddBool(settings, "Verbose logging", Preferences.VerboseLogging);
        AddBool(settings, "BepInEx console (next launch)", Preferences.BepInExConsole);

        if (!AddTabButton(settings, otherPage))
        {
            UnityEngine.Object.DestroyImmediate(_modContent);
            _modContent = null;
            _modSettingsContent = null;
            _modScrollRect = null;
            _modAutoScrollRect = null;
            return;
        }

        RefreshQuests();

        // Like the other pages, hidden until its tab is selected.
        _modContent.SetActive(false);

        Canvas.ForceUpdateCanvases();
        UiUtility.RebuildUi(_modSettingsContent);
        UiUtility.RebuildUi(settingsRoot);
        settings.settingsNav?.Refresh();
        settings.settingsWindow?.FindAllButtonsInWindow();

        ModLogger.Msg("[ModSettingsUi] Added BWF settings section");
    }

    private static Transform FindOtherTab(Transform root, Settings settings, Transform otherPage)
    {
        foreach (var tab in root.GetComponentsInChildren<MyButtonTabs>(true))
        {
            var content = tab.associatedContent;
            if (content != null && (content == settings.otherContent.gameObject || content == otherPage.gameObject))
                return tab.transform;
        }
        return null;
    }

    private static bool AddTabButton(Settings settings, Transform otherPage)
    {
        Transform buttonGroup = GameObject.Find(TabButtonGroupPath)?.transform;
        if (buttonGroup == null)
            buttonGroup = FindOtherTab(settings.transform.root, settings, otherPage)?.parent;
        if (buttonGroup == null)
        {
            ModLogger.Error($"[ModSettingsUi] Could not find {TabButtonGroupPath}");
            return false;
        }

        var existing = buttonGroup.Find("B_Mod");
        if (existing != null)
            UnityEngine.Object.DestroyImmediate(existing.gameObject);

        Transform otherButton = buttonGroup.Find("B_Other");
        if (otherButton == null)
            otherButton = FindOtherTab(buttonGroup, settings, otherPage);

        if (otherButton == null)
        {
            ModLogger.Error("[ModSettingsUi] Could not find the native Other tab button");
            return false;
        }

        var modButton = UnityEngine.Object.Instantiate(otherButton.gameObject, buttonGroup, false);
        modButton.name = "B_Mod";
        modButton.transform.SetAsLastSibling();
        DisableLocalization(modButton);

        var modTabs = modButton.GetComponent<MyButtonTabs>();
        if (modTabs == null)
        {
            UnityEngine.Object.DestroyImmediate(modButton);
            ModLogger.Error("[ModSettingsUi] Cloned Other button has no MyButtonTabs component");
            return false;
        }

        modTabs.associatedContent = _modContent;
        modTabs.selected = false;
        if (modTabs.background != null)
            modTabs.background.color = modTabs.defaultColor;

        var label = modButton.GetComponentInChildren<TextMeshProUGUI>(true);
        if (label != null)
            label.text = "Mod";

        var button = modButton.GetComponent<Button>();
        if (button != null)
        {
            UnityAction refreshAction = DelegateSupport.ConvertDelegate<UnityAction>(
                new Action(() => CoroutineRunner.Start(RefreshScrollAfterTabSelected())));
            ButtonActions.Add(refreshAction);
            button.onClick.AddListener(refreshAction);
        }

        modButton.SetActive(true);
        return true;
    }

    private static IEnumerator RefreshScrollAfterTabSelected()
    {
        yield return new WaitForEndOfFrame();

        if (_modContent == null || !_modContent.activeInHierarchy || _modSettingsContent == null)
            yield break;

        RefreshQuests();
        Canvas.ForceUpdateCanvases();
        LayoutRebuilder.ForceRebuildLayoutImmediate(_modSettingsContent.Cast<RectTransform>());
        _modAutoScrollRect?.ManualRefresh();
    }

    private static void AddHeader(Settings settings, string text)
    {
        var header = UnityEngine.Object.Instantiate(settings.headerPrefab, _modSettingsContent, false);
        header.name = $"Header_{SanitizeName(text)}";

        DisableLocalization(header);
        var headerScript = header.GetComponent<SettingsHeaderMonoObject>();
        if (headerScript != null)
            headerScript.enabled = false;

        var label = header.GetComponentInChildren<TextMeshProUGUI>(true);
        if (label != null)
            label.text = text;

        header.SetActive(true);
    }

    // A settings row without its buttons.
    private static void AddQuest(Settings settings, TeamQuests.Quest quest)
    {
        var row = UnityEngine.Object.Instantiate(settings.enumPrefab, _modSettingsContent, false);
        row.name = $"Quest_{quest.Id}";
        DisableLocalization(row);

        var enumSetting = row.GetComponent<EnumSetting>();
        if (enumSetting == null || enumSetting.settingName == null || enumSetting.valueText == null)
        {
            UnityEngine.Object.DestroyImmediate(row);
            ModLogger.Error($"[ModSettingsUi] Enum prefab is incomplete for quest '{quest.Id}'");
            return;
        }

        enumSetting.enabled = false;
        DisableNativeSettingButtons(row);
        SetInteractable(row, false);
        enumSetting.settingName.text = $"{quest.Text} ({quest.Silver} silver)";
        QuestTexts.Add((quest, enumSetting.valueText));
        row.SetActive(true);
    }

    private static void RefreshQuests()
    {
        foreach (var (quest, text) in QuestTexts)
            if (text)
                text.text = TeamQuests.IsDone(quest) ? "Done" : $"{TeamQuests.ProgressOf(quest):N0} / {quest.Target:N0}";
    }

    private static void AddBool(Settings settings, string label, ConfigEntry<bool> entry,
        bool interactable = true)
    {
        if (entry == null)
            return;

        AddChoice(settings, label, entry, new[] { false, true }, value => value ? "On" : "Off",
            interactable);
    }

    private static void AddChoice<T>(Settings settings, string label, ConfigEntry<T> entry,
        IReadOnlyList<T> choices, Func<T, string> format, bool interactable = true)
    {
        if (entry == null || choices == null || choices.Count == 0)
            return;

        var row = UnityEngine.Object.Instantiate(settings.enumPrefab, _modSettingsContent, false);
        row.name = $"Setting_{SanitizeName(label)}";
        DisableLocalization(row);

        var enumSetting = row.GetComponent<EnumSetting>();
        if (enumSetting == null)
        {
            UnityEngine.Object.DestroyImmediate(row);
            ModLogger.Error($"[ModSettingsUi] Enum prefab has no EnumSetting for '{label}'");
            return;
        }

        enumSetting.enabled = false;
        DisableNativeSettingButtons(row);
        if (enumSetting.settingName != null)
            enumSetting.settingName.text = interactable ? label : $"{label} (host only)";

        int index = IndexOf(choices, entry.Value);
        bool currentValueIsOutsideChoices = index < 0;
        if (currentValueIsOutsideChoices)
            index = 0;

        void RefreshValue()
        {
            if (enumSetting.valueText != null)
                enumSetting.valueText.text = currentValueIsOutsideChoices
                    ? format(entry.Value)
                    : format(choices[index]);
        }

        var buttons = row.GetComponentsInChildren<Button>(true);
        for (int i = 0; i < buttons.Length; i++)
        {
            var button = buttons[i];
            ClearEvent(button.onClick);

            int direction = buttons.Length > 1 && i == 0 ? -1 : 1;
            UnityAction action = DelegateSupport.ConvertDelegate<UnityAction>(new Action(() =>
            {
                if (currentValueIsOutsideChoices)
                {
                    index = direction < 0 ? choices.Count - 1 : 0;
                    currentValueIsOutsideChoices = false;
                }
                else
                {
                    index = (index + direction + choices.Count) % choices.Count;
                }
                entry.Value = choices[index];
                RefreshValue();
            }));
            ButtonActions.Add(action);
            button.onClick.AddListener(action);
        }

        SetInteractable(row, interactable);
        RefreshValue();
        row.SetActive(true);
    }

    private static void AddSlider(Settings settings, string label, ConfigEntry<int> entry, float min,
        float max, float increment, bool wholeNumbers = false, bool interactable = true)
    {
        if (entry == null)
            return;

        AddSlider(settings, label, min, max, increment, wholeNumbers, interactable,
            () => entry.Value,
            value => entry.Value = Mathf.RoundToInt(value));
    }

    private static void AddSlider(Settings settings, string label, ConfigEntry<float> entry, float min,
        float max, float increment, bool wholeNumbers = false, bool interactable = true)
    {
        if (entry == null)
            return;

        AddSlider(settings, label, min, max, increment, wholeNumbers, interactable,
            () => entry.Value,
            value => entry.Value = value);
    }

    private static void AddSlider(Settings settings, string label, float min, float max, float increment,
        bool wholeNumbers, bool interactable, Func<float> getValue, Action<float> setValue)
    {
        var row = UnityEngine.Object.Instantiate(settings.sliderPrefab, _modSettingsContent, false);
        row.name = $"Setting_{SanitizeName(label)}";
        DisableLocalization(row);

        var sliderSetting = row.GetComponent<SliderSetting>();
        if (sliderSetting == null || sliderSetting.slider == null)
        {
            UnityEngine.Object.DestroyImmediate(row);
            ModLogger.Error($"[ModSettingsUi] Slider prefab is incomplete for '{label}'");
            return;
        }

        sliderSetting.enabled = false;
        DisableNativeSettingButtons(row);
        if (sliderSetting.settingName != null)
            sliderSetting.settingName.text = interactable ? label : $"{label} (host only)";

        var slider = sliderSetting.slider;
        ClearEvent(slider.onValueChanged);
        slider.minValue = min;
        slider.maxValue = max;
        slider.wholeNumbers = wholeNumbers;

        float initialValue = Quantize(getValue(), min, max, increment, wholeNumbers);
        slider.SetValueWithoutNotify(initialValue);
        SetSliderText(sliderSetting, initialValue, wholeNumbers);

        UnityAction<float> action = DelegateSupport.ConvertDelegate<UnityAction<float>>(new Action<float>(rawValue =>
        {
            float value = Quantize(rawValue, min, max, increment, wholeNumbers);
            slider.SetValueWithoutNotify(value);
            setValue(value);
            SetSliderText(sliderSetting, value, wholeNumbers);
        }));
        SliderActions.Add(action);
        slider.onValueChanged.AddListener(action);

        if (sliderSetting.valueText != null)
            sliderSetting.valueText.interactable = false;

        SetInteractable(row, interactable);
        row.SetActive(true);
    }

    private static void DisableNativeSettingButtons(GameObject row)
    {
        var nativeButtons = row.GetComponentsInChildren<MyButtonSetting>(true);
        foreach (var nativeButton in nativeButtons)
            nativeButton.enabled = false;
    }

    private static void DisableLocalization(GameObject root)
    {
        var localizers = root.GetComponentsInChildren<LocalizeStringEvent>(true);
        foreach (var localizer in localizers)
            localizer.enabled = false;
    }

    private static void SetInteractable(GameObject root, bool interactable)
    {
        var selectables = root.GetComponentsInChildren<Selectable>(true);
        foreach (var selectable in selectables)
            selectable.interactable = interactable;
    }

    private static void SetSliderText(SliderSetting setting, float value, bool wholeNumbers)
    {
        if (setting.valueText != null)
            setting.valueText.text = wholeNumbers ? Mathf.RoundToInt(value).ToString() : value.ToString("0.##");
    }

    private static float Quantize(float value, float min, float max, float increment, bool wholeNumbers)
    {
        value = Mathf.Clamp(value, min, max);
        if (increment > 0f)
            value = Mathf.Round(value / increment) * increment;
        return wholeNumbers ? Mathf.Round(value) : value;
    }

    private static int IndexOf<T>(IReadOnlyList<T> values, T target)
    {
        var comparer = EqualityComparer<T>.Default;
        for (int i = 0; i < values.Count; i++)
        {
            if (comparer.Equals(values[i], target))
                return i;
        }
        return -1;
    }

    private static string FormatGamepadButton(VoiceGamepadButton button)
    {
        return button switch
        {
            VoiceGamepadButton.None => "Unbound",
            VoiceGamepadButton.LeftStickClick => "Left stick click",
            VoiceGamepadButton.RightStickClick => "Right stick click",
            VoiceGamepadButton.DPadUp => "D-pad up",
            VoiceGamepadButton.DPadDown => "D-pad down",
            VoiceGamepadButton.DPadLeft => "D-pad left",
            VoiceGamepadButton.DPadRight => "D-pad right",
            VoiceGamepadButton.LeftBumper => "Left bumper",
            VoiceGamepadButton.RightBumper => "Right bumper",
            VoiceGamepadButton.Back => "Back / Select",
            _ => button.ToString()
        };
    }

    private static string FormatKeyCode(KeyCode key)
    {
        return key switch
        {
            KeyCode.None => "Unbound",
            KeyCode.LeftAlt => "Left Alt",
            KeyCode.LeftControl => "Left Ctrl",
            KeyCode.LeftShift => "Left Shift",
            KeyCode.CapsLock => "Caps Lock",
            KeyCode.Mouse0 => "Mouse 1",
            KeyCode.Mouse1 => "Mouse 2",
            KeyCode.Mouse2 => "Middle mouse",
            KeyCode.Mouse3 => "Mouse 4",
            KeyCode.Mouse4 => "Mouse 5",
            _ => key.ToString()
        };
    }

    private static string SanitizeName(string value) =>
        value.Replace(" ", string.Empty).Replace("-", string.Empty);

    private static void ClearEvent(UnityEvent unityEvent)
    {
        unityEvent.RemoveAllListeners();
        for (int i = 0; i < unityEvent.GetPersistentEventCount(); i++)
            unityEvent.SetPersistentListenerState(i, UnityEventCallState.Off);
    }

    private static void ClearEvent(UnityEvent<float> unityEvent)
    {
        unityEvent.RemoveAllListeners();
        for (int i = 0; i < unityEvent.GetPersistentEventCount(); i++)
            unityEvent.SetPersistentListenerState(i, UnityEventCallState.Off);
    }
}

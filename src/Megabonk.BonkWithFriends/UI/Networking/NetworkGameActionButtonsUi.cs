using HarmonyLib;
using Assets.Scripts.UI;
using Il2CppInterop.Runtime.Injection;
using TMPro;
using Megabonk.BonkWithFriends.Networking.Steam;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Assets.Scripts._Data.MapsAndStages;
using Assets.Scripts.Game.Other;
using Assets.Scripts.Managers;
using Megabonk.BonkWithFriends.Managers;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Steam;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Megabonk.BonkWithFriends.UI.Networking;

[RegisterTypeInIl2Cpp]
public sealed class NetworkGameActionButtonsUi : MonoBehaviour {
    internal Window ParentWindow { get; set; }

    private Transform _characterSelectionButtonTransform;
    private GameObject _characterSelectionButtonGameObject;
    private Button _characterSelectionButton;
    private MyButtonNormal _characterSelectionMyButtonNormal;
    private UnityAction _onCharacterSelectionButtonClickedAction;

    private UnityAction _onCharacterSelectionConfirmClickedAction;
    private UnityAction _onCharacterSelectionBackClickedAction;

    private Transform _mapSelectionButtonTransform;
    private GameObject _mapSelectionButtonGameObject;
    private Button _mapSelectionButton;
    private MyButtonNormal _mapSelectionMyButtonNormal;
    private UnityAction _onMapSelectionButtonClickedAction;

    private UnityAction _onMapSelectionConfirmClickedAction;
    private UnityAction _onMapSelectionBackClickedAction;

    private Transform _readyButtonTransform;
    private GameObject _readyButtonGameObject;
    private Button _readyButton;
    private MyButtonNormal _readyMyButtonNormal;
    private UnityAction _onReadyButtonClickedAction;
    private TextMeshProUGUI _readybuttonTextTmp;

    private Button _endlessButton;
    private UnityAction _onEndlessButtonClickedAction;
    private TextMeshProUGUI _endlessButtonTextTmp;

    private Button _challengeButton;
    private UnityAction _onChallengeButtonClickedAction;
    private TextMeshProUGUI _challengeButtonTextTmp;
    private Managers.CoopChallenge _shownChallenge;

    private Button _goalsButton;
    private UnityAction _onGoalsButtonClickedAction;

    private Transform _backButtonTranform;
    private GameObject _backButtonGameObject;
    private Button _backButton;
    private MyButtonNormal _backButtonNormal;
    private UnityAction _onBackButtonClickedAction;

    private static HashSet<MethodInfo> _patchedMethods;

    private static MethodInfo _characterInfoUiOnCharacterSelectedMethodInfo;
    private static MethodInfo _onCharacterSelectedPostfixMethodInfo;
    private static HarmonyMethod _onCharacterSelectedPostfixHarmonyMethod;

    private bool _isStartMatchRunning = false;

    // The running StartMatch coroutine. Stop needs this exact handle.
    private Coroutine _startMatchCoroutine;

    // Debug: number of each StartMatch coroutine, so the log shows if an old one is still running.
    // That would call MapController.StartNewMap twice.
    private static int _startMatchSequence = 0;

    public NetworkGameActionButtonsUi(IntPtr intPtr) : base(intPtr) { }
    public NetworkGameActionButtonsUi() : base(ClassInjector.DerivedConstructorPointer<NetworkGameActionButtonsUi>()) => ClassInjector.DerivedConstructorBody(this);

    private void Awake() {
        _characterSelectionButtonTransform = transform.Find("B_CharacterSelection");
        _characterSelectionButtonGameObject = _characterSelectionButtonTransform.gameObject;
        _characterSelectionButton = _characterSelectionButtonGameObject.GetComponent<Button>();
        _characterSelectionMyButtonNormal = _characterSelectionButtonGameObject.AddComponent<MyButtonNormal>();
        CustomUiHelper.FixCustomMyButtonNormal(_characterSelectionMyButtonNormal);

        _mapSelectionButtonTransform = transform.Find("B_MapSelection");
        _mapSelectionButtonGameObject = _mapSelectionButtonTransform.gameObject;
        _mapSelectionButton = _mapSelectionButtonGameObject.GetComponent<Button>();
        _mapSelectionMyButtonNormal = _mapSelectionButtonGameObject.AddComponent<MyButtonNormal>();
        CustomUiHelper.FixCustomMyButtonNormal(_mapSelectionMyButtonNormal);

        _readyButtonTransform = transform.Find("B_Ready");
        _readyButtonGameObject = _readyButtonTransform.gameObject;
        _readyButton = _readyButtonGameObject.GetComponent<Button>();
        _readyMyButtonNormal = _readyButtonGameObject.AddComponent<MyButtonNormal>();
        CustomUiHelper.FixCustomMyButtonNormal(_readyMyButtonNormal);
        _readybuttonTextTmp = _readyButtonGameObject.GetComponentInChildren<TextMeshProUGUI>();

        // The match starts by itself once everyone is ready, so the bundle's Start button is free
        // for Endless.
        var endlessButtonGameObject = transform.Find("B_Start").gameObject;
        _endlessButton = endlessButtonGameObject.GetComponent<Button>();
        CustomUiHelper.FixCustomMyButtonNormal(endlessButtonGameObject.AddComponent<MyButtonNormal>());
        _endlessButtonTextTmp = endlessButtonGameObject.GetComponentInChildren<TextMeshProUGUI>();
        endlessButtonGameObject.SetActive(true);
        _challengeButton = AddButton(endlessButtonGameObject, "B_Challenge", out _challengeButtonTextTmp);
        _goalsButton = AddButton(endlessButtonGameObject, "B_Goals", out var goalsButtonTextTmp);
        if (goalsButtonTextTmp)
            goalsButtonTextTmp.text = "Challenges & Quests";

        _backButtonTranform = transform.Find("B_Back");
        _backButtonGameObject = _backButtonTranform.gameObject;
        _backButton = _backButtonGameObject.GetComponent<Button>();
        _backButtonNormal = _backButtonGameObject.AddComponent<MyButtonNormal>();
        CustomUiHelper.FixCustomMyButtonNormal(_backButtonNormal);

        _patchedMethods = new HashSet<MethodInfo>();

        _characterInfoUiOnCharacterSelectedMethodInfo = AccessTools.Method(typeof(CharacterInfoUI), nameof(CharacterInfoUI.OnCharacterSelected));
        _onCharacterSelectedPostfixMethodInfo = AccessTools.Method(typeof(NetworkGameActionButtonsUi), nameof(OnCharacterSelectedPostfix));
        _onCharacterSelectedPostfixHarmonyMethod = new HarmonyMethod(_onCharacterSelectedPostfixMethodInfo);
    }

    private void Start() {
        _onCharacterSelectionButtonClickedAction = (UnityAction)OnCharacterSelectionButtonClicked;
        _characterSelectionButton.onClick.AddListener(_onCharacterSelectionButtonClickedAction);

        _onCharacterSelectionConfirmClickedAction = (UnityAction)OnCharacterSelectionConfirmClicked;
        _onCharacterSelectionBackClickedAction = (UnityAction)OnCharacterSelectionBackClicked;

        _onMapSelectionButtonClickedAction = (UnityAction)OnMapSelectionButtonClicked;
        _mapSelectionButton.onClick.AddListener(_onMapSelectionButtonClickedAction);

        _onMapSelectionConfirmClickedAction = (UnityAction)OnMapSelectionConfirmClicked;
        _onMapSelectionBackClickedAction = (UnityAction)OnMapSelectionBackClicked;

        _onReadyButtonClickedAction = (UnityAction)OnReadyButtonClicked;
        _readyButton.onClick.AddListener(_onReadyButtonClickedAction);

        var steamNetworkLobbyMember = SteamNetworkLobby.Instance?.GetMember(BWFSteamManager.Instance.CurrentUserId);
        if (steamNetworkLobbyMember != null) {
            SetReadyButtonText(steamNetworkLobbyMember.IsReady);
        } else {
            SetReadyButtonText(false);
        }

        _onEndlessButtonClickedAction = (UnityAction)OnEndlessButtonClicked;
        _endlessButton.onClick.AddListener(_onEndlessButtonClickedAction);
        _onChallengeButtonClickedAction = (UnityAction)OnChallengeButtonClicked;
        _challengeButton.onClick.AddListener(_onChallengeButtonClickedAction);
        _onGoalsButtonClickedAction = (UnityAction)LobbyGoalsPanel.Toggle;
        _goalsButton.onClick.AddListener(_onGoalsButtonClickedAction);
        RefreshRunOptions();

        _onBackButtonClickedAction = (UnityAction)OnBackButtonClicked;
        _backButton.onClick.AddListener(_onBackButtonClickedAction);
    }

    private void OnCharacterSelectionButtonClicked() {

        var mainMenu = CustomUiManager.MainMenu;
        if (mainMenu == null)
            return;

        var tabCharactersGameObject = mainMenu.tabCharacters;
        var tabCharactersTransform = tabCharactersGameObject.transform;

        var charactersWindowTransform = tabCharactersTransform.Find("W_Character");
        var charactersWindowGameObject = charactersWindowTransform.gameObject;

        var characterMenu = charactersWindowGameObject.GetComponent<CharacterMenu>();

        var confirmMyButton = characterMenu.b_confirm;
        var confirmButtonGameObject = confirmMyButton.gameObject;
        var confirmButton = confirmButtonGameObject.GetComponent<Button>();

        var confirmButtonOnClickEvent = confirmButton.onClick;
        if (confirmButtonOnClickEvent.GetPersistentListenerState(0) != UnityEventCallState.Off) {
            confirmButtonOnClickEvent.SetPersistentListenerState(0, UnityEventCallState.Off);
        }

        confirmButtonOnClickEvent.AddListener(_onCharacterSelectionConfirmClickedAction);

        var backMyButton = characterMenu.b_back;
        var backButtonGameObject = backMyButton.gameObject;
        var backButton = backButtonGameObject.GetComponent<Button>();

        var backButtonOnClickEvent = backButton.onClick;
        if (backButtonOnClickEvent.GetPersistentListenerState(0) != UnityEventCallState.Off) {
            backButtonOnClickEvent.SetPersistentListenerState(0, UnityEventCallState.Off);
        }

        backButtonOnClickEvent.AddListener(_onCharacterSelectionBackClickedAction);

        mainMenu.GoToCharacterSelection();
    }

    private void OnCharacterSelectionConfirmClicked() {
        var mainMenu = CustomUiManager.MainMenu;
        if (mainMenu == null)
            return;

        var tabCharactersGameObject = mainMenu.tabCharacters;
        var tabCharactersTransform = tabCharactersGameObject.transform;

        var charactersWindowTransform = tabCharactersTransform.Find("W_Character");
        var charactersWindowGameObject = charactersWindowTransform.gameObject;

        var characterMenu = charactersWindowGameObject.GetComponent<CharacterMenu>();

        var confirmMyButton = characterMenu.b_confirm;
        var confirmButtonGameObject = confirmMyButton.gameObject;
        var confirmButton = confirmButtonGameObject.GetComponent<Button>();

        var confirmButtonOnClickEvent = confirmButton.onClick;
        if (confirmButtonOnClickEvent.GetPersistentListenerState(0) != UnityEventCallState.RuntimeOnly) {
            confirmButtonOnClickEvent.SetPersistentListenerState(0, UnityEventCallState.RuntimeOnly);
        }

        confirmButtonOnClickEvent.RemoveListener(_onCharacterSelectionConfirmClickedAction);

        if (SteamNetworkLobbyManager.State != SteamNetworkLobbyState.Joined)
            return;

        var selectedMyButtonCharacter = characterMenu.selectedButton;
        var characterData = selectedMyButtonCharacter.characterData;
        var selectedCharacter = characterData.eCharacter;

        SteamNetworkLobby.Instance?.MemberSetCharacter(selectedCharacter);

        var skinSelection = characterMenu.skinSelection;
        var skinIndex = skinSelection.currentlySelected;
        if (skinSelection.skins.Count >= skinIndex) {
            var skinData = skinSelection.skins[skinIndex];
            if (skinData != null) {
                var skinType = skinData.skinType;
                SteamNetworkLobby.Instance?.MemberSetSkinType(skinType);
            }
        }

        // The hat goes into the lobby member data like character and skin. Use the saved hat for
        // this character, the HatSelection patch keeps it up to date.
        try {
            var preferences = SaveManager.Instance?.config?.preferences;
            if (preferences != null) {
                var hat = preferences.GetCharacterHat(selectedCharacter);
                SteamNetworkLobby.Instance?.MemberSetHat(hat);
            }
        } catch (Exception ex) {
            ModLogger.Warning($"[NetworkGameActionButtonsUi] Failed to read saved hat.", ex);
        }

        CoroutineRunner.Start(DelayedOnCharacterSelectionConfirmClicked());
    }

    private IEnumerator DelayedOnCharacterSelectionConfirmClicked() {
        for (int i = 0; i < 2; i++) {
            yield return new WaitForEndOfFrame();

            NetworkLobbyUi.Instance?.GoToNetworkLobby();
        }
    }

    private void OnCharacterSelectionBackClicked() {
        var mainMenu = CustomUiManager.MainMenu;
        if (mainMenu == null)
            return;

        var tabCharactersGameObject = mainMenu.tabCharacters;
        var tabCharactersTransform = tabCharactersGameObject.transform;

        var charactersWindowTransform = tabCharactersTransform.Find("W_Character");
        var charactersWindowGameObject = charactersWindowTransform.gameObject;

        var characterMenu = charactersWindowGameObject.GetComponent<CharacterMenu>();

        var backMyButton = characterMenu.b_back;
        var backButtonGameObject = backMyButton.gameObject;
        var backButton = backButtonGameObject.GetComponent<Button>();

        var backButtonOnClickEvent = backButton.onClick;
        if (backButtonOnClickEvent.GetPersistentListenerState(0) != UnityEventCallState.RuntimeOnly) {
            backButtonOnClickEvent.SetPersistentListenerState(0, UnityEventCallState.RuntimeOnly);
        }

        backButtonOnClickEvent.RemoveListener(_onCharacterSelectionBackClickedAction);

        CoroutineRunner.Start(DelayedOnCharacterSelectionBackClicked());
    }

    private IEnumerator DelayedOnCharacterSelectionBackClicked() {
        for (int i = 0; i < 2; i++) {
            yield return new WaitForEndOfFrame();

            NetworkLobbyUi.Instance?.GoToNetworkLobby();
        }
    }

    private static void OnCharacterSelectedPostfix(CharacterInfoUI __instance, MyButtonCharacter btn) {
        if (SteamNetworkLobbyManager.State != SteamNetworkLobbyState.Joined)
            return;

        ModLogger.Msg($"[{nameof(OnCharacterSelectedPostfix)}] Selected char: {btn.characterData.eCharacter}");

    }

    private void OnMapSelectionButtonClicked()
    {
        if (SteamNetworkManager.Mode != SteamNetworkMode.Server) return;

        var mainMenu = CustomUiManager.MainMenu;
        if (mainMenu == null)
            return;

        var tabMapsGameObject = mainMenu.tabMaps;
        var tabMapsTransform = tabMapsGameObject.transform;

        var mapsAndStatsWindowTransform = tabMapsTransform.Find("Maps And Stats");
        var mapsAndStatsWindowGameObject = mapsAndStatsWindowTransform.gameObject;

        var mapSelectionUi = mapsAndStatsWindowGameObject.GetComponent<MapSelectionUi>();

        var confirmMyButton = mapSelectionUi.btnConfirm;
        var confirmButtonGameObject = confirmMyButton.gameObject;
        var confirmButton = confirmButtonGameObject.GetComponent<Button>();

        var confirmButtonOnClickEvent = confirmButton.onClick;
        if (confirmButtonOnClickEvent.GetPersistentListenerState(0) != UnityEventCallState.Off) {
            confirmButtonOnClickEvent.SetPersistentListenerState(0, UnityEventCallState.Off);
        }

        confirmButtonOnClickEvent.AddListener(_onMapSelectionConfirmClickedAction);

        var mapsWindowTransform = mapsAndStatsWindowTransform.Find("W_Maps");
        var mapsWindowHeaderTransform = mapsWindowTransform.Find("Header");
        var mapsWindowHeaderHeaderTransform = mapsWindowHeaderTransform.Find("Header");

        var backButtonTransform = mapsWindowHeaderHeaderTransform.Find("B_Back");
        var backButtonGameObject = backButtonTransform.gameObject;
        var backButton = backButtonGameObject.GetComponent<Button>();

        var backButtonOnClickEvent = backButton.onClick;
        if (backButtonOnClickEvent.GetPersistentListenerState(0) != UnityEventCallState.Off) {
            backButtonOnClickEvent.SetPersistentListenerState(0, UnityEventCallState.Off);
        }

        backButtonOnClickEvent.AddListener(_onMapSelectionBackClickedAction);

        mainMenu.GoToMapSelection();
    }

    private void OnMapSelectionConfirmClicked() {
        var mainMenu = CustomUiManager.MainMenu;
        if (mainMenu == null)
            return;

        var tabMapsGameObject = mainMenu.tabMaps;
        var tabMapsTransform = tabMapsGameObject.transform;

        var mapsAndStatsWindowTransform = tabMapsTransform.Find("Maps And Stats");
        var mapsAndStatsWindowGameObject = mapsAndStatsWindowTransform.gameObject;

        var mapSelectionUi = mapsAndStatsWindowGameObject.GetComponent<MapSelectionUi>();

        var confirmMyButton = mapSelectionUi.btnConfirm;
        var confirmButtonGameObject = confirmMyButton.gameObject;
        var confirmButton = confirmButtonGameObject.GetComponent<Button>();

        var confirmButtonOnClickEvent = confirmButton.onClick;
        if (confirmButtonOnClickEvent.GetPersistentListenerState(0) != UnityEventCallState.RuntimeOnly) {
            confirmButtonOnClickEvent.SetPersistentListenerState(0, UnityEventCallState.RuntimeOnly);
        }

        confirmButtonOnClickEvent.RemoveListener(_onMapSelectionConfirmClickedAction);

        if (SteamNetworkLobbyManager.State != SteamNetworkLobbyState.Joined)
            return;

        var isLobbyOwner = SteamNetworkLobby.Instance?.OwnedByUs() ?? false;
        if (!isLobbyOwner)
            return;

        var runConfig = mapSelectionUi.runConfig;
        var mapData = runConfig.mapData;
        var mapTierIndex = runConfig.mapTierIndex;
        var challenge = runConfig.challenge;

        SteamNetworkLobby.Instance?.SetMap(mapData.eMap);
        SteamNetworkLobby.Instance?.SetTier(mapTierIndex);
        SteamNetworkLobby.Instance?.SetChallenge(challenge);

        CoroutineRunner.Start(DelayedOnMapSelectionConfirmClicked());
    }

    private IEnumerator DelayedOnMapSelectionConfirmClicked() {
        yield return new WaitForEndOfFrame();

        NetworkLobbyUi.Instance?.GoToNetworkLobby();
    }

    private void OnMapSelectionBackClicked() {
        var mainMenu = CustomUiManager.MainMenu;
        if (mainMenu == null)
            return;

        var tabMapsGameObject = mainMenu.tabMaps;
        var tabMapsTransform = tabMapsGameObject.transform;

        var mapsAndStatsWindowTransform = tabMapsTransform.Find("Maps And Stats");
        var mapsAndStatsWindowGameObject = mapsAndStatsWindowTransform.gameObject;

        var mapsWindowTransform = mapsAndStatsWindowTransform.Find("W_Maps");
        var mapsWindowHeaderTransform = mapsWindowTransform.Find("Header");
        var mapsWindowHeaderHeaderTransform = mapsWindowHeaderTransform.Find("Header");

        var backButtonTransform = mapsWindowHeaderHeaderTransform.Find("B_Back");
        var backButtonGameObject = backButtonTransform.gameObject;
        var backButton = backButtonGameObject.GetComponent<Button>();

        var backButtonOnClickEvent = backButton.onClick;
        if (backButtonOnClickEvent.GetPersistentListenerState(0) != UnityEventCallState.RuntimeOnly) {
            backButtonOnClickEvent.SetPersistentListenerState(0, UnityEventCallState.RuntimeOnly);
        }

        backButtonOnClickEvent.RemoveListener(_onMapSelectionBackClickedAction);

        CoroutineRunner.Start(DelayedOnMapSelectionBackClicked());
    }

    private IEnumerator DelayedOnMapSelectionBackClicked() {
        yield return new WaitForEndOfFrame();

        NetworkLobbyUi.Instance?.GoToNetworkLobby();
    }

    private void OnEndlessButtonClicked() {
        var lobby = SteamNetworkLobby.Instance;
        if (lobby == null || !lobby.OwnedByUs())
            return;

        bool endless = !lobby.Endless;
        lobby.SetEndless(endless);
        // Remembered for the next lobby.
        Preferences.EndlessRun.Value = endless;
        RefreshRunOptions();

        if (endless && !IsEndlessMap(lobby.Map))
            ToastNotification.Show("Endless needs Forest or Desert", 3f);
    }

    // Everyone sees it, only the host can change it.
    internal void RefreshRunOptions() {
        if (!_endlessButton)
            return;

        var lobby = SteamNetworkLobby.Instance;
        _endlessButton.interactable = lobby?.OwnedByUs() ?? false;
        if (_endlessButtonTextTmp)
            _endlessButtonTextTmp.text = lobby?.Endless == true ? "Endless: On" : "Endless: Off";

        var challenge = lobby?.CoopChallenge ?? Managers.CoopChallenge.None;
        _challengeButton.interactable = _endlessButton.interactable;
        if (_challengeButtonTextTmp)
            _challengeButtonTextTmp.text = $"Challenge: {Managers.CoopChallenges.Name(challenge)}";

        // The button has no room for the rule.
        if (challenge == _shownChallenge || !gameObject.activeInHierarchy)
            return;
        if (challenge != Managers.CoopChallenge.None)
            ToastNotification.Show($"{Managers.CoopChallenges.Name(challenge)}: {Managers.CoopChallenges.Rule(challenge)}", 5f);
        _shownChallenge = challenge;
    }

    // The bundle has no buttons for these. Copy the Endless one, put it above Back, and make room for
    // the extra row by moving Back down and growing the panel.
    private Button AddButton(GameObject endlessButton, string buttonName, out TextMeshProUGUI text) {
        var copy = Instantiate(endlessButton, transform, false);
        copy.name = buttonName;
        text = copy.GetComponentInChildren<TextMeshProUGUI>();
        if (text) {
            text.enableAutoSizing = true;
            text.fontSizeMin = 12f;
            text.fontSizeMax = text.fontSize;
            text.enableWordWrapping = false;
        }

        var row = endlessButton.GetComponent<RectTransform>().anchoredPosition
                  - _readyButtonGameObject.GetComponent<RectTransform>().anchoredPosition;
        var back = transform.Find("B_Back").GetComponent<RectTransform>();
        copy.GetComponent<RectTransform>().anchoredPosition = back.anchoredPosition;
        copy.transform.SetSiblingIndex(back.GetSiblingIndex());
        back.anchoredPosition += row;

        var panel = GetComponent<RectTransform>();
        panel.sizeDelta += new Vector2(0f, Mathf.Abs(row.y));
        return copy.GetComponent<Button>();
    }

    private void OnChallengeButtonClicked() {
        var lobby = SteamNetworkLobby.Instance;
        if (lobby == null || !lobby.OwnedByUs())
            return;

        lobby.SetCoopChallenge(Managers.CoopChallenges.Next(lobby.CoopChallenge));
        NetworkLobbyWindowUi.Instance?.RefreshRunOptions();
    }

    private static bool IsEndlessMap(EMap map) => map == EMap.None || Managers.EndlessRun.Supports(map);

    private void OnReadyButtonClicked() {
        var steamNetworkLobbyMember = SteamNetworkLobby.Instance.GetMember(BWFSteamManager.Instance.CurrentUserId);
        if (steamNetworkLobbyMember == null)
            return;

        var newIsReady = !steamNetworkLobbyMember.IsReady;

        if (newIsReady) {
            var validationError = ValidateCanReady(steamNetworkLobbyMember);
            if (!string.IsNullOrEmpty(validationError)) {
                ToastNotification.Show(validationError, 3f);
                return;
            }
        }

        if (newIsReady)
            Managers.SharedUnlocks.SendLocal();
        SteamNetworkLobby.Instance?.MemberSetReady(newIsReady);

        SetReadyButtonText(newIsReady);

        // Only the host waits for everyone and starts. Clients start when GameStartedMessage
        // arrives, because their lobby data can be out of date.
        if ((SteamNetworkLobby.Instance?.OwnedByUs() ?? false) && !_isStartMatchRunning) {
           _startMatchCoroutine = CoroutineRunner.Start(StartMatch());
        }
    }

    // Returns null if they can ready up, or why not.
    private string ValidateCanReady(SteamNetworkLobbyMember member) {

        if (!member.HasSelectedCharacter) {
            return "Please select a character first";
        }

        var isHost = SteamNetworkLobby.Instance?.OwnedByUs() ?? false;
        if (isHost) {
            if (SteamNetworkLobby.Instance.Map == EMap.None) {
                return "Please select a map first";
            }
            if (SteamNetworkLobby.Instance.Endless && !IsEndlessMap(SteamNetworkLobby.Instance.Map)) {
                return "Endless needs Forest or Desert. Pick another map or turn it off.";
            }
        }

        return null;
    }

    private IEnumerator StartMatch()
    {
        _isStartMatchRunning = true;
        int diagId = ++_startMatchSequence;
        ModLogger.Msg($"[StartMatch#{diagId}] coroutine started (lobby={(SteamNetworkLobby.Instance != null ? SteamNetworkLobby.Instance.LobbyId.ToString() : "null")}, mode={SteamNetworkManager.Mode})");

        try
        {
            if (SteamNetworkLobby.Instance == null || SteamNetworkLobbyManager.State != SteamNetworkLobbyState.Joined)
            {
                ModLogger.Msg($"[StartMatch#{diagId}] coroutine stopped - lobby closed");
                yield break;
            }

            int waitTicks = 0;
            while (true)
            {
                if (diagId != _startMatchSequence)
                {
                    ModLogger.Msg($"[StartMatch#{diagId}] stopped because a newer start-wait generation superseded it");
                    yield break;
                }

                var waitingLobby = SteamNetworkLobby.Instance;
                if (waitingLobby == null
                    || SteamNetworkLobbyManager.State != SteamNetworkLobbyState.Joined
                    || !waitingLobby.OwnedByUs())
                {
                    ModLogger.Msg($"[StartMatch#{diagId}] stopped while waiting — lobby closed or ownership changed");
                    yield break;
                }

                int memberCount = waitingLobby.MemberCount;
                int connectedPeers = SteamNetworkServer.Instance?.ConnectedPeerCount ?? 0;
                bool allMembersReady = waitingLobby.AreAllMembersReady();
                bool allMembersConnected = connectedPeers >= Math.Max(0, memberCount - 1);

                if (memberCount >= 2 && allMembersReady && allMembersConnected)
                    break;

                // Every 5s or so. If an id still logs this after its lobby is gone, the coroutine
                // wasn't stopped.
                if (++waitTicks % 50 == 0)
                {
                    ModLogger.Msg(
                        $"[StartMatch#{diagId}] still waiting ({waitTicks / 10}s) — " +
                        $"members={memberCount}, connectedPeers={connectedPeers}, allReady={allMembersReady}, " +
                        $"lobbyState={SteamNetworkLobbyManager.State}");
                }
                yield return new WaitForSecondsRealtime(0.1f);
            }

            yield return null;

            var lobby = SteamNetworkLobby.Instance;
            if (diagId != _startMatchSequence
                || SteamNetworkManager.Mode != SteamNetworkMode.Server
                || lobby == null
                || SteamNetworkLobbyManager.State != SteamNetworkLobbyState.Joined
                || !lobby.OwnedByUs())
            {
                ModLogger.Error($"[StartMatch#{diagId}] ready condition changed before start (mode={SteamNetworkManager.Mode}) — aborting start.");
                yield break;
            }

            // The host's own lobby data is always up to date.
            var eMap = lobby.Map;
            var tierIdx = lobby.Tier;
            var seed = lobby.Seed;
            var challengeName = lobby.ChallengeName;

            lobby.LobbyType = SteamNetworkLobbyType.Private;
            // Remove the lobby from Quickplay so nobody joins mid-run.
            lobby.MarkQuickplayStarted();
            lobby.SetJoinable(false);

            // Clients start with exactly these settings (WorldSystem.HandleGameStarted). Chest
            // sharing stays the same for the whole match.
            Managers.ChestSharing.Configure(Preferences.SharedChests.Value, Preferences.ChestPricePerExtraPlayer.Value);
            Managers.EndlessRun.Configure(lobby.Endless, eMap);
            Managers.CoopChallenges.Configure(lobby.CoopChallenge);
            var teamUnlocks = Managers.SharedUnlocks.CollectTeam();
            Managers.SharedUnlocks.Apply(teamUnlocks);
            SteamNetworkServer.Instance?.BroadcastMessage(new GameStartedMessage {
                Map = (int)eMap,
                Tier = tierIdx,
                Seed = seed,
                ChallengeName = challengeName,
                SharedChests = Managers.ChestSharing.Enabled,
                ChestPricePerExtraPlayer = Managers.ChestSharing.PricePerExtraPlayer,
                Endless = Managers.EndlessRun.Active,
                CoopChallenge = Managers.CoopChallenges.Current,
                Unlocks = teamUnlocks
            });

            ModLogger.Msg($"[StartMatch#{diagId}] all members ready — broadcast GameStarted (map={eMap}, tier={tierIdx}, seed={seed}, challenge='{challengeName}')");
            MatchStarter.StartFromConfig(eMap, tierIdx, seed, challengeName);
            ModLogger.Msg($"[StartMatch#{diagId}] StartFromConfig returned");
        }
        finally
        {
            ModLogger.Msg($"[StartMatch#{diagId}] coroutine finished (finally ran)");
            if (diagId == _startMatchSequence)
            {
                _isStartMatchRunning = false;
                _startMatchCoroutine = null;
            }
        }
    }

    private void StopStartMatchCoroutine() {
        // StopCoroutine may not work, so change the number too. The coroutine checks it before
        // starting a match.
        _startMatchSequence++;

        if (_startMatchCoroutine != null) {
            CoroutineRunner.Stop(_startMatchCoroutine);
            _startMatchCoroutine = null;
            ModLogger.Msg("[StartMatch] StopStartMatchCoroutine: running coroutine stopped");
        }
        _isStartMatchRunning = false;
    }

    private void OnBackButtonClicked() {
        StopStartMatchCoroutine();
        NetworkLobbyWindowUi.Instance?.SetNetworkLobbyUiType(NetworkLobbyUiType.NetworkLobby);
        SteamNetworkLobbyManager.LeaveLobby();
        CustomUiManager.MainMenu?.GoToMenu();
    }

    private void OnEnable() {
        CoroutineRunner.Start(DelayedOnEnable());
    }

    private IEnumerator DelayedOnEnable() {
        yield return new WaitForEndOfFrame();

        NetworkLobbyWindowUi.Instance?.SetNetworkLobbyUiType(NetworkLobbyUiType.NetworkGameLobby);
        SteamNetworkLobby.Instance?.SetNetworkLobbyUiType(NetworkLobbyUiType.NetworkGameLobby);

        RefreshRunOptions();
        ParentWindow?.startBtn = _characterSelectionMyButtonNormal;
        ParentWindow?.alwaysUseStartBtn = true;

        ParentWindow?.FindAllButtonsInWindow();

        ParentWindow?.DelayedButtonFocus();

        UiUtility.RebuildUi(transform.parent);
    }

    private void SetReadyButtonText(bool isReady) {
        if (isReady) {
            _readybuttonTextTmp.text = "Unready";
        } else {
            _readybuttonTextTmp.text = "Ready";
        }
    }


    private void OnDestroy() {
        StopStartMatchCoroutine();

        _characterSelectionButton.onClick.RemoveListener(_onCharacterSelectionButtonClickedAction);
        _mapSelectionButton.onClick.RemoveListener(_onMapSelectionButtonClickedAction);
        _readyButton.onClick.RemoveListener(_onReadyButtonClickedAction);
        _endlessButton.onClick.RemoveListener(_onEndlessButtonClickedAction);
        _challengeButton.onClick.RemoveListener(_onChallengeButtonClickedAction);
        _backButton.onClick.RemoveListener(_onBackButtonClickedAction);
    }
}

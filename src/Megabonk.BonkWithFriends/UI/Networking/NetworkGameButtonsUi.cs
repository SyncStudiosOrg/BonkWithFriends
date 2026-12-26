using Megabonk.BonkWithFriends;
﻿

using Assets.Scripts.UI;

using Il2CppInterop.Runtime.Injection;

using Megabonk.BonkWithFriends.Networking.Steam;
using Megabonk.BonkWithFriends.Steam;


using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using TMPro;

using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Megabonk.BonkWithFriends.UI.Networking;

[RegisterTypeInIl2Cpp]
public sealed class NetworkGameButtonsUi : MonoBehaviour {
    internal Window ParentWindow { get; set; }

    private Transform _createMultiplayerGameButtonTransform;
    private GameObject _createMultiplayerGameButtonGameObject;
    private Button _createMultiplayerGameButton;
    private MyButtonNormal _createMultiplayerGameMyButtonNormal;
    private UnityAction _onCreateMultiplayerGameButtonClickedAction;

    private Transform _joinMultiplayerGameButtonTransform;
    private GameObject _joinMultiplayerGameButtonGameObject;
    private Button _joinMultiplayerGameButton;
    private MyButtonNormal _joinMultiplayerGameMyButtonNormal;
    private TextMeshProUGUI _joinMultiplayerGameButtonTextTmp;
    private UnityAction _onJoinMultiplayerGameButtonClickedAction;

    private Transform _backButtonTranform;
    private GameObject _backButtonGameObject;
    private Button _backButton;
    private MyButtonNormal _backButtonNormal;
    private UnityAction _onBackButtonClickedAction;

    public NetworkGameButtonsUi(IntPtr intPtr) : base(intPtr) { }
    public NetworkGameButtonsUi() : base(ClassInjector.DerivedConstructorPointer<NetworkGameButtonsUi>()) => ClassInjector.DerivedConstructorBody(this);

    private void Awake() {
        _createMultiplayerGameButtonTransform = transform.Find("B_CreateMultiplayerGame");
        _createMultiplayerGameButtonGameObject = _createMultiplayerGameButtonTransform.gameObject;
        _createMultiplayerGameButton = _createMultiplayerGameButtonGameObject.GetComponent<Button>();
        _createMultiplayerGameMyButtonNormal = _createMultiplayerGameButtonGameObject.AddComponent<MyButtonNormal>();
        CustomUiHelper.FixCustomMyButtonNormal(_createMultiplayerGameMyButtonNormal);

        _joinMultiplayerGameButtonTransform = transform.Find("B_JoinMultiplayerGame");
        _joinMultiplayerGameButtonGameObject = _joinMultiplayerGameButtonTransform.gameObject;
        _joinMultiplayerGameButton = _joinMultiplayerGameButtonGameObject.GetComponent<Button>();
        _joinMultiplayerGameMyButtonNormal = _joinMultiplayerGameButtonGameObject.AddComponent<MyButtonNormal>();
        CustomUiHelper.FixCustomMyButtonNormal(_joinMultiplayerGameMyButtonNormal);

        _joinMultiplayerGameButtonTextTmp = _joinMultiplayerGameButtonGameObject.GetComponentInChildren<TextMeshProUGUI>(true);
        if (_joinMultiplayerGameButtonTextTmp != null) {
            _joinMultiplayerGameButtonTextTmp.text = "Quickplay";
        }

        _backButtonTranform = transform.Find("B_Back");
        _backButtonGameObject = _backButtonTranform.gameObject;
        _backButton = _backButtonGameObject.GetComponent<Button>();
        _backButtonNormal = _backButtonGameObject.AddComponent<MyButtonNormal>();
        CustomUiHelper.FixCustomMyButtonNormal(_backButtonNormal);
    }

    private void Start() {
        _onCreateMultiplayerGameButtonClickedAction = (UnityAction)OnCreateMultiplayerGameButtonClicked;
        _createMultiplayerGameButton.onClick.AddListener(_onCreateMultiplayerGameButtonClickedAction);

        _onJoinMultiplayerGameButtonClickedAction = (UnityAction)OnJoinMultiplayerGameButtonClicked;
        _joinMultiplayerGameButton.onClick.AddListener(_onJoinMultiplayerGameButtonClickedAction);

        _onBackButtonClickedAction = (UnityAction)OnBackButtonClicked;
        _backButton.onClick.AddListener(_onBackButtonClickedAction);
    }

    private void OnCreateMultiplayerGameButtonClicked() {
        if (BWFSteamManager.Instance?.Lobby == null) {
            return;
        }

        SteamNetworkLobby.Instance.LobbyType = SteamNetworkLobbyType.FriendsOnly;

        NetworkLobbyWindowUi.Instance?.ShowGameActionButtons();
    }

    private void OnJoinMultiplayerGameButtonClicked() {
        // Quickplay: join a public lobby, or create one if there are none (FindLobby).
        if (SteamNetworkLobbyManager.State is SteamNetworkLobbyState.Searching or SteamNetworkLobbyState.Joining) {
            return;
        }

        // Leave our own private lobby first. Otherwise the search could find it, and leaving it
        // later would close the game action screen.
        if (BWFSteamManager.Instance?.Lobby != null) {
            SteamNetworkLobbyManager.LeaveLobby();
        }

        SteamNetworkLobbyManager.OnLobbyEntered -= OnQuickplayLobbyEntered;
        SteamNetworkLobbyManager.OnLobbyEntered += OnQuickplayLobbyEntered;

        SteamNetworkLobbyManager.FindLobby();
    }

    private void OnQuickplayLobbyEntered(SteamNetworkLobby steamNetworkLobby) {
        SteamNetworkLobbyManager.OnLobbyEntered -= OnQuickplayLobbyEntered;

        // Quickplay created a new lobby, so we're the host and need the Ready/Invite buttons. If we
        // joined someone, the normal lobby view is right.
        if (steamNetworkLobby is { Created: true }) {
            CoroutineRunner.Start(DelayedShowGameActionButtons());
        }
    }

    private IEnumerator DelayedShowGameActionButtons() {
        // NetworkLobbyWindowUi.OnLobbyEntered hides these buttons first and sets nlui to
        // NetworkLobby at the end of this frame. Wait a frame so our NetworkGameLobby is set last
        // and stays.
        yield return new WaitForEndOfFrame();

        NetworkLobbyWindowUi.Instance?.ShowGameActionButtons();
    }

    private void OnBackButtonClicked() {
        NetworkLobbyWindowUi.Instance?.SetNetworkLobbyUiType(NetworkLobbyUiType.NetworkLobby);

        SteamNetworkLobbyManager.LeaveLobby();

        var mainMenu = CustomUiManager.MainMenu;
        mainMenu.GoToMenu();
    }

    private void OnEnable() {
        CoroutineRunner.Start(DelayedOnEnable());
    }

    private IEnumerator DelayedOnEnable() {
        yield return new WaitForEndOfFrame();

        NetworkLobbyWindowUi.Instance?.SetNetworkLobbyUiType(NetworkLobbyUiType.NetworkLobby);
        SteamNetworkLobby.Instance?.SetNetworkLobbyUiType(NetworkLobbyUiType.NetworkLobby);

        ParentWindow?.startBtn = _createMultiplayerGameMyButtonNormal;
        ParentWindow?.alwaysUseStartBtn = true;

        ParentWindow?.FindAllButtonsInWindow();

        ParentWindow?.DelayedButtonFocus();

        UiUtility.RebuildUi(transform.parent);
    }

    private void OnDestroy() {
        SteamNetworkLobbyManager.OnLobbyEntered -= OnQuickplayLobbyEntered;

        _createMultiplayerGameButton.onClick.RemoveListener(_onCreateMultiplayerGameButtonClickedAction);
        _joinMultiplayerGameButton.onClick.RemoveListener(_onJoinMultiplayerGameButtonClickedAction);
        _backButton.onClick.RemoveListener(_onBackButtonClickedAction);
    }
}

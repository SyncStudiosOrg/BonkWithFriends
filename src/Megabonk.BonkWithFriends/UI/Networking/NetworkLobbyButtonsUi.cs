using Megabonk.BonkWithFriends;
﻿

using Il2CppInterop.Runtime.Injection;


using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

using TextCopy;

using Megabonk.BonkWithFriends.Steam;

using Steamworks;
using Megabonk.BonkWithFriends.Networking.Steam;

namespace Megabonk.BonkWithFriends.UI.Networking;

[RegisterTypeInIl2Cpp]
public sealed class NetworkLobbyButtonsUi : MonoBehaviour {
    private Transform _leaveLobbyButtonTransform;
    private GameObject _leaveLobbyButtonGameObject;
    private Button _leaveLobbyButton;
    private MyButtonNormal _leaveLobbyMyButtonNormal;
    private UnityAction _onLeaveLobbyButtonClickedAction;

    private Transform _copyLobbyToClipboardButtonTransform;
    private GameObject _copyLobbyToClipboardButtonGameObject;
    private Button _copyLobbyToClipboardButton;
    private MyButtonNormal _copyLobbyToClipboardMyButtonNormal;
    private UnityAction _onCopyLobbyToClipboardButtonClickedAction;

    private Transform _joinLobbyFromClipboardButtonTransform;
    private GameObject _joinLobbyFromClipboardButtonGameObject;
    private Button _joinLobbyFromClipboardButton;
    private MyButtonNormal _joinLobbyFromClipboardMyButtonNormal;
    private UnityAction _onJoinLobbyFromClipboardButtonClickedAction;

    public NetworkLobbyButtonsUi(IntPtr intPtr) : base(intPtr) { }
    public NetworkLobbyButtonsUi() : base(ClassInjector.DerivedConstructorPointer<NetworkLobbyButtonsUi>()) => ClassInjector.DerivedConstructorBody(this);

    private void Awake() {
        _leaveLobbyButtonTransform = transform.Find("B_LeaveLobby");
        _leaveLobbyButtonGameObject = _leaveLobbyButtonTransform.gameObject;
        _leaveLobbyButton = _leaveLobbyButtonGameObject.GetComponent<Button>();
        _leaveLobbyMyButtonNormal = _leaveLobbyButtonGameObject.AddComponent<MyButtonNormal>();
        CustomUiHelper.FixCustomMyButtonNormal(_leaveLobbyMyButtonNormal);

        _copyLobbyToClipboardButtonTransform = transform.Find("B_CopyLobbyToClipboard");
        _copyLobbyToClipboardButtonGameObject = _copyLobbyToClipboardButtonTransform.gameObject;
        _copyLobbyToClipboardButton = _copyLobbyToClipboardButtonGameObject.GetComponent<Button>();
        _copyLobbyToClipboardMyButtonNormal = _copyLobbyToClipboardButtonGameObject.AddComponent<MyButtonNormal>();
        CustomUiHelper.FixCustomMyButtonNormal(_copyLobbyToClipboardMyButtonNormal);

        _joinLobbyFromClipboardButtonTransform = transform.Find("B_JoinLobbyFromClipboard");
        _joinLobbyFromClipboardButtonGameObject = _joinLobbyFromClipboardButtonTransform.gameObject;
        _joinLobbyFromClipboardButton = _joinLobbyFromClipboardButtonGameObject.GetComponent<Button>();
        _joinLobbyFromClipboardMyButtonNormal = _joinLobbyFromClipboardButtonGameObject.AddComponent<MyButtonNormal>();
        CustomUiHelper.FixCustomMyButtonNormal(_joinLobbyFromClipboardMyButtonNormal);
    }

    private void Start() {
        _onLeaveLobbyButtonClickedAction = (UnityAction)OnLeaveLobbyButtonClicked;
        _leaveLobbyButton.onClick.AddListener(_onLeaveLobbyButtonClickedAction);

        _onCopyLobbyToClipboardButtonClickedAction = (UnityAction)OnCopyLobbyToClipboardButtonClicked;
        _copyLobbyToClipboardButton.onClick.AddListener(_onCopyLobbyToClipboardButtonClickedAction);

        _onJoinLobbyFromClipboardButtonClickedAction = (UnityAction)OnJoinLobbyFromClipboardButtonClicked;
        _joinLobbyFromClipboardButton.onClick.AddListener(_onJoinLobbyFromClipboardButtonClickedAction);
    }

    private void OnLeaveLobbyButtonClicked() {
        SteamNetworkLobbyManager.LeaveLobby();
    }

    private void OnCopyLobbyToClipboardButtonClicked() {
        var steamManager = BWFSteamManager.Instance;
        if (steamManager == null)
            return;

        var lobby = steamManager.Lobby;
        if (lobby == null)
            return;

        var lobbyId = lobby.LobbyId;
        if (lobbyId == CSteamID.Nil)
            return;

        ClipboardService.SetText(lobby.LobbyId.ToString());
    }

    private void OnJoinLobbyFromClipboardButtonClicked() {
        var lobbyIdAsString = ClipboardService.GetText();
        if (string.IsNullOrWhiteSpace(lobbyIdAsString))
            return;

        if (!ulong.TryParse(lobbyIdAsString, out var lobbyIdAsUlong))
            return;

        var lobbyId = new CSteamID(lobbyIdAsUlong);
        if (lobbyId == CSteamID.Nil)
            return;

        SteamNetworkLobbyManager.JoinLobby(lobbyId);
    }

    private void OnDestroy() {
        _leaveLobbyButton.onClick.RemoveListener(_onLeaveLobbyButtonClickedAction);
        _copyLobbyToClipboardButton.onClick.RemoveListener(_onCopyLobbyToClipboardButtonClickedAction);
        _joinLobbyFromClipboardButton.onClick.RemoveListener(_onJoinLobbyFromClipboardButtonClickedAction);
    }
}

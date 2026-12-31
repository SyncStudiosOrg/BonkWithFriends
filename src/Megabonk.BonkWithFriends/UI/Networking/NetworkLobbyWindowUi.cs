using Megabonk.BonkWithFriends;
﻿

using Assets.Scripts.UI;
using Il2CppInterop.Runtime.Injection;
using TMPro;
using Megabonk.BonkWithFriends.Networking.Steam;
using Megabonk.BonkWithFriends.Steam;
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Megabonk.BonkWithFriends.UI.Networking;

[RegisterTypeInIl2Cpp]
public sealed class NetworkLobbyWindowUi : MonoBehaviour {
    internal static NetworkLobbyWindowUi Instance { get; private set; }

    private Window _networkLobbyWindow;

    private Transform _networkLobbyContainerTransform;

    private Transform _networkGameButtonsContainerTransform;
    private GameObject _networkGameButtonsContainerGameObject;
    private NetworkGameButtonsUi _networkGameButtonsUi;

    private Transform _networkLobbyHeaderTextTransform;
    private GameObject _networkLobbyHeaderTextGameObject;
    private TextMeshProUGUI _networkLobbyHeaderTextTmp;

    private Transform _networkLobbyScrollViewViewportContentTransform;
    private RectTransform _networkLobbyViewportRect;
    private RectTransform _networkLobbyContentRect;
    private GameObject _lastSelectedObject;

    private GameObject _networkLobbyMemberPrefab;

    private Transform _networkLobbyInviteMemberContainerTransform;
    private GameObject _networkLobbyInviteMemberContainerGameObject;
    private NetworkLobbyInviteMemberUi _networkLobbyInviteMemberUi;

    private Transform _networkLobbyButtonsContainerTransform;
    private GameObject _networkLobbyButtonsContainerGameObject;

    private Transform _networkGameActionButtonsContainerTransform;
    private GameObject _networkGameActionButtonsContainerGameObject;
    private NetworkGameActionButtonsUi _networkGameActionButtonsUi;

    private SteamNetworkLobby _steamNetworkLobby;
    private SteamNetworkLobbyState _displayedLobbyState = (SteamNetworkLobbyState)(-1);

    private ConcurrentDictionary<SteamNetworkLobbyMember, NetworkLobbyMemberUi> _lobbyMemberUis = new ConcurrentDictionary<SteamNetworkLobbyMember, NetworkLobbyMemberUi>();

    internal NetworkLobbyUiType NetworkLobbyUiType { get; private set; }

    public NetworkLobbyWindowUi(IntPtr intPtr) : base(intPtr) { }

    public NetworkLobbyWindowUi() : base(ClassInjector.DerivedConstructorPointer<NetworkLobbyWindowUi>()) => ClassInjector.DerivedConstructorBody(this);

    private void Awake() {
        if (Instance != null) {
            DestroyImmediate(this);
            return;
        }

        SubscribeToCallbacksAndCallResults();

        _networkLobbyContainerTransform = transform.Find("C_NetworkLobby");

        var networkLobbyHeaderPanelTransform = _networkLobbyContainerTransform.Find("P_NetworkLobby_Header");
        _networkLobbyHeaderTextTransform = networkLobbyHeaderPanelTransform.Find("TMP_Text");
        _networkLobbyHeaderTextGameObject = _networkLobbyHeaderTextTransform.gameObject;
        _networkLobbyHeaderTextTmp = _networkLobbyHeaderTextGameObject.GetComponent<TextMeshProUGUI>();

        var networkLobbyScrollViewTransform = _networkLobbyContainerTransform.Find("SV_NetworkLobby");
        var networkLobbyScrollViewViewportTransform = networkLobbyScrollViewTransform.Find("Viewport");
        _networkLobbyScrollViewViewportContentTransform = networkLobbyScrollViewViewportTransform.Find("Content");

        // The list has room for exactly four rows and couldn't scroll, so a fifth (four players
        // plus Invite) was cut off.
        if (!_networkLobbyScrollViewViewportContentTransform.GetComponent<ContentSizeFitter>())
        {
            var fitter = _networkLobbyScrollViewViewportContentTransform.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
        }
        _networkLobbyViewportRect = networkLobbyScrollViewViewportTransform.GetComponent<RectTransform>();
        _networkLobbyContentRect = _networkLobbyScrollViewViewportContentTransform.GetComponent<RectTransform>();

        var networkLobbyMemberPrefabTransform = _networkLobbyScrollViewViewportContentTransform.Find("C_NetworkLobbyMember");
        _networkLobbyMemberPrefab = networkLobbyMemberPrefabTransform.gameObject;
        _ = _networkLobbyMemberPrefab.AddComponent<NetworkLobbyMemberUi>();

        _networkLobbyInviteMemberContainerTransform = _networkLobbyScrollViewViewportContentTransform.Find("C_Invite");
        _networkLobbyInviteMemberContainerGameObject = _networkLobbyInviteMemberContainerTransform.gameObject;
        _networkLobbyInviteMemberUi = _networkLobbyInviteMemberContainerGameObject.AddComponent<NetworkLobbyInviteMemberUi>();
        _networkLobbyInviteMemberContainerGameObject.SetActive(false);

        _networkLobbyButtonsContainerTransform = _networkLobbyContainerTransform.Find("C_NetworkLobbyButtons");
        _networkLobbyButtonsContainerGameObject = _networkLobbyButtonsContainerTransform.gameObject;
        _ = _networkLobbyButtonsContainerGameObject.AddComponent<NetworkLobbyButtonsUi>();

        _networkGameButtonsContainerTransform = transform.Find("C_NetworkGameButtons");
        _networkGameButtonsContainerGameObject = _networkGameButtonsContainerTransform.gameObject;
        _networkGameButtonsUi = _networkGameButtonsContainerGameObject.AddComponent<NetworkGameButtonsUi>();

        _networkGameActionButtonsContainerTransform = transform.Find("C_NetworkGameActionButtons");
        _networkGameActionButtonsContainerGameObject = _networkGameActionButtonsContainerTransform.gameObject;
        _networkGameActionButtonsUi = _networkGameActionButtonsContainerGameObject.AddComponent<NetworkGameActionButtonsUi>();

        SetNetworkLobbyUiType(NetworkLobbyUiType.NetworkLobby);

        Instance = this;

        try {
            LobbyGoalsPanel.Create(transform, _networkLobbyHeaderTextTmp.font);
        } catch (Exception ex) {
            ModLogger.Error("Could not add the challenges and quests to the lobby.", ex);
        }
    }

    private void SubscribeToCallbacksAndCallResults() {
        // Unsubscribe first. These events are static, so an old copy of this UI could still be on
        // them.
        SteamNetworkLobbyManager.OnLobbyEntered -= OnLobbyEntered;
        SteamNetworkLobbyManager.OnLobbyLeft -= OnLobbyLeft;

        SteamNetworkLobbyManager.OnLobbyEntered += OnLobbyEntered;
        SteamNetworkLobbyManager.OnLobbyLeft += OnLobbyLeft;
    }

    private void OnLobbyEntered(SteamNetworkLobby steamNetworkLobby) {

        DetachLobbyCallbacks();
        _steamNetworkLobby = steamNetworkLobby;

        _steamNetworkLobby.OnMemberAdded += OnMemberAdded;
        _steamNetworkLobby.OnMemberRemoved += OnMemberRemoved;
        _steamNetworkLobby.OnUpdateLobbyData += OnUpdateLobbyData;

        NetworkLobbyUi.Instance?.GoToNetworkLobby();
        HideGameActionButtons();

        Refresh();
    }

    private void OnMemberAdded(SteamNetworkLobby steamNetworkLobby, SteamNetworkLobbyMember member) {
        if (!gameObject.activeInHierarchy)
            return;

        Refresh();
    }

    private void OnMemberRemoved(SteamNetworkLobby steamNetworkLobby, SteamNetworkLobbyMember member) {
        if (!gameObject.activeInHierarchy)
            return;

        Refresh();
    }

    internal void RefreshRunOptions() {
        _networkGameActionButtonsUi?.RefreshRunOptions();
        LobbyGoalsPanel.Refresh();
    }

    private void OnUpdateLobbyData(SteamNetworkLobby steamNetworkLobby) {
        RefreshRunOptions();
        if (!gameObject.activeInHierarchy)
            return;

        Refresh();
    }

    private void OnLobbyLeft(SteamNetworkLobby steamNetworkLobby) {
        if (_steamNetworkLobby == steamNetworkLobby) {
            DetachLobbyCallbacks();
            _steamNetworkLobby = null;
        }

        if (gameObject.activeInHierarchy)
            CoroutineRunner.Start(DelayedOnLobbyLeft());
    }

    private IEnumerator DelayedOnLobbyLeft() {
        for (int i = 0; i < 10; i++)
            yield return new WaitForEndOfFrame();

        HideGameActionButtons();

        Refresh();
    }

    private void Refresh() {
        if (!gameObject.activeInHierarchy)
            return;

        if (_networkLobbyScrollViewViewportContentTransform.childCount > 2) {
            for (int i = _networkLobbyScrollViewViewportContentTransform.childCount - 1; i >= 0; i--) {
                var child = _networkLobbyScrollViewViewportContentTransform.GetChild(i);
                var childGameObject = child.gameObject;

                if (childGameObject == _networkLobbyInviteMemberContainerGameObject || childGameObject == _networkLobbyMemberPrefab)
                    continue;

                UnityEngine.Object.DestroyImmediate(childGameObject);
            }
        }

        if (_steamNetworkLobby == null) {
            RefreshPendingState();
            return;
        }

        _displayedLobbyState = SteamNetworkLobbyManager.State;

        if (!string.IsNullOrWhiteSpace(_steamNetworkLobby.Name))
            _networkLobbyHeaderTextTmp.text = _steamNetworkLobby.Name;

        if (_steamNetworkLobby.Members.Count > 0) {
            _lobbyMemberUis.Clear();
            for (int i = 0; i < _steamNetworkLobby.Members.Count; i++) {
                var steamNetworkLobbyMember = _steamNetworkLobby.Members[i];
                var memberUiGameObject = UnityEngine.Object.Instantiate(_networkLobbyMemberPrefab, _networkLobbyScrollViewViewportContentTransform);
                memberUiGameObject.SetActive(true);
                var memberUi = memberUiGameObject.GetComponent<NetworkLobbyMemberUi>();
                memberUi.SetSteamNetworkLobbyMember(steamNetworkLobbyMember, NetworkLobbyUiType);
                if (!_lobbyMemberUis.TryAdd(steamNetworkLobbyMember, memberUi)) {
                    ModLogger.Error($"Failed to add lobby member UI for {SteamPersonaNameCache.GetOrRequestName(steamNetworkLobbyMember.UserId)} ({steamNetworkLobbyMember.UserId})");
                }

                if (steamNetworkLobbyMember.UserId == SteamNetworkLobby.Instance.LobbyOwnerUserId) {
                    memberUiGameObject.transform.SetAsFirstSibling();
                }
            }
        }

        if (_steamNetworkLobby.Members.Count >= _steamNetworkLobby.MaxMembers) {
            _networkLobbyInviteMemberContainerGameObject.SetActive(false);
        } else {
            _networkLobbyInviteMemberContainerTransform.SetAsLastSibling();
            _networkLobbyInviteMemberContainerGameObject.SetActive(true);
        }

        NetworkLobbyUiType = _steamNetworkLobby.NetworkLobbyUiType;
        if (_steamNetworkLobby.NetworkLobbyUiType == NetworkLobbyUiType.NetworkLobby) {
            HideGameActionButtons();
            ModLogger.Msg($"[{nameof(Refresh)}] {_steamNetworkLobby.NetworkLobbyUiType}");
        } else if (_steamNetworkLobby.NetworkLobbyUiType == NetworkLobbyUiType.NetworkGameLobby) {
            ShowGameActionButtons();
            ModLogger.Msg($"[{nameof(Refresh)}] {_steamNetworkLobby.NetworkLobbyUiType}");
        }

        LobbyGoalsPanel.Refresh();

        _networkLobbyWindow.FindAllButtonsInWindow();
        UiUtility.RebuildUi(transform);
    }

    private void Start() {
        _networkLobbyWindow = gameObject.AddComponent<Window>();
        _networkGameButtonsUi.ParentWindow = _networkLobbyWindow;
        _networkGameActionButtonsUi.ParentWindow = _networkLobbyWindow;
        _networkLobbyInviteMemberUi.ParentWindow = _networkLobbyWindow;

        CoroutineRunner.Start(DelayedStart());
    }

    private IEnumerator DelayedStart() {
        yield return new WaitForEndOfFrame();

        if (_networkLobbyWindow == null)
            yield break;

        _networkLobbyWindow.FindAllButtonsInWindow();
        UiUtility.RebuildUi(transform);
    }

    private void OnEnable() {
        CoroutineRunner.Start(DelayedOnEnable());
    }

    private void Update() {
        if (_steamNetworkLobby == null && _displayedLobbyState != SteamNetworkLobbyManager.State)
            RefreshPendingState();

        KeepSelectionVisible();
    }

    private void KeepSelectionVisible() {
        var eventSystem = EventSystem.current;
        var selected = eventSystem ? eventSystem.currentSelectedGameObject : null;
        if (selected == _lastSelectedObject)
            return;
        _lastSelectedObject = selected;

        if (!selected || !_networkLobbyViewportRect || !_networkLobbyContentRect ||
            !selected.transform.IsChildOf(_networkLobbyContentRect))
            return;

        var selectedRect = selected.GetComponent<RectTransform>();
        if (!selectedRect)
            return;

        var rect = selectedRect.rect;
        float top = _networkLobbyViewportRect.InverseTransformPoint(selectedRect.TransformPoint(new Vector3(0f, rect.yMax, 0f))).y;
        float bottom = _networkLobbyViewportRect.InverseTransformPoint(selectedRect.TransformPoint(new Vector3(0f, rect.yMin, 0f))).y;
        var viewport = _networkLobbyViewportRect.rect;

        var position = _networkLobbyContentRect.anchoredPosition;
        if (top > viewport.yMax)
            position.y -= top - viewport.yMax;
        else if (bottom < viewport.yMin)
            position.y += viewport.yMin - bottom;
        else
            return;

        _networkLobbyContentRect.anchoredPosition = position;
    }

    private IEnumerator DelayedOnEnable() {
        yield return new WaitForEndOfFrame();

        // Back may have closed the window already.
        if (!this || !gameObject.activeInHierarchy)
            yield break;

        var steamNetworkLobby = BWFSteamManager.Instance.Lobby;
        if (steamNetworkLobby == null && SteamNetworkLobbyManager.State == SteamNetworkLobbyState.None)
        {
            SteamNetworkLobbyManager.CreateLobby(SteamNetworkLobbyType.Private);
        }

        Refresh();
    }

    private void OnDisable() {
        CoroutineRunner.Start(DelayedOnDisable());
    }

    private IEnumerator DelayedOnDisable() {
        yield return new WaitForEndOfFrame();
    }

    internal void SetNetworkLobbyUiType(NetworkLobbyUiType networkLobbyUiType) {
        NetworkLobbyUiType = networkLobbyUiType;
    }

    internal void ShowGameActionButtons() {
        _networkGameButtonsContainerGameObject.SetActive(false);

        _networkGameActionButtonsContainerGameObject.SetActive(true);
        _networkGameActionButtonsUi.RefreshRunOptions();
    }

    internal void HideGameActionButtons() {
        _networkGameActionButtonsContainerGameObject.SetActive(false);
        // The button that closes it is gone now.
        LobbyGoalsPanel.Hide();

        _networkGameButtonsContainerGameObject.SetActive(true);
    }

    private void OnDestroy() {
        UnsubscribeFromCallbacksAndCallResults();
    }

    private void RefreshPendingState() {
        _displayedLobbyState = SteamNetworkLobbyManager.State;
        _networkLobbyInviteMemberContainerGameObject?.SetActive(false);

        if (_networkLobbyHeaderTextTmp == null)
            return;

        _networkLobbyHeaderTextTmp.text = _displayedLobbyState switch {
            SteamNetworkLobbyState.Joining => "Connecting to lobby...",
            SteamNetworkLobbyState.Searching => "Searching for lobby...",
            SteamNetworkLobbyState.Leaving => "Leaving lobby...",
            _ => "Lobby"
        };
    }

    private void DetachLobbyCallbacks() {
        _steamNetworkLobby?.OnMemberAdded -= OnMemberAdded;
        _steamNetworkLobby?.OnMemberRemoved -= OnMemberRemoved;
        _steamNetworkLobby?.OnUpdateLobbyData -= OnUpdateLobbyData;
    }

    private void UnsubscribeFromCallbacksAndCallResults() {
        SteamNetworkLobbyManager.OnLobbyEntered -= OnLobbyEntered;
        SteamNetworkLobbyManager.OnLobbyLeft -= OnLobbyLeft;

        DetachLobbyCallbacks();
        _steamNetworkLobby = null;
    }
}

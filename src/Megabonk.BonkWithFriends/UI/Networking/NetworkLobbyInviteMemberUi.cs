using Megabonk.BonkWithFriends;
﻿

using Il2CppInterop.Runtime.Injection;

using Megabonk.BonkWithFriends.Steam;


using Steamworks;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Megabonk.BonkWithFriends.UI.Networking;

[RegisterTypeInIl2Cpp]
public sealed class NetworkLobbyInviteMemberUi : MonoBehaviour {
    internal Window ParentWindow { get; set; }

    private Transform _inviteButtonTransform;
    private GameObject _inviteButtonGameObject;
    private Button _inviteButton;
    private MyButtonNormal _inviteMyButtonNormal;
    private UnityAction _onInviteButtonClickedAction;

    public NetworkLobbyInviteMemberUi(IntPtr intPtr) : base(intPtr) { }
    public NetworkLobbyInviteMemberUi() : base(ClassInjector.DerivedConstructorPointer<NetworkLobbyInviteMemberUi>()) => ClassInjector.DerivedConstructorBody(this);

    private void Awake() {
        _inviteButtonTransform = transform.Find("B_Invite");
        _inviteButtonGameObject = _inviteButtonTransform.gameObject;
        _inviteButton = _inviteButtonGameObject.GetComponent<Button>();
        _inviteMyButtonNormal = _inviteButtonGameObject.AddComponent<MyButtonNormal>();
        CustomUiHelper.FixCustomMyButtonNormal(_inviteMyButtonNormal);
    }

    private void Start() {
        _onInviteButtonClickedAction = (UnityAction)OnInviteButtonClicked;
        _inviteButton.onClick.AddListener(_onInviteButtonClickedAction);
    }

    private void OnInviteButtonClicked() {
        var currentLobby = BWFSteamManager.Instance.Lobby;
        if (currentLobby != null && currentLobby.LobbyId != CSteamID.Nil) {
            SteamFriends.ActivateGameOverlayInviteDialog(currentLobby.LobbyId);
        }
    }

    private void OnDestroy() {
        _inviteButton.onClick.RemoveListener(_onInviteButtonClickedAction);
    }
}

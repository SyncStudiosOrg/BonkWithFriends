using Il2CppInterop.Runtime.Attributes;
using Megabonk.BonkWithFriends;
﻿

using Il2CppInterop.Runtime.Injection;

using TMPro;

using Megabonk.BonkWithFriends.Networking.Steam;
using Megabonk.BonkWithFriends.Steam;


using Steamworks;

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Megabonk.BonkWithFriends.UI.Networking;

[RegisterTypeInIl2Cpp]
public sealed class NetworkLobbyMemberUi : MonoBehaviour {
    private const int KickBanDropdownOptionNone = 0;
    private const int KickBanDropdownOptionKick = 1;
    private const int KickBanDropdownOptionBan = 2;

    private Transform _avatarReadyContainerTransform;
    private GameObject _avatarReadyContainerGameObject;

    private Transform _avatarImageTransform;
    private GameObject _avatarImageGameObject;
    private RawImage _avatarImage;

    private Transform _readyImageTransform;
    private GameObject _readyImageGameObject;
    private RawImage _readyImage;

    private Transform _notReadyImageTransform;
    private GameObject _notReadyImageGameObject;
    private RawImage _notReadyImage;

    private Transform _nameTmpTextTransform;
    private GameObject _nameTmpTextGameObject;
    private TextMeshProUGUI _nameTmpText;

    private Transform _containerTransform;
    private GameObject _containerGameObject;

    private Transform _kickBanDropdownTransform;
    private GameObject _kickBanTmpDropdownGameObject;
    private TMP_Dropdown _kickBanTmpDropdown;
    private UnityAction<int> _onKickBanDropdownValueChangedAction;

    private Transform _hostImageTransform;
    private GameObject _hostImageGameObject;
    private Image _hostImage;

    private SteamNetworkLobbyMember _steamNetworkLobbyMember;
    private NetworkLobbyUiType _networkLobbyUiType;

    public NetworkLobbyMemberUi(IntPtr intPtr) : base(intPtr) { }

    public NetworkLobbyMemberUi() : base(ClassInjector.DerivedConstructorPointer<NetworkLobbyMemberUi>()) => ClassInjector.DerivedConstructorBody(this);

    private void Awake() {
        _avatarReadyContainerTransform = transform.Find("C_AvatarReady");
        _avatarReadyContainerGameObject = _avatarReadyContainerTransform.gameObject;

        _avatarImageTransform = _avatarReadyContainerTransform.Find("I_Avatar");
        _avatarImageGameObject = _avatarImageTransform.gameObject;
        _avatarImage = _avatarImageGameObject.GetComponent<RawImage>();

        _readyImageTransform = _avatarReadyContainerTransform.Find("I_Ready");
        _readyImageGameObject = _readyImageTransform.gameObject;
        _readyImage = _readyImageGameObject.GetComponent<RawImage>();

        _notReadyImageTransform = _avatarReadyContainerTransform.Find("I_NotReady");
        _notReadyImageGameObject = _notReadyImageTransform.gameObject;
        _notReadyImage = _notReadyImageGameObject.GetComponent<RawImage>();

        _nameTmpTextTransform = transform.Find("TMP_Name");
        _nameTmpTextGameObject = _nameTmpTextTransform.gameObject;
        _nameTmpText = _nameTmpTextGameObject.GetComponent<TextMeshProUGUI>();

        _containerTransform = transform.Find("C_Container");
        _containerGameObject = _containerTransform.gameObject;

        _kickBanDropdownTransform = _containerTransform.Find("D_KickBan");
        _kickBanTmpDropdownGameObject = _kickBanDropdownTransform.gameObject;
        _kickBanTmpDropdown = _kickBanTmpDropdownGameObject.GetComponent<TMP_Dropdown>();

        _hostImageTransform = _containerTransform.Find("I_Host");
        _hostImageGameObject = _hostImageTransform.gameObject;
        _hostImage = _hostImageGameObject.GetComponent<Image>();
    }

    private void Start() {
        _onKickBanDropdownValueChangedAction = (UnityAction<int>)OnKickBanTmpDropdownValueChanged;
        _kickBanTmpDropdown.onValueChanged.AddListener(_onKickBanDropdownValueChangedAction);

        var steamNetworkLobby = BWFSteamManager.Instance.Lobby;
        if (steamNetworkLobby != null) {
            steamNetworkLobby.OnUpdateMemberData += OnUpdateMemberData;
        }

        var steamAvatarImageCache = SteamAvatarImageCache.Instance;
        if (steamAvatarImageCache != null) {
            steamAvatarImageCache.OnAvatarImageTextureLoaded += OnAvatarImageTextureLoaded;
        }
    }

    private void OnKickBanTmpDropdownValueChanged(int value) {
        switch (value) {
            case KickBanDropdownOptionNone:
                break;
            case KickBanDropdownOptionKick: {
                SteamNetworkLobby.Instance?.MemberKick(_steamNetworkLobbyMember.UserId);
                _kickBanTmpDropdown.SetValue(0, false);
                break;
            }
            case KickBanDropdownOptionBan: {
                SteamNetworkLobby.Instance?.MemberBan(_steamNetworkLobbyMember.UserId);
                _kickBanTmpDropdown.SetValue(0, false);
                break;
            }
            default:
                break;
        }
    }

    private void OnUpdateMemberData(SteamNetworkLobby steamNetworkLobby, SteamNetworkLobbyMember member) {
        if (_steamNetworkLobbyMember != member)
            return;

        TrySetAvatarImage();
        TrySetReadyStatus();
        TrySetPersonaName();
        TrySetHostAndKickBanOptions();
    }

    private void OnAvatarImageTextureLoaded(CSteamID steamUserId, SteamAvatarImageSize steamAvatarImageSize, Texture2D avatarImageTexture) {
        if (_steamNetworkLobbyMember == null)
            return;

        if (_steamNetworkLobbyMember.UserId != steamUserId)
            return;

        if (_networkLobbyUiType != NetworkLobbyUiType.NetworkLobby)
            return;

        _avatarImage.texture = avatarImageTexture;
    }





    [HideFromIl2Cpp]
    internal void SetSteamNetworkLobbyMember(SteamNetworkLobbyMember steamNetworkLobbyMember, NetworkLobbyUiType networkLobbyUiType) {
        if (steamNetworkLobbyMember == null)
            return;

        _steamNetworkLobbyMember = steamNetworkLobbyMember;

        if (networkLobbyUiType == NetworkLobbyUiType.None)
            return;

        _networkLobbyUiType = networkLobbyUiType;

        OnSteamNetworkLobbyMemberSet();
    }

    private void OnSteamNetworkLobbyMemberSet() {
        CoroutineRunner.Start(DelayedOnSteamNetworkLobbyMemberSet());
    }

    private IEnumerator DelayedOnSteamNetworkLobbyMemberSet() {
        yield return new WaitForEndOfFrame();

        if (_steamNetworkLobbyMember == null)
            yield break;

        TrySetAvatarImage();
        TrySetReadyStatus();
        TrySetPersonaName();
        TrySetHostAndKickBanOptions();
    }

    private void TrySetAvatarImage() {
        if (_avatarImage == null)
            return;

        if (_networkLobbyUiType == NetworkLobbyUiType.NetworkLobby) {
            if (SteamAvatarImageCache.Instance.TryGetAvatarImageTexture(_steamNetworkLobbyMember.UserId, SteamAvatarImageSize.Medium, out var avatarImageTexture)) {
                if (_avatarImage.texture != avatarImageTexture)
                    _avatarImage.texture = avatarImageTexture;
            }
        } else if (_networkLobbyUiType == NetworkLobbyUiType.NetworkGameLobby) {
            var dataManger = DataManager.Instance;
            if (dataManger != null) {
                var eCharacter = _steamNetworkLobbyMember.Character;
                var characterData = dataManger.GetCharacterData(eCharacter);
                if (characterData != null) {
                    var texture = characterData.icon;
                    if (_avatarImage.texture != texture)
                        _avatarImage.texture = texture;
                }
            }
        }
    }

    private void TrySetReadyStatus() {
        if (_readyImage == null || _notReadyImage == null)
            return;

        if (_networkLobbyUiType == NetworkLobbyUiType.NetworkGameLobby) {
            var isReady = _steamNetworkLobbyMember.IsReady;
            if (isReady) {
                _readyImageGameObject.SetActive(true);
                _notReadyImageGameObject.SetActive(false);
            } else {
                _readyImageGameObject.SetActive(false);
                _notReadyImageGameObject.SetActive(true);
            }
        } else if (_networkLobbyUiType == NetworkLobbyUiType.NetworkLobby) {
            _readyImageGameObject.SetActive(false);
            _notReadyImageGameObject.SetActive(false);
        }
    }

    private void TrySetPersonaName() {
        if (_nameTmpText == null)
            return;

        var personaName = SteamPersonaNameCache.GetOrRequestName(_steamNetworkLobbyMember.UserId);

        if (_nameTmpText.text != personaName)
            _nameTmpText.text = personaName;
    }

    private void TrySetHostAndKickBanOptions() {
        if (_kickBanTmpDropdownGameObject == null || _hostImageGameObject == null)
            return;

        _kickBanTmpDropdownGameObject.SetActive(false);
        _hostImageGameObject.SetActive(false);

        if (BWFSteamManager.Instance.Lobby.OwnedByUs() && _steamNetworkLobbyMember.UserId != BWFSteamManager.Instance.CurrentUserId) {
            _kickBanTmpDropdownGameObject.SetActive(true);
        }

        if (_steamNetworkLobbyMember.UserId == BWFSteamManager.Instance.Lobby.LobbyOwnerUserId) {
            _hostImageGameObject.SetActive(true);
        }
    }

    private void OnEnable() {

    }

    private void OnDisable() {

    }

    private void OnDestroy() {
        _steamNetworkLobbyMember = null;

        try {
            _kickBanTmpDropdown?.onValueChanged?.RemoveListener(_onKickBanDropdownValueChangedAction);
        } catch{

        }

        var steamNetworkLobby = BWFSteamManager.Instance.Lobby;
        if (steamNetworkLobby != null) {
            steamNetworkLobby.OnUpdateMemberData -= OnUpdateMemberData;
        }

        var steamAvatarImageCache = SteamAvatarImageCache.Instance;
        if (steamAvatarImageCache != null) {
            steamAvatarImageCache.OnAvatarImageTextureLoaded -= OnAvatarImageTextureLoaded;
        }
    }
}

internal enum NetworkLobbyUiType {
    None = -1,
    NetworkLobby,
    NetworkGameLobby
}
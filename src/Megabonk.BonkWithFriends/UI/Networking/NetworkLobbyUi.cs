using Megabonk.BonkWithFriends;
﻿

using Assets.Scripts.UI;

using Il2CppInterop.Runtime.Injection;

using TMPro;

using Megabonk.BonkWithFriends.Debug;
using Megabonk.BonkWithFriends.Networking.Steam;


using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace Megabonk.BonkWithFriends.UI.Networking;

[RegisterTypeInIl2Cpp]
public sealed class NetworkLobbyUi : MonoBehaviour {
    internal static NetworkLobbyUi Instance { get; private set; }

    private Transform _networkLobbyWindowTransform;
    private GameObject _networkLobbyWindowGameObject;
    private NetworkLobbyWindowUi _networkLobbyWindowUi;

    public NetworkLobbyUi(IntPtr intPtr) : base(intPtr) { }

    public NetworkLobbyUi() : base(ClassInjector.DerivedConstructorPointer<NetworkLobbyUi>()) => ClassInjector.DerivedConstructorBody(this);

    private void Awake() {
        if (Instance != null) {
            DestroyImmediate(this);
            return;
        }

        _networkLobbyWindowTransform = transform.Find("W_NetworkLobby");
        _networkLobbyWindowGameObject = _networkLobbyWindowTransform.gameObject;

        _networkLobbyWindowUi = _networkLobbyWindowGameObject.AddComponent<NetworkLobbyWindowUi>();

        Instance = this;
    }

    private void Start() {

    }

    internal void OnMultiplayerButtonClick() {
        GoToNetworkLobby();
    }

    internal void GoToNetworkLobby() {
        var mainMenu = CustomUiManager.MainMenu;

        var menuCamera = mainMenu.menuCamera;
        menuCamera?.GoToCharacters();

        var currentTab = mainMenu.currentTab;
        if (currentTab != _networkLobbyWindowGameObject) {
            mainMenu.currentTab?.SetActive(false);

            _networkLobbyWindowGameObject.SetActive(true);

            mainMenu.currentTab = _networkLobbyWindowGameObject;
        }
    }

    private IEnumerator DelayedGoToNetworkLobby() {
        yield return new WaitForEndOfFrame();


    }
}

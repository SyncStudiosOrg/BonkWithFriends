

using TMPro;


using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Megabonk.BonkWithFriends.UI;

internal static class CustomUiHelper {
    internal static bool Initialized { get; private set; }

    private static MyButtonNormal _myButtonNormalPrefab;
    private static GameObject _characterTabGameObject;
    private static MainMenu _mainMenuInstance;

    internal static void Setup(MainMenu instance) {
        _mainMenuInstance = instance;

        var playButton = instance.btnPlay;
        if (playButton == null) {
            ModLogger.Error("[MenuUI] Cannot create multiplayer buttons: the native Play button was not found.");
            return;
        }

        _myButtonNormalPrefab = playButton.Cast<MyButtonNormal>();

        _characterTabGameObject = instance.tabCharacters;
        if (_characterTabGameObject == null) {
            ModLogger.Error("[MenuUI] Cannot create multiplayer buttons: the character selection tab was not found.");
            return;
        }

        Initialized = true;
    }

    internal static MyButtonNormal CreateMyButtonNormal(Transform parent, string gameObjectName, string localizationTableName, string localizationTableEntryKey, Action onClick, int siblingIndex = -1, bool keepPersistentListeners = false, GameObject prefab = null) {
        if (!Initialized)
            return null;

        GameObject newMyButtonNormalGameObject = null;
        if (prefab == null)
            newMyButtonNormalGameObject = GameObject.Instantiate(_myButtonNormalPrefab.gameObject, parent);
        else
            newMyButtonNormalGameObject = GameObject.Instantiate(prefab, parent);

        if (newMyButtonNormalGameObject == null) {
            ModLogger.Error("[MenuUI] Cannot create a menu button: cloning its native template returned null.");
            return null;
        }

        newMyButtonNormalGameObject.name = gameObjectName;

        var newMyButtonNormalTransform = newMyButtonNormalGameObject.transform;
        if (siblingIndex > -1)
            newMyButtonNormalTransform.SetSiblingIndex(siblingIndex);

        var resizeOnLocalization = newMyButtonNormalGameObject.GetComponent<ResizeOnLocalization>();
        var localizeStringEvent = resizeOnLocalization.localizeStringEvent;
        var localizedString = localizeStringEvent.StringReference;
        localizedString.SetReference(localizationTableName, localizationTableEntryKey);

        var myButtonNormal = newMyButtonNormalGameObject.GetComponent<MyButtonNormal>();
        var button = newMyButtonNormalGameObject.GetComponent<Button>();
        button.onClick.RemoveAllListeners();
        if (!keepPersistentListeners)
            button.onClick.SetPersistentListenerState(0, UnityEventCallState.Off);

        var myButtonNormalOnClick = myButtonNormal.OnClick;
        var myButtonNormalPlaySfx = myButtonNormal.PlaySfx;
        button.onClick.AddListener(myButtonNormalOnClick);
        button.onClick.AddListener(myButtonNormalPlaySfx);
        button.onClick.AddListener(onClick);
        return myButtonNormal;
    }

    internal static void FixCustomMyButtonNormal(MyButtonNormal myButtonNormal) {
        var gameObject = myButtonNormal.gameObject;
        var tmpText = gameObject.GetComponentInChildren<TMP_Text>();
        var tmpTextGameObject = tmpText.gameObject;
        var tmpTextTransform = tmpTextGameObject.transform;

        myButtonNormal.scaleOnHover = tmpTextTransform;

        myButtonNormal.background = gameObject.GetComponent<Image>();
    }

    internal static void Reset() {
        Initialized = false;
    }
}

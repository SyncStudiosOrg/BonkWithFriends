using HarmonyLib;



using TMPro;

using Assets.Scripts.UI;

using Il2CppInterop.Runtime;

using Megabonk.BonkWithFriends.Localization;
using Megabonk.BonkWithFriends.Resources;
using Megabonk.BonkWithFriends.UI.Networking;


using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using UnityEngine;
using UnityEngine.UI;

namespace Megabonk.BonkWithFriends.UI;

internal static class CustomUiManager {
    private const string CustomUiAssetBundleFileName = "bonkwithfriends.bwf";
    private const string CustomUiAssetBundleManifestFileName = $"{CustomUiAssetBundleFileName}.manifest";

    internal static readonly bool UseEmbeddedCustomUi = true;

    internal static MainMenu MainMenu { get; set; }

    internal static AssetBundle CustomUiAssetBundle;
    internal static GameObject CustomUiRootPrefab;

    internal static GameObject CustomUiRootGameObject;
    internal static Transform CustomUiRootTransform;

    internal static Transform NetworkLobbyUiTransform;
    internal static GameObject NetworkLobbyUiGameObject;
    internal static Canvas NetworkLobbyUiCanvas;
    internal static CanvasScaler NetworkLobbyUiCanvasScaler;
    internal static NetworkLobbyUi NetworkLobbyUi;

    internal static MyButtonNormal MultiplayerMyButtonNormal;
    internal static Transform MultiplayerButtonTransform;
    internal static GameObject MultiplayerButtonGameObject;

    private static Il2CppSystem.Action<AsyncOperation> _onAssetBundleCreateRequestCompletedDelegate;
    private static Il2CppSystem.Action<AsyncOperation> _onAssetBundleRequestCompletedDelegate;

    private static Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<byte> _customUiAssetBundleBytesIl2CppArray;

    static CustomUiManager() {
        BonkWithFriendsMod.SceneWasLoaded += OnSceneWasLoaded;
        BonkWithFriendsMod.SceneWasInitialized += OnSceneWasInitialized;
        BonkWithFriendsMod.SceneWasUnloaded += OnSceneWasUnloaded;

        _onAssetBundleCreateRequestCompletedDelegate = (Il2CppSystem.Action<AsyncOperation>)OnAssetBundleCreateRequestCompleted;
        _onAssetBundleRequestCompletedDelegate = (Il2CppSystem.Action<AsyncOperation>)OnAssetBundleRequestCompleted;
    }

    internal static bool LoadCustomUiAssetBundle() {
        if (CustomUiRootPrefab != null && CustomUiAssetBundle != null)
            return true;

        AssetBundleCreateRequest assetBundleCreateRequest = null;
        try {
            if (UseEmbeddedCustomUi) {
                if (ResourceManager.CustomUiAssetBundleBytes is not { Length: > 0 })
                    throw new NullReferenceException(nameof(ResourceManager.CustomUiAssetBundleBytes));

                _customUiAssetBundleBytesIl2CppArray = ResourceManager.CustomUiAssetBundleBytes;
                var nativeMemoryStream = new Il2CppSystem.IO.MemoryStream(_customUiAssetBundleBytesIl2CppArray);

                assetBundleCreateRequest = AssetBundle.LoadFromStreamAsync(nativeMemoryStream);
            } else {
                var currentDirectoryPath = Directory.GetCurrentDirectory();
                var assetBundleFilePath = Path.Combine(currentDirectoryPath, CustomUiAssetBundleFileName);

                if (!File.Exists(assetBundleFilePath))
                    throw new FileNotFoundException(assetBundleFilePath);

                assetBundleCreateRequest = AssetBundle.LoadFromFileAsync(assetBundleFilePath);
            }

            if (assetBundleCreateRequest != null)
                assetBundleCreateRequest.m_completeCallback = _onAssetBundleCreateRequestCompletedDelegate;
        } finally {

        }

        return false;
    }

    private static void OnAssetBundleCreateRequestCompleted(AsyncOperation operation) {
        var assetBundleCreateRequest = operation.Cast<AssetBundleCreateRequest>();

        assetBundleCreateRequest.m_completeCallback = null;
        _onAssetBundleCreateRequestCompletedDelegate = null;

        CustomUiAssetBundle = assetBundleCreateRequest.assetBundle;
        CustomUiAssetBundle.hideFlags = HideFlags.DontUnloadUnusedAsset;

        var assetBundleRequest = CustomUiAssetBundle.LoadAssetAsync<GameObject>("Assets/Prefabs/CustomUiRoot.prefab");
        assetBundleRequest.m_completeCallback = _onAssetBundleRequestCompletedDelegate;
    }

    private static void OnAssetBundleRequestCompleted(AsyncOperation operation) {
        var assetBundleRequest = operation.Cast<AssetBundleRequest>();

        assetBundleRequest.m_completeCallback = null;
        _onAssetBundleRequestCompletedDelegate = null;

        CustomUiRootPrefab = assetBundleRequest.asset.Cast<GameObject>();
        CustomUiRootPrefab.hideFlags = HideFlags.DontUnloadUnusedAsset;

        SetupCustomUi();
    }

    private static void SetupCustomUi() {
        CustomUiRootGameObject = GameObject.Instantiate(CustomUiRootPrefab);
        CustomUiRootTransform = CustomUiRootGameObject.transform;

        NetworkLobbyUiTransform = CustomUiRootTransform.Find("Canvas_NetworkLobby");
        NetworkLobbyUiGameObject = NetworkLobbyUiTransform.gameObject;
        NetworkLobbyUiCanvas = NetworkLobbyUiGameObject.GetComponent<Canvas>();
        NetworkLobbyUiCanvasScaler = NetworkLobbyUiGameObject.GetComponent<CanvasScaler>();
        NetworkLobbyUi = NetworkLobbyUiGameObject.AddComponent<NetworkLobbyUi>();

        var playMyButton = MainMenu.btnPlay;
        var playButtonGameObject = playMyButton.gameObject;
        var playButtonTransform = playButtonGameObject.transform;

        MultiplayerMyButtonNormal = CustomUiHelper.CreateMyButtonNormal(playButtonTransform.parent, "B_Multiplayer", LocalizationManager.MainMenu.TableName,
            LocalizationManager.MainMenu.Multiplayer.Key, OnMultiplayerButtonClick, playButtonTransform.GetSiblingIndex() + 1);
        MultiplayerButtonGameObject = MultiplayerMyButtonNormal.gameObject;
        MultiplayerButtonTransform = MultiplayerButtonGameObject.transform;

        WindowManager.activeWindow?.FindAllButtonsInWindow();
        UiUtility.RebuildUi(WindowManager.activeWindow?.transform);
    }

    private static void OnMultiplayerButtonClick() {
        NetworkLobbyUi?.OnMultiplayerButtonClick();
    }

    private static System.Collections.IEnumerator CreateModVersionLabelAfterLayout(MainMenu mainMenu) {
        yield return new WaitForEndOfFrame();
        yield return null;
        CreateModVersionLabelAbove(mainMenu);
    }

    private static Transform FindDescendantByName(Transform root, string name) {
        if (root.name == name)
            return root;

        for (var i = 0; i < root.childCount; i++) {
            var match = FindDescendantByName(root.GetChild(i), name);
            if (match != null)
                return match;
        }

        return null;
    }

    private static TextMeshProUGUI GetTextMeshProUgui(Transform transform) {
        var textComponent = transform.GetComponentInChildren(Il2CppType.Of<TextMeshProUGUI>(), true);
        return textComponent == null
            ? null
            : new TextMeshProUGUI(textComponent.Pointer);
    }
    private static void RemoveClonedTextUpdaters(GameObject labelGameObject, TextMeshProUGUI label) {
        var transformPointer = labelGameObject.transform.Pointer;
        var canvasRenderer = label.canvasRenderer;
        foreach (var component in labelGameObject.GetComponents(Il2CppType.Of<Component>())) {
            if (component == null)
                continue;

            var pointer = component.Pointer;
            if (pointer == transformPointer
                || pointer == label.Pointer
                || (canvasRenderer != null && pointer == canvasRenderer.Pointer))
                continue;

            UnityEngine.Object.DestroyImmediate(component);
        }
    }


    private static TextMeshProUGUI FindMainMenuVersionText(MainMenu mainMenu) {
        var versionTransform = mainMenu != null ? FindDescendantByName(mainMenu.transform, "Version (1)") : null;
        if (versionTransform != null)
            return GetTextMeshProUgui(versionTransform);

        foreach (var canvas in UnityEngine.Object.FindObjectsOfType<Canvas>()) {
            versionTransform = FindDescendantByName(canvas.transform, "Version (1)");
            if (versionTransform != null)
                return GetTextMeshProUgui(versionTransform);
        }

        return null;
    }

    private static void CreateModVersionLabelAbove(MainMenu mainMenu) {
        var templateText = FindMainMenuVersionText(mainMenu);
        if (templateText == null) {
            ModLogger.Msg("[MainMenuVersion] No TextMeshProUGUI component found under a Version transform.");
            return;
        }
        if (templateText.transform.parent == null) {
            ModLogger.Msg("[MainMenuVersion] The Version text has no parent transform.");
            return;
        }

        const string labelName = "BonkWithFriendsVersion";
        var templateTransform = templateText.transform;
        if (templateTransform.parent.Find(labelName) != null)
            return;

        var pluginInfo = Attribute.GetCustomAttribute(typeof(BonkWithFriendsMod), typeof(BepInEx.BepInPlugin)) as BepInEx.BepInPlugin;
        if (pluginInfo == null)
            return;

        var assemblyVersionInfo = Attribute.GetCustomAttribute(
            typeof(BonkWithFriendsMod).Assembly,
            typeof(System.Reflection.AssemblyInformationalVersionAttribute)) as System.Reflection.AssemblyInformationalVersionAttribute;
        var revision = assemblyVersionInfo?.InformationalVersion?.Split('+').LastOrDefault();
        if (string.IsNullOrWhiteSpace(revision))
            revision = "unknown";
        else if (revision.Length > 8)
            revision = revision.Substring(0, 8);

        var labelGameObject = GameObject.Instantiate(templateText.gameObject, templateTransform.parent);
        labelGameObject.name = labelName;
        labelGameObject.transform.SetSiblingIndex(templateTransform.GetSiblingIndex() + 1);

        var label = GetTextMeshProUgui(labelGameObject.transform);
        if (label == null) {
            ModLogger.Msg("[MainMenuVersion] Clone created, but no TextMeshProUGUI component was found on it.");
            UnityEngine.Object.Destroy(labelGameObject);
            return;
        }

        RemoveClonedTextUpdaters(labelGameObject, label);
        label.raycastTarget = false;
        label.richText = true;
        label.text = $"Bonk With Friends v{pluginInfo.Version} <size=70%>{revision}</size>";
        ModLogger.Msg($"[MainMenuVersion] Created {labelName} above {templateTransform.name}.");

        var templateRectTransform = templateText.rectTransform;
        var rectTransform = label.rectTransform;
        rectTransform.anchorMin = templateRectTransform.anchorMin;
        rectTransform.anchorMax = templateRectTransform.anchorMax;
        rectTransform.pivot = templateRectTransform.pivot;
        rectTransform.sizeDelta = templateRectTransform.sizeDelta;
        rectTransform.localPosition = new Vector3(-5f, -15f, 0f);
    }

    private static void OnSceneWasLoaded(int buildIndex, string sceneName) {
        switch (buildIndex) {
            case -1: // None (Unity boot)
                break;
            case 0: // Boot (Megabonk boot)
                break;
            case 1: // Main menu
                OnMainMenuSceneLoadedOrInitialized(false);
                break;
            case 2: // Generated level
                OnGeneratedLevelSceneLoadedOrInitialized(false);
                break;
            case 3: // Loading screen
                OnLoadingScreenSceneLoadedOrInitialized(false);
                break;
            default:
                break;
        }
    }

    private static void OnSceneWasInitialized(int buildIndex, string sceneName) {
        switch (buildIndex) {
            case -1: // None (Unity boot)
                break;
            case 0: // Boot (Megabonk boot)
                break;
            case 1: // Main menu
                OnMainMenuSceneLoadedOrInitialized(true);
                break;
            case 2: // Generated level
                OnGeneratedLevelSceneLoadedOrInitialized(true);
                break;
            case 3: // Loading screen
                OnLoadingScreenSceneLoadedOrInitialized(true);
                break;
            default:
                break;
        }
    }

    private static void OnMainMenuSceneLoadedOrInitialized(bool initialized) {
        if (!initialized)
            return;


    }

    private static void OnGeneratedLevelSceneLoadedOrInitialized(bool initialized) {
        if (!initialized)
            return;


    }

    private static void OnLoadingScreenSceneLoadedOrInitialized(bool initialized) {
        if (!initialized)
            return;


    }

    private static void OnSceneWasUnloaded(int buildIndex, string sceneName) {
        switch (buildIndex) {
            case -1: // None (Unity boot)
                break;
            case 0: // Boot (Megabonk boot)
                break;
            case 1: // Main menu
                OnMainMenuSceneUnloaded();
                break;
            case 2: // Generated level
                OnGeneratedLevelSceneUnloaded();
                break;
            case 3: // Loading screen
                OnLoadingScreenSceneUnloaded();
                break;
            default:
                break;
        }
    }

    private static void OnMainMenuSceneUnloaded() {
        ResetCustomMainMenuUi();
    }

    private static void OnGeneratedLevelSceneUnloaded() {

    }

    private static void OnLoadingScreenSceneUnloaded() {

    }

    private static void ResetCustomMainMenuUi() {

    }

    [HarmonyPatch(typeof(MainMenu), nameof(MainMenu.Start))]
    private static class MainMenuStartPatch1 {
        private static void Postfix(MainMenu __instance) {
            try {
                LocalizationManager.Setup();

                MainMenu = __instance;
                CoroutineRunner.Start(CreateModVersionLabelAfterLayout(MainMenu));

                CustomUiHelper.Setup(MainMenu);

                if (LoadCustomUiAssetBundle()) {
                    SetupCustomUi();
                }

                MultiplayerUI.ShowPopup();
            } catch (Exception e) {
                ModLogger.Error("[MenuUI] Failed to open the multiplayer menu.", e);
            }
        }
    }
}

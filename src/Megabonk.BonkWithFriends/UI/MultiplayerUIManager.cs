using Megabonk.BonkWithFriends;
using Il2CppInterop.Runtime.Injection;
using Megabonk.BonkWithFriends.Debug.UI;
using Megabonk.BonkWithFriends.UI.Chat;
using UnityEngine;
using UnityEngine.UI;

namespace Megabonk.BonkWithFriends.UI
{
    [RegisterTypeInIl2Cpp]
    public class MultiplayerUIManager : MonoBehaviour
    {
        public static MultiplayerUIManager Instance { get; private set; }

        public Canvas MainCanvas { get; private set; }
        public ChatWindowUi ChatWindow { get; private set; }

        public MultiplayerUIManager(System.IntPtr ptr) : base(ptr) { }
        public MultiplayerUIManager() : base(ClassInjector.DerivedConstructorPointer<MultiplayerUIManager>()) => ClassInjector.DerivedConstructorBody(this);

        public static void Initialize()
        {
            if (Instance != null) return;

            var go = new GameObject("BWF_MultiplayerUIManager");
            UnityEngine.Object.DontDestroyOnLoad(go);
            Instance = go.AddComponent<MultiplayerUIManager>();

            Instance.SetupCanvas();
            Instance.SetupChatWindow();
            go.AddComponent<NetProfilerGui>();

            BonkWithFriendsMod.SceneWasLoaded += Instance.OnSceneLoaded;
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                BonkWithFriendsMod.SceneWasLoaded -= OnSceneLoaded;
                Instance = null;
            }
        }

        private void SetupCanvas()
        {
            MainCanvas = gameObject.AddComponent<Canvas>();
            MainCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            MainCanvas.sortingOrder = 9999; // always on top

            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;

            gameObject.AddComponent<GraphicRaycaster>();

            ModLogger.Msg("[UI] Created dedicated MultiplayerUIManager canvas");
        }

        private void SetupChatWindow()
        {
            var chatObj = new GameObject("BWF_ChatWindow");
            chatObj.transform.SetParent(transform, false);

            var rect = chatObj.AddComponent<RectTransform>();
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            ChatWindow = chatObj.AddComponent<ChatWindowUi>();
            chatObj.SetActive(false);
        }

        private void OnSceneLoaded(int buildIndex, string sceneName)
        {
            // 1: main menu, 2: gameplay, 3: loading screen
            bool isGameplay = buildIndex == 2;
            bool isMainMenu = buildIndex == 1;

            if (ChatWindow != null)
            {
                bool showChat = isGameplay || isMainMenu;
                ChatWindow.gameObject.SetActive(showChat);
            }
        }
    }
}

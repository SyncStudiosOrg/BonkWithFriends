using Megabonk.BonkWithFriends;

using Il2CppInterop.Runtime.Injection;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Debug.UI
{
    [RegisterTypeInIl2Cpp]
    public class NetProfilerGui : MonoBehaviour
    {
        public NetProfilerGui(System.IntPtr ptr) : base(ptr) { }
        public NetProfilerGui() : base(ClassInjector.DerivedConstructorPointer<NetProfilerGui>()) => ClassInjector.DerivedConstructorBody(this);

        private bool      _showProfiler;
        private float     _nextUpdateTime;
        private Vector2   _scrollPos;
        private Texture2D _bgTexture;
        private GUIStyle  _style;
        private GUI.WindowFunction _drawWindow;
        private GUIContent _content;
        private string _displayedText;

        private Rect _windowRect = new Rect(20, 20, 900, 560);

        private const float UpdateInterval = 1f;
        private const float LineHeight     = 14f;
        private const float TitleBarHeight = 20f;
        private const float ScrollPadding  = 10f;

        void Awake()
        {
            _nextUpdateTime = Time.unscaledTime + UpdateInterval;
            _drawWindow = (GUI.WindowFunction)DrawWindow;
            _content = new GUIContent();
            _bgTexture = new Texture2D(1, 1);
            _bgTexture.SetPixel(0, 0, new Color(0.1f, 0.1f, 0.1f, 0.85f));
            _bgTexture.Apply();

            // CreateDynamicFontFromOSFont is stripped from the game. A null font falls back to
            // Unity's GUI font.
            _style = new GUIStyle { wordWrap = false };
            _style.padding.left   = 5;
            _style.padding.right  = 5;
            _style.padding.top    = 5;
            _style.padding.bottom = 5;
            _style.normal.textColor  = Color.white;
            _style.normal.background = _bgTexture;
        }

        void Update()
        {
            bool opened = false;
            if (Input.GetKeyDown(KeyCode.F3))
            {
                _showProfiler = !_showProfiler;
                opened = _showProfiler;
            }

            float now = Time.unscaledTime;
            if (now >= _nextUpdateTime)
            {
                _nextUpdateTime = now + UpdateInterval;
                NetProfiler.UpdateDisplay(_showProfiler);
            }
            else if (opened)
            {
                NetProfiler.RefreshDisplay();
            }
        }

        void OnGUI()
        {
            if (!_showProfiler) return;
            var text = NetProfiler.DisplayString;
            if (!ReferenceEquals(_displayedText, text))
            {
                _displayedText = text;
                _content.text = text;
            }
            _windowRect = GUI.Window(1234, _windowRect, _drawWindow, "Network Profiler");
        }

        void DrawWindow(int _)
        {
            float scrollAreaH = _windowRect.height - TitleBarHeight - ScrollPadding;
            float contentH    = Mathf.Max(NetProfiler.DisplayLineCount * LineHeight, scrollAreaH);
            float contentW    = Mathf.Max(1050f, _windowRect.width - 30f);

            _scrollPos = GUI.BeginScrollView(
                new Rect(5, TitleBarHeight, _windowRect.width - 10, scrollAreaH),
                _scrollPos,
                new Rect(0, 0, contentW, contentH)
            );
            GUI.Label(new Rect(0, 0, contentW, contentH), _content, _style);
            GUI.EndScrollView();

            GUI.DragWindow(new Rect(0, 0, 10000, TitleBarHeight));
        }

        void OnDestroy()
        {
            if (_bgTexture)
                Destroy(_bgTexture);
        }
    }
}

using Megabonk.BonkWithFriends;
using Il2CppInterop.Runtime.Injection;
using TMPro;
using Assets.Scripts.Managers;
using Megabonk.BonkWithFriends.Managers.Voice;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Networking.Steam;
using Megabonk.BonkWithFriends.Steam;
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Megabonk.BonkWithFriends.UI.Chat;

// In-game chat. Enter opens it and sends, Escape closes it.
[RegisterTypeInIl2Cpp]
public class ChatWindowUi : MonoBehaviour
{
    public static ChatWindowUi Instance { get; private set; }

    private const int MaxMessages = 50;
    private const float FadeDelay = 8f;
    private const float FadeDuration = 1f;
    private const float InputHeight = 40f;
    private const float MessageHeight = 24f;
    private const float WindowWidth = 400f;
    private const float WindowHeight = 200f;
    private const float Padding = 10f;

    private GameObject _chatContainer;
    private GameObject _messagesPanel;
    private GameObject _inputPanel;
    private ScrollRect _scrollRect;
    private RectTransform _contentTransform;
    private TMP_InputField _inputField;
    private CanvasGroup _messagesCanvasGroup;
    private CanvasGroup _inputCanvasGroup;

    private readonly List<ChatEntry> _messages = new List<ChatEntry>();
    private float _lastMessageTime;
    private bool _isInputActive;
    private bool _isFading;
    private Coroutine _fadeCoroutine;

    public ChatWindowUi(IntPtr ptr) : base(ptr) { }
    public ChatWindowUi() : base(ClassInjector.DerivedConstructorPointer<ChatWindowUi>()) => ClassInjector.DerivedConstructorBody(this);

    private struct ChatEntry
    {
        public ulong SteamId;
        public string PlayerName;
        public string Message;
        public GameObject UIElement;
    }

    private void Awake()
    {
        if (Instance != null)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        // Our parent canvas already survives scene loads, and DontDestroyOnLoad only works on root
        // objects.

        CreateUI();
    }

    private void CreateUI()
    {
        _chatContainer = new GameObject("ChatContainer");
        _chatContainer.transform.SetParent(transform, false);

        var containerRect = _chatContainer.AddComponent<RectTransform>();
        containerRect.anchorMin = new Vector2(0f, 0f);
        containerRect.anchorMax = new Vector2(0f, 0f);
        containerRect.pivot = new Vector2(0f, 0f);
        containerRect.anchoredPosition = new Vector2(Padding, Padding + 60f); // above the health bar
        containerRect.sizeDelta = new Vector2(WindowWidth, WindowHeight + InputHeight + Padding);

        CreateMessagesPanel();

        CreateInputPanel();

        _inputCanvasGroup.alpha = 0f;
        _inputCanvasGroup.interactable = false;
        _inputCanvasGroup.blocksRaycasts = false;
        _messagesCanvasGroup.alpha = 0f;
    }

    private void CreateMessagesPanel()
    {
        _messagesPanel = new GameObject("MessagesPanel");
        _messagesPanel.transform.SetParent(_chatContainer.transform, false);

        var panelRect = _messagesPanel.AddComponent<RectTransform>();
        panelRect.anchorMin = new Vector2(0f, 1f);
        panelRect.anchorMax = new Vector2(1f, 1f);
        panelRect.pivot = new Vector2(0f, 1f);
        panelRect.anchoredPosition = new Vector2(0f, 0f);
        panelRect.sizeDelta = new Vector2(0f, WindowHeight);

        var bgImage = _messagesPanel.AddComponent<Image>();
        bgImage.color = new Color(0.05f, 0.05f, 0.05f, 0.7f);

        _messagesCanvasGroup = _messagesPanel.AddComponent<CanvasGroup>();

        var mask = _messagesPanel.AddComponent<RectMask2D>();

        _scrollRect = _messagesPanel.AddComponent<ScrollRect>();
        _scrollRect.horizontal = false;
        _scrollRect.vertical = true;
        _scrollRect.movementType = ScrollRect.MovementType.Clamped;
        _scrollRect.scrollSensitivity = 20f;

        var content = new GameObject("Content");
        content.transform.SetParent(_messagesPanel.transform, false);

        _contentTransform = content.AddComponent<RectTransform>();
        _contentTransform.anchorMin = new Vector2(0f, 1f);
        _contentTransform.anchorMax = new Vector2(1f, 1f);
        _contentTransform.pivot = new Vector2(0f, 1f);
        _contentTransform.anchoredPosition = Vector2.zero;
        _contentTransform.sizeDelta = new Vector2(-Padding * 2, 0f);

        var layout = content.AddComponent<VerticalLayoutGroup>();
        layout.childAlignment = TextAnchor.LowerLeft;
        layout.childControlHeight = true;
        layout.childControlWidth = true;
        layout.childForceExpandHeight = false;
        layout.childForceExpandWidth = true;
        layout.spacing = 2f;
        var padding = new RectOffset();
        padding.left = (int)Padding;
        padding.right = (int)Padding;
        padding.top = (int)Padding;
        padding.bottom = (int)Padding;
        layout.padding = padding;

        var fitter = content.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;

        _scrollRect.content = _contentTransform;
    }

    private void CreateInputPanel()
    {
        _inputPanel = new GameObject("InputPanel");
        _inputPanel.transform.SetParent(_chatContainer.transform, false);

        var panelRect = _inputPanel.AddComponent<RectTransform>();
        panelRect.anchorMin = new Vector2(0f, 1f);
        panelRect.anchorMax = new Vector2(1f, 1f);
        panelRect.pivot = new Vector2(0f, 1f);
        panelRect.anchoredPosition = new Vector2(0f, -WindowHeight - 5f);
        panelRect.sizeDelta = new Vector2(0f, InputHeight);

        var bgImage = _inputPanel.AddComponent<Image>();
        bgImage.color = new Color(0.1f, 0.1f, 0.1f, 0.9f);

        _inputCanvasGroup = _inputPanel.AddComponent<CanvasGroup>();

        var inputContainer = new GameObject("InputContainer");
        inputContainer.transform.SetParent(_inputPanel.transform, false);

        var inputContainerRect = inputContainer.AddComponent<RectTransform>();
        inputContainerRect.anchorMin = Vector2.zero;
        inputContainerRect.anchorMax = Vector2.one;
        inputContainerRect.offsetMin = new Vector2(Padding, 5f);
        inputContainerRect.offsetMax = new Vector2(-Padding, -5f);

        _inputField = inputContainer.AddComponent<TMP_InputField>();

        var textArea = new GameObject("TextArea");
        textArea.transform.SetParent(inputContainer.transform, false);
        var textAreaRect = textArea.AddComponent<RectTransform>();
        textAreaRect.anchorMin = Vector2.zero;
        textAreaRect.anchorMax = Vector2.one;
        textAreaRect.offsetMin = Vector2.zero;
        textAreaRect.offsetMax = Vector2.zero;
        var textAreaMask = textArea.AddComponent<RectMask2D>();

        var placeholder = new GameObject("Placeholder");
        placeholder.transform.SetParent(textArea.transform, false);
        var placeholderRect = placeholder.AddComponent<RectTransform>();
        placeholderRect.anchorMin = Vector2.zero;
        placeholderRect.anchorMax = Vector2.one;
        placeholderRect.offsetMin = new Vector2(5f, 0f);
        placeholderRect.offsetMax = new Vector2(-5f, 0f);
        var placeholderText = placeholder.AddComponent<TextMeshProUGUI>();
        placeholderText.text = "Press Enter to chat...";
        placeholderText.fontSize = 16f;
        placeholderText.color = new Color(0.5f, 0.5f, 0.5f, 0.8f);
        placeholderText.alignment = TextAlignmentOptions.MidlineLeft;

        var inputText = new GameObject("Text");
        inputText.transform.SetParent(textArea.transform, false);
        var inputTextRect = inputText.AddComponent<RectTransform>();
        inputTextRect.anchorMin = Vector2.zero;
        inputTextRect.anchorMax = Vector2.one;
        inputTextRect.offsetMin = new Vector2(5f, 0f);
        inputTextRect.offsetMax = new Vector2(-5f, 0f);
        var tmpText = inputText.AddComponent<TextMeshProUGUI>();
        tmpText.fontSize = 16f;
        tmpText.color = Color.white;
        tmpText.alignment = TextAlignmentOptions.MidlineLeft;

        _inputField.textViewport = textAreaRect;
        _inputField.textComponent = tmpText;
        _inputField.placeholder = placeholderText;
        _inputField.characterLimit = 200;
        _inputField.lineType = TMP_InputField.LineType.SingleLine;
        _inputField.onSubmit.AddListener(new Action<string>(OnSubmitMessage));
    }

    private void Update()
    {
        if (SteamNetworkManager.Mode == SteamNetworkMode.None)
            return;

        if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
        {
            if (!_isInputActive)
            {
                // Don't open it again right after closing.
                if (Time.time - _lastMessageTime > 0.1f)
                {
                    OpenChat();
                }
            }
            else if (!_inputField.isFocused)
            {
                _inputField.ActivateInputField();
                _inputField.Select();
            }
            // TMP_InputField.onSubmit sends the message.
        }
        else if (Input.GetKeyDown(KeyCode.Escape) && _isInputActive)
        {
            CloseChat();
        }

        if (!_isInputActive && !_isFading && _messages.Count > 0)
        {
            if (Time.time - _lastMessageTime > FadeDelay && _messagesCanvasGroup.alpha > 0f)
            {
                _fadeCoroutine = CoroutineRunner.Start(FadeOut()) as Coroutine;
            }
        }
    }

    private void OpenChat()
    {
        _isInputActive = true;
        _inputCanvasGroup.alpha = 1f;
        _inputCanvasGroup.interactable = true;
        _inputCanvasGroup.blocksRaycasts = true;
        _messagesCanvasGroup.alpha = 1f;

        if (_fadeCoroutine != null)
        {
            CoroutineRunner.Stop(_fadeCoroutine);
            _fadeCoroutine = null;
        }
        _isFading = false;

        _inputField.ActivateInputField();
        _inputField.Select();
    }

    private void CloseChat()
    {
        _isInputActive = false;
        _inputCanvasGroup.alpha = 0f;
        _inputCanvasGroup.interactable = false;
        _inputCanvasGroup.blocksRaycasts = false;

        _inputField.DeactivateInputField();
        _inputField.text = string.Empty;

        _lastMessageTime = Time.time;
    }

    private void OnSubmitMessage(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            CloseChat();
            return;
        }

        var trimmedText = text.Trim();
        if (VoiceChatManager.TryHandleChatCommand(trimmedText, out var voiceResponse))
        {
            var localVoiceSteamId = BWFSteamManager.Instance.CurrentUserId.m_SteamID;
            AddMessage(localVoiceSteamId, $"<color=#A6E3A1>[Voice]</color> {voiceResponse}");
            _inputField.text = string.Empty;
            CloseChat();
            return;
        }

        var chatMsg = new ChatMessage(trimmedText);
        var mySteamId = BWFSteamManager.Instance.CurrentUserId.m_SteamID;

        if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
        {
            chatMsg.SenderSteamId = mySteamId;
            SteamNetworkServer.Instance?.BroadcastMessage(chatMsg);
        }
        else if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
        {
            // The server passes it on to the others, not back to us.
            SteamNetworkClient.Instance?.SendMessage(chatMsg);
        }

        // So show our own message here.
        AddMessage(mySteamId, trimmedText);

        _inputField.text = string.Empty;
        CloseChat();
    }

    public void AddMessage(ulong senderSteamId, string message)
    {
        var playerName = SteamPersonaNameCache.GetOrRequestName(new Steamworks.CSteamID(senderSteamId));

        var msgObj = new GameObject("ChatMessage");
        msgObj.transform.SetParent(_contentTransform, false);

        var msgRect = msgObj.AddComponent<RectTransform>();
        msgRect.sizeDelta = new Vector2(0f, MessageHeight);

        var msgText = msgObj.AddComponent<TextMeshProUGUI>();
        msgText.text = $"<color=#88CCFF>{playerName}</color>: {message}";
        msgText.fontSize = 14f;
        msgText.color = Color.white;
        msgText.alignment = TextAlignmentOptions.TopLeft;
        msgText.enableWordWrapping = true;
        msgText.overflowMode = TextOverflowModes.Truncate;

        var entry = new ChatEntry
        {
            SteamId = senderSteamId,
            PlayerName = playerName,
            Message = message,
            UIElement = msgObj
        };
        _messages.Add(entry);

        while (_messages.Count > MaxMessages)
        {
            var old = _messages[0];
            _messages.RemoveAt(0);
            if (old.UIElement) Destroy(old.UIElement);
        }

        _messagesCanvasGroup.alpha = 1f;
        _lastMessageTime = Time.time;

        if (_fadeCoroutine != null)
        {
            CoroutineRunner.Stop(_fadeCoroutine);
            _fadeCoroutine = null;
        }
        _isFading = false;

        CoroutineRunner.Start(ScrollToBottom());
    }

    private IEnumerator ScrollToBottom()
    {
        yield return null; // wait for the layout
        _scrollRect.normalizedPosition = Vector2.zero;
    }

    private IEnumerator FadeOut()
    {
        _isFading = true;
        float elapsed = 0f;

        while (elapsed < FadeDuration)
        {
            elapsed += Time.deltaTime;
            _messagesCanvasGroup.alpha = Mathf.Lerp(1f, 0f, elapsed / FadeDuration);
            yield return null;
        }

        _messagesCanvasGroup.alpha = 0f;
        _isFading = false;
        _fadeCoroutine = null;
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    public void ClearMessages()
    {
        foreach (var entry in _messages)
        {
            if (entry.UIElement != null)
                Destroy(entry.UIElement);
        }
        _messages.Clear();
        _lastMessageTime = 0f;
    }
}

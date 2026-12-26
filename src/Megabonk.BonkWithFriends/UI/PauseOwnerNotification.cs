using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Megabonk.BonkWithFriends.UI;

internal static class PauseOwnerNotification
{
    private static GameObject _root;
    private static TextMeshProUGUI _text;
    private static string _currentMessage;

    internal static void Show(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            Hide();
            return;
        }

        if (!EnsureCreated())
            return;

        if (_currentMessage != message)
        {
            _currentMessage = message;
            _text.text = message;
        }

        if (!_root.activeSelf)
            _root.SetActive(true);

        // Keep it above HUD elements added later.
        _root.transform.SetAsLastSibling();
    }

    internal static void Hide()
    {
        _currentMessage = null;

        if (_root != null)
            _root.SetActive(false);
    }

    internal static void Destroy()
    {
        _currentMessage = null;
        _text = null;

        if (_root != null)
            Object.Destroy(_root);

        _root = null;
    }

    private static bool EnsureCreated()
    {
        if (_root != null && _text != null)
            return true;

        var ui = GameObject.Find("UI");
        var canvas = ui != null ? ui.GetComponent<Canvas>() : null;
        if (canvas == null)
            canvas = Object.FindObjectOfType<Canvas>();

        if (canvas == null)
        {
            ModLogger.Warning("[PauseOwnerNotification] No canvas available for pause-owner notice");
            return false;
        }

        _root = new GameObject("BWF_PauseOwnerNotification");
        _root.transform.SetParent(canvas.transform, false);

        var rootRect = _root.AddComponent<RectTransform>();
        rootRect.anchorMin = new Vector2(0.5f, 1f);
        rootRect.anchorMax = new Vector2(0.5f, 1f);
        rootRect.pivot = new Vector2(0.5f, 1f);
        rootRect.anchoredPosition = new Vector2(0f, -72f);
        rootRect.sizeDelta = new Vector2(720f, 58f);

        var canvasGroup = _root.AddComponent<CanvasGroup>();
        canvasGroup.alpha = 1f;
        canvasGroup.interactable = false;
        canvasGroup.blocksRaycasts = false;

        var background = _root.AddComponent<Image>();
        background.color = new Color(0.08f, 0.08f, 0.08f, 0.88f);
        background.raycastTarget = false;

        var textObject = new GameObject("Text");
        textObject.transform.SetParent(_root.transform, false);

        var textRect = textObject.AddComponent<RectTransform>();
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = new Vector2(18f, 8f);
        textRect.offsetMax = new Vector2(-18f, -8f);

        _text = textObject.AddComponent<TextMeshProUGUI>();
        _text.fontSize = 26f;
        _text.alignment = TextAlignmentOptions.Center;
        _text.color = Color.white;
        _text.outlineColor = Color.black;
        _text.outlineWidth = 0.2f;
        _text.raycastTarget = false;
        _text.text = string.Empty;

        return true;
    }
}

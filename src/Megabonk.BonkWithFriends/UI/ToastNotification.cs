using Megabonk.BonkWithFriends;
using Il2CppInterop.Runtime.Injection;
using TMPro;
using System;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;

namespace Megabonk.BonkWithFriends.UI;

[RegisterTypeInIl2Cpp]
public class ToastNotification : MonoBehaviour
{
    private const float Width = 600f;
    private const float MinHeight = 60f;

    private static ToastNotification _currentToast;

    private CanvasGroup _canvasGroup;
    private TextMeshProUGUI _text;
    private float _displayDuration = 3f;
    private float _fadeDuration = 0.3f;

    public ToastNotification(IntPtr intPtr) : base(intPtr) { }
    public ToastNotification() : base(ClassInjector.DerivedConstructorPointer<ToastNotification>()) => ClassInjector.DerivedConstructorBody(this);

    public static void Show(string message, float duration = 3f)
    {
        try
        {
            var canvas = GetOrCreateCanvas();
            if (canvas == null)
            {
                ModLogger.Warning($"[Toast] Could not find/create canvas, logging instead: {message}");
                return;
            }

            if (_currentToast != null)
            {
                Destroy(_currentToast.gameObject);
                _currentToast = null;
            }

            var toastGO = CreateToastObject(canvas.transform);
            var toast = toastGO.AddComponent<ToastNotification>();
            toast._displayDuration = duration;
            toast.SetMessage(message);
            _currentToast = toast;

            ModLogger.Msg($"[Toast] {message}");
        }
        catch (Exception ex)
        {
            ModLogger.Error($"[Toast] Failed to show toast.", ex);
        }
    }

    private static Canvas GetOrCreateCanvas()
    {
        var ui = GameObject.Find("UI");
        if (ui != null)
        {
            var canvas = ui.GetComponent<Canvas>();
            if (canvas != null) return canvas;
        }

        var existingCanvas = FindObjectOfType<Canvas>();
        if (existingCanvas != null) return existingCanvas;

        return null;
    }

    private static GameObject CreateToastObject(Transform parent)
    {
        var toastGO = new GameObject("BWF_Toast");
        toastGO.transform.SetParent(parent, false);

        var rectTransform = toastGO.AddComponent<RectTransform>();
        rectTransform.anchorMin = new Vector2(0.5f, 0.1f);
        rectTransform.anchorMax = new Vector2(0.5f, 0.1f);
        // Grows upwards, so long messages stay on screen.
        rectTransform.pivot = new Vector2(0.5f, 0f);
        rectTransform.sizeDelta = new Vector2(Width, MinHeight);
        rectTransform.anchoredPosition = new Vector2(0f, -MinHeight * 0.5f);

        var canvasGroup = toastGO.AddComponent<CanvasGroup>();
        canvasGroup.alpha = 0f;

        var bgGO = new GameObject("Background");
        bgGO.transform.SetParent(toastGO.transform, false);
        var bgRect = bgGO.AddComponent<RectTransform>();
        bgRect.anchorMin = Vector2.zero;
        bgRect.anchorMax = Vector2.one;
        bgRect.sizeDelta = Vector2.zero;
        bgRect.offsetMin = Vector2.zero;
        bgRect.offsetMax = Vector2.zero;

        var bgImage = bgGO.AddComponent<Image>();
        bgImage.color = new Color(0.1f, 0.1f, 0.1f, 0.9f);

        var textGO = new GameObject("Text");
        textGO.transform.SetParent(toastGO.transform, false);
        var textRect = textGO.AddComponent<RectTransform>();
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.sizeDelta = Vector2.zero;
        textRect.offsetMin = new Vector2(20f, 10f);
        textRect.offsetMax = new Vector2(-20f, -10f);

        var tmp = textGO.AddComponent<TextMeshProUGUI>();
        tmp.text = "";
        tmp.fontSize = 24f;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.color = Color.white;

        return toastGO;
    }

    private void Awake()
    {
        _canvasGroup = GetComponent<CanvasGroup>();
        _text = GetComponentInChildren<TextMeshProUGUI>();
    }

    private void Start()
    {
        CoroutineRunner.Start(AnimateToast());
    }

    private void SetMessage(string message)
    {
        if (_text != null)
        {
            _text.text = message;
            float height = _text.GetPreferredValues(message, Width - 40f, 0f).y + 20f;
            GetComponent<RectTransform>().sizeDelta = new Vector2(Width, Mathf.Max(MinHeight, height));
        }
    }

    private IEnumerator AnimateToast()
    {
        // A newer toast destroys this one, but the coroutine keeps running.
        float elapsed = 0f;
        while (elapsed < _fadeDuration)
        {
            if (!this)
                yield break;
            elapsed += Time.unscaledDeltaTime;
            _canvasGroup.alpha = Mathf.Lerp(0f, 1f, elapsed / _fadeDuration);
            yield return null;
        }
        if (!this)
            yield break;
        _canvasGroup.alpha = 1f;

        yield return new WaitForSecondsRealtime(_displayDuration);

        elapsed = 0f;
        while (elapsed < _fadeDuration)
        {
            if (!this)
                yield break;
            elapsed += Time.unscaledDeltaTime;
            _canvasGroup.alpha = Mathf.Lerp(1f, 0f, elapsed / _fadeDuration);
            yield return null;
        }

        if (!this)
            yield break;
        if (_currentToast == this)
        {
            _currentToast = null;
        }
        Destroy(gameObject);
    }
}

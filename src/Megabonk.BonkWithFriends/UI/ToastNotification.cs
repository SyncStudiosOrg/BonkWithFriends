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
        rectTransform.pivot = new Vector2(0.5f, 0.5f);
        rectTransform.sizeDelta = new Vector2(600f, 60f);
        rectTransform.anchoredPosition = Vector2.zero;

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
        }
    }

    private IEnumerator AnimateToast()
    {
        float elapsed = 0f;
        while (elapsed < _fadeDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            _canvasGroup.alpha = Mathf.Lerp(0f, 1f, elapsed / _fadeDuration);
            yield return null;
        }
        _canvasGroup.alpha = 1f;

        yield return new WaitForSecondsRealtime(_displayDuration);

        elapsed = 0f;
        while (elapsed < _fadeDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            _canvasGroup.alpha = Mathf.Lerp(1f, 0f, elapsed / _fadeDuration);
            yield return null;
        }

        if (_currentToast == this)
        {
            _currentToast = null;
        }
        Destroy(gameObject);
    }
}

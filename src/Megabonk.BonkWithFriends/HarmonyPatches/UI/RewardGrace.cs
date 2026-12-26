using Megabonk.BonkWithFriends.Managers.Player;
using TMPro;
using UnityEngine;

namespace Megabonk.BonkWithFriends.HarmonyPatches.UI
{
    // Makes the player invulnerable around reward windows (level-up, chest, shrine): OpenSeconds
    // from when one appears and CloseSeconds after it closes, with a countdown. They all share one
    // timer, or the first to run out would end the others.
    internal static class RewardGrace
    {
        internal const float OpenSeconds = 8f;
        internal const float CloseSeconds = 1f;

        private const string OpenLabel = "You will be vulnerable in";
        private const string CloseLabel = "Grace period";

        private static TextMeshProUGUI _text;
        private static Transform _parent;
        private static string _label;
        private static bool _counting;
        private static bool _warning;
        private static float _noticeUntil;

        internal static bool IsActive =>
            PlayerInvulnerability.Remaining(PlayerInvulnerability.Source.RewardWindow) > 0f;

        // A window opened or its choices were re-rolled, so start a full grace.
        internal static void WindowOpened(Transform window)
        {
            PlayerInvulnerability.Grant(PlayerInvulnerability.Source.RewardWindow, OpenSeconds);
            StartCountdown(window, OpenLabel);
        }

        // Pass null to hide the countdown.
        internal static void WindowClosed(Transform stillVisible = null)
        {
            PlayerInvulnerability.Grant(PlayerInvulnerability.Source.RewardWindow, CloseSeconds);
            if (stillVisible)
                StartCountdown(stillVisible, CloseLabel);
            else
                Hide();
        }

        // For a window without grace (the shady guy).
        internal static void ShowWarning(Transform window, string message)
        {
            if (!EnsureText(window))
                return;

            _counting = false;
            _noticeUntil = 0f;
            _warning = true;
            _text.fontSize = 36;
            _text.color = Color.red;
            _text.text = message;
            _text.enabled = true;
        }

        internal static void HideWarning()
        {
            if (_warning)
                Hide();
        }

        internal static void Tick()
        {
            if (!_counting && _noticeUntil <= 0f)
                return;

            if (!_text || !_parent)
            {
                // The window is gone (floor change). The timer keeps running.
                Hide();
                return;
            }

            if (_counting)
            {
                float remaining = PlayerInvulnerability.Remaining(PlayerInvulnerability.Source.RewardWindow);
                if (remaining > 0f)
                {
                    int seconds = Mathf.FloorToInt(remaining);
                    int milliseconds = Mathf.FloorToInt((remaining - seconds) * 1000);
                    _text.text = $"{_label} {seconds:D2}:{milliseconds:D3}s";
                    return;
                }

                _counting = false;
                _text.text = "You are now vulnerable!";
                _text.color = Color.red;
                _noticeUntil = Time.unscaledTime + 1f;
                return;
            }

            if (Time.unscaledTime >= _noticeUntil)
                Hide();
        }

        internal static void ClearState()
        {
            PlayerInvulnerability.Cancel(PlayerInvulnerability.Source.RewardWindow);
            Hide();
            if (_text)
                _text.transform.SetParent(null);
        }

        private static void StartCountdown(Transform parent, string label)
        {
            if (!EnsureText(parent))
                return;

            _label = label;
            _counting = true;
            _warning = false;
            _noticeUntil = 0f;
            _text.fontSize = 24;
            _text.color = Color.white;
            _text.text = string.Empty;
            _text.enabled = true;
        }

        private static void Hide()
        {
            _counting = false;
            _warning = false;
            _noticeUntil = 0f;
            _parent = null;
            if (_text)
            {
                _text.enabled = false;
                _text.color = Color.white;
            }
        }

        private static bool EnsureText(Transform parent)
        {
            if (!parent)
                return false;

            if (!_text)
            {
                var textObj = new GameObject("RewardGraceCountdown");
                Object.DontDestroyOnLoad(textObj);
                _text = textObj.AddComponent<TextMeshProUGUI>();
                _text.alignment = TextAlignmentOptions.Center;
            }

            _parent = parent;
            _text.transform.SetParent(parent);
            var rect = _text.rectTransform;
            rect.anchorMin = new Vector2(0, 0);
            rect.anchorMax = new Vector2(0, 0);
            rect.pivot = new Vector2(0, 0);
            rect.anchoredPosition = new Vector2(100, 100);
            return true;
        }
    }
}

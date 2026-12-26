using TMPro;
using UnityEngine;

namespace Megabonk.BonkWithFriends.UI.SpawnSync
{
    public static class SpawnSyncUI
    {
        private static TextMeshProUGUI _waitingText;
        private static float _dotAnimTimer = 0f;
        private static int _dotCount = 0;

        public static void Show()
        {
            if (_waitingText == null)
            {
                var go = new GameObject("SpawnSyncWaitingText");
                _waitingText = go.AddComponent<TextMeshProUGUI>();

                var canvas = Object.FindObjectOfType<Canvas>();
                if (canvas != null)
                {
                    _waitingText.transform.SetParent(canvas.transform, false);
                }

                var rectTransform = _waitingText.rectTransform;
                rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
                rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
                rectTransform.pivot = new Vector2(0.5f, 0.5f);
                rectTransform.anchoredPosition = new Vector2(0, 0);
                rectTransform.sizeDelta = new Vector2(800, 100);

                _waitingText.alignment = TextAlignmentOptions.Center;
                _waitingText.fontSize = 48;
                _waitingText.color = Color.white;
                _waitingText.text = "Waiting for other players";

                _waitingText.outlineWidth = 0.2f;
                _waitingText.outlineColor = Color.black;
            }

            _waitingText.enabled = true;
            _dotAnimTimer = 0f;
            _dotCount = 0;
        }

        // Call every frame with unscaled delta time.
        public static void UpdateAnimation(float deltaTime)
        {
            if (_waitingText == null || !_waitingText.enabled)
                return;

            _dotAnimTimer += deltaTime;
            if (_dotAnimTimer >= 1f)
            {
                _dotAnimTimer = 0f;
                _dotCount = (_dotCount + 1) % 4;
                string dots = new string('.', _dotCount);
                _waitingText.text = $"Waiting for other players{dots}";
            }
        }

        public static void Hide()
        {
            if (_waitingText != null)
            {
                _waitingText.enabled = false;
            }
        }

        public static void Destroy()
        {
            if (_waitingText != null && _waitingText.gameObject != null)
            {
                Object.Destroy(_waitingText.gameObject);
                _waitingText = null;
            }
        }
    }
}

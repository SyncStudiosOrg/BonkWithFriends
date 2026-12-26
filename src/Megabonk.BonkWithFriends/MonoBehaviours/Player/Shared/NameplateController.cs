using Megabonk.BonkWithFriends;
using Megabonk.BonkWithFriends.Managers.Voice;

using TMPro;
using Megabonk.BonkWithFriends.MonoBehaviours.Player;
using Megabonk.BonkWithFriends.UI;
using UnityEngine;
using UnityEngine.Rendering;

namespace Megabonk.BonkWithFriends.Player
{
    [RegisterTypeInIl2Cpp]
    public class NameplateController : MonoBehaviour
    {
        // Name text. The parent has the Billboard and sits at _nameplateYOffset. The bar is a child
        // of it, so it follows along.
        private float _nameplateYOffset = 6.5f;
        private float _nameplateFontSize = 14f;
        private float _nameplateRectWidth = 50f;
        private float _nameplateRectHeight = 10f;

        // Health bar size in world units. BarYOffset is relative to the name, negative is below.
        private float _barWidth = 4f;
        private float _barHeight = 0.7f;
        private float _barYOffset = -1.5f;
        private float _barZOffset = -0.02f;   // in front of the background

        // The "curr/max" text on the bar. The font is bigger than the bar on purpose, to be
        // readable from far away. The rect size keeps it from wrapping.
        private float _barTextFontSize = 10f;
        private float _barTextRectWidth = 30f;
        private float _barTextRectHeight = 12f;
        private float _barTextZOffset = -0.04f;  // in front of the fill

        private Color _barBgColor = new Color(0f, 0f, 0f, 0.6f);
        private Color _healthColorLow = new Color(0.85f, 0.1f, 0.1f);
        private Color _healthColorMid = new Color(1f, 0.9f, 0f);
        private Color _healthColorHigh = new Color(0.2f, 0.9f, 0.2f);

        // Farther than this the nameplate grows to stay the same size on screen, up to
        // _maxDistanceScale.
        private float _constantSizeDistance = 25f;
        private float _maxDistanceScale = 8f;

        private NetworkedPlayer _networkedPlayer;
        private Transform _nameplateTransform;
        private Transform _cameraTransform;
        private float _appliedScale = 1f;
        private Transform _fillTransform;
        private Material _fillMaterial;
        private GameObject _barRoot;
        private TextMeshPro _barText;
        private TextMeshPro _voiceIndicator;
        private float _displayedFraction = -1f;   // forces the first update
        private int _displayedCurrentHp = -1;
        private int _displayedMaxHp = -1;

        public void Initialize(string playerName)
        {
            // We're on the model, NetworkedPlayer is on its parent.
            _networkedPlayer = GetComponentInParent<NetworkedPlayer>();

            var nameplateObj = new GameObject($"Nameplate_{playerName}");
            nameplateObj.transform.SetParent(this.transform, false);
            nameplateObj.transform.localPosition = new Vector3(0, _nameplateYOffset, 0);
            nameplateObj.transform.localRotation = Quaternion.identity;
            nameplateObj.AddComponent<Billboard>();
            _nameplateTransform = nameplateObj.transform;

            var textMeshPro = nameplateObj.AddComponent<TextMeshPro>();
            textMeshPro.text = playerName;
            textMeshPro.fontSize = _nameplateFontSize;
            textMeshPro.alignment = TextAlignmentOptions.Center;
            textMeshPro.color = Color.white;
            textMeshPro.outlineColor = Color.black;
            textMeshPro.outlineWidth = 0.3f;
            textMeshPro.alignment = TextAlignmentOptions.Center;
            textMeshPro.verticalAlignment = VerticalAlignmentOptions.Middle;

            var rectTransform = textMeshPro.rectTransform;
            rectTransform.sizeDelta = new Vector2(_nameplateRectWidth, _nameplateRectHeight);

            CreateVoiceIndicator(nameplateObj.transform);
            CreateHealthBar(nameplateObj.transform);
        }

        private void CreateVoiceIndicator(Transform billboardParent)
        {
            var indicatorObj = new GameObject("VoiceIndicator");
            indicatorObj.transform.SetParent(billboardParent, false);
            indicatorObj.transform.localPosition = new Vector3(_nameplateRectWidth * 0.5f + 2f, 0f, -0.02f);
            indicatorObj.transform.localRotation = Quaternion.identity;

            _voiceIndicator = indicatorObj.AddComponent<TextMeshPro>();
            _voiceIndicator.text = "●";
            _voiceIndicator.fontSize = 8f;
            _voiceIndicator.alignment = TextAlignmentOptions.Center;
            _voiceIndicator.verticalAlignment = VerticalAlignmentOptions.Middle;
            _voiceIndicator.color = new Color(0.25f, 1f, 0.45f, 1f);
            _voiceIndicator.outlineColor = Color.black;
            _voiceIndicator.outlineWidth = 0.25f;
            _voiceIndicator.rectTransform.sizeDelta = new Vector2(8f, 8f);
            indicatorObj.SetActive(false);
        }

        private void CreateHealthBar(Transform billboardParent)
        {
            _barRoot = new GameObject("HealthBar");
            _barRoot.transform.SetParent(billboardParent, false);
            _barRoot.transform.localPosition = new Vector3(0, _barYOffset, 0);
            _barRoot.transform.localRotation = Quaternion.identity;

            var bg = GameObject.CreatePrimitive(PrimitiveType.Quad);
            bg.name = "HealthBarBg";
            bg.transform.SetParent(_barRoot.transform, false);
            bg.transform.localPosition = Vector3.zero;
            bg.transform.localScale = new Vector3(_barWidth, _barHeight, 1f);
            DestroyCollider(bg);
            var bgRenderer = bg.GetComponent<Renderer>();
            if (bgRenderer != null)
            {
                var bgMat = new Material(Shader.Find("Sprites/Default"));
                bgMat.color = _barBgColor;
                bgRenderer.material = bgMat;
                DisableShadows(bgRenderer);
            }

            // The fill. Update scales it and moves it so the left edge stays in place.
            var fill = GameObject.CreatePrimitive(PrimitiveType.Quad);
            fill.name = "HealthBarFill";
            fill.transform.SetParent(_barRoot.transform, false);
            fill.transform.localScale = new Vector3(_barWidth, _barHeight, 1f);
            fill.transform.localPosition = new Vector3(0, 0, _barZOffset);
            DestroyCollider(fill);
            var fillRenderer = fill.GetComponent<Renderer>();
            if (fillRenderer != null)
            {
                _fillMaterial = new Material(Shader.Find("Sprites/Default"));
                _fillMaterial.color = _healthColorHigh;
                fillRenderer.material = _fillMaterial;
                DisableShadows(fillRenderer);
            }
            _fillTransform = fill.transform;

            var textGo = new GameObject("HealthBarText");
            textGo.transform.SetParent(_barRoot.transform, false);
            textGo.transform.localPosition = new Vector3(0, 0, _barTextZOffset);
            textGo.transform.localRotation = Quaternion.identity;
            _barText = textGo.AddComponent<TextMeshPro>();
            _barText.fontSize = _barTextFontSize;
            _barText.alignment = TextAlignmentOptions.Center;
            _barText.verticalAlignment = VerticalAlignmentOptions.Middle;
            _barText.color = Color.white;
            _barText.outlineColor = Color.black;
            _barText.outlineWidth = 0.3f;
            _barText.rectTransform.sizeDelta = new Vector2(_barTextRectWidth, _barTextRectHeight);
            _barText.text = "";

            // Hidden until we get their first state (MaxHp is 0 before that).
            _barRoot.SetActive(false);
        }

        private static void DestroyCollider(GameObject go)
        {
            var collider = go.GetComponent<Collider>();
            if (collider != null) Destroy(collider);
        }

        private static void DisableShadows(Renderer r)
        {
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        // PlayerSystem writes the health to NetworkedPlayer.State. Reading it here is cheap and
        // keeps UI code out of the network handler.
        private void Update()
        {
            UpdateVoiceIndicator();
            UpdateDistanceScale();

            if (_fillTransform == null) return;

            bool hasState = _networkedPlayer != null && _networkedPlayer.State.MaxHp > 0;
            bool dead = _networkedPlayer != null && _networkedPlayer.State.IsDead;

            // No bar before the first state, or over a corpse.
            bool show = hasState && !dead;
            if (_barRoot != null && _barRoot.activeSelf != show)
                _barRoot.SetActive(show);
            if (!show)
            {
                _displayedFraction = -1f;   // redraw when it's shown again
                return;
            }

            int currentHp = _networkedPlayer.State.CurrentHp;
            int maxHp = _networkedPlayer.State.MaxHp;

            // Only when the numbers change, to avoid a new string every frame.
            if (_barText != null && (currentHp != _displayedCurrentHp || maxHp != _displayedMaxHp))
            {
                _displayedCurrentHp = currentHp;
                _displayedMaxHp = maxHp;
                _barText.text = $"{currentHp}/{maxHp}";
            }

            float fraction = Mathf.Clamp01((float)currentHp / maxHp);

            if (Mathf.Approximately(fraction, _displayedFraction)) return;
            _displayedFraction = fraction;

            // The quad is 1 unit wide and scales from the center, so move it left to keep the left
            // edge in place.
            _fillTransform.localScale = new Vector3(fraction * _barWidth, _barHeight, 1f);
            _fillTransform.localPosition = new Vector3(
                (fraction - 1f) * _barWidth * 0.5f, 0f, _barZOffset);

            if (_fillMaterial != null)
                _fillMaterial.color = HealthColor(fraction);
        }

        private void UpdateDistanceScale()
        {
            if (_nameplateTransform == null) return;

            // The camera was replaced.
            if (!_cameraTransform)
            {
                var camera = Camera.main;
                if (!camera) return;
                _cameraTransform = camera.transform;
            }

            float distance = Vector3.Distance(_cameraTransform.position, _nameplateTransform.position);
            float scale = Mathf.Clamp(distance / _constantSizeDistance, 1f, _maxDistanceScale);

            if (Mathf.Abs(scale - _appliedScale) < 0.01f) return;
            _appliedScale = scale;
            _nameplateTransform.localScale = Vector3.one * scale;

            // Grow upwards, so the bar never sinks into the model.
            float barBottom = -_barYOffset + _barHeight * 0.5f;
            _nameplateTransform.localPosition = new Vector3(0f, _nameplateYOffset + (scale - 1f) * barBottom, 0f);
        }

        private void UpdateVoiceIndicator()
        {
            if (_voiceIndicator == null) return;

            bool speaking = _networkedPlayer != null &&
                VoiceChatManager.Instance != null &&
                VoiceChatManager.Instance.IsSpeakerSpeaking(_networkedPlayer.SteamId);

            if (_voiceIndicator.gameObject.activeSelf != speaking)
                _voiceIndicator.gameObject.SetActive(speaking);
        }

        private Color HealthColor(float f)
        {
            return f >= 0.5f
                ? Color.Lerp(_healthColorMid, _healthColorHigh, (f - 0.5f) * 2f)
                : Color.Lerp(_healthColorLow, _healthColorMid, f * 2f);
        }
    }
}

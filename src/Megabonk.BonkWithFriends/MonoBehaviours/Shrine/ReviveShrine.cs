using Megabonk.BonkWithFriends;
using System;
using System.Collections;

using Assets.Scripts.Managers;
using Il2CppInterop.Runtime.Injection;
using TMPro;
using Megabonk.BonkWithFriends.HarmonyPatches.Player;
using Megabonk.BonkWithFriends.Managers.Player;
using Megabonk.BonkWithFriends.Managers.Revive;
using Megabonk.BonkWithFriends.MonoBehaviours.Camera;
using Megabonk.BonkWithFriends.Networking.Messages.Client;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Steam;
using Megabonk.BonkWithFriends.Steam;
using Megabonk.BonkWithFriends.UI;
using Steamworks;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Components
{
    [RegisterTypeInIl2Cpp]
    public class ReviveShrine : MonoBehaviour
    {
        public ReviveShrine(IntPtr ptr) : base(ptr) { }
        public ReviveShrine() : base(ClassInjector.DerivedConstructorPointer<ReviveShrine>())
            => ClassInjector.DerivedConstructorBody(this);

        private float _interactRadius = 4.5f;
        private float _indicatorScale = 3.6f;
        private float _indicatorYOffset = 0.9f;
        private float _pulseBaseScale = 4.2f;             // size of the outer ring, keep above _indicatorScale
        private float _pulseAmplitudeIdle = 0.5f;
        private float _pulseAmplitudeInteracting = 0.8f;
        private float _pulseSpeedIdle = 2f;
        private float _pulseSpeedInteracting = 8f;
        private float _rotationSpeed = 30f;               // degrees per second
        private float _promptYOffset = 2.6f;
        private int _promptFontSize = 8;
        private float _destroyDuration = 0.5f;
        private float _destroyIndicatorStartScale = 2.3f;
        private float _destroyIndicatorGrowth = 0.8f;
        private float _destroyPulseStartScale = 4.2f;
        private float _destroyPulseGrowth = 1.7f;
        private Color _baseEmissionColor = Color.cyan * 3f;

        private ulong _deadPlayerSteamId;
        private string _deadPlayerName;
        private GameObject _visualIndicator;
        private GameObject _pulseEffect;
        private GameObject _promptObject;
        private TextMeshPro _promptText;
        private bool _isInteracting;
        private float _pulseTimer;

        public ulong DeadPlayerSteamId => _deadPlayerSteamId;

        public void Initialize(ulong deadPlayerSteamId, string deadPlayerName)
        {
            _deadPlayerSteamId = deadPlayerSteamId;
            _deadPlayerName = deadPlayerName;

            CreateVisuals();
            CreatePromptUI();

            ModLogger.Msg(
                $"[ReviveShrine] Spawned for {_deadPlayerName} (SteamID: {_deadPlayerSteamId})");
        }

        private void CreateVisuals()
        {
            _visualIndicator = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            _visualIndicator.transform.SetParent(transform);
            _visualIndicator.transform.localPosition = Vector3.up * _indicatorYOffset;
            _visualIndicator.transform.localScale = Vector3.one * _indicatorScale;

            // We check the distance ourselves, so no collider.
            var collider = _visualIndicator.GetComponent<Collider>();
            if (collider != null) Destroy(collider);

            var renderer = _visualIndicator.GetComponent<Renderer>();
            if (renderer != null)
            {
                var mat = new Material(Shader.Find("Standard"));
                mat.SetColor("_Color", new Color(0f, 1f, 1f, 0.8f));
                mat.SetColor("_EmissionColor", _baseEmissionColor);
                mat.EnableKeyword("_EMISSION");
                mat.SetFloat("_Metallic", 0.5f);
                mat.SetFloat("_Glossiness", 0.8f);
                renderer.material = mat;
            }

            _pulseEffect = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            _pulseEffect.transform.SetParent(transform);
            _pulseEffect.transform.localPosition = Vector3.up * _indicatorYOffset;
            _pulseEffect.transform.localScale = Vector3.one * _pulseBaseScale;

            var pulseCollider = _pulseEffect.GetComponent<Collider>();
            if (pulseCollider != null) Destroy(pulseCollider);

            var pulseRenderer = _pulseEffect.GetComponent<Renderer>();
            if (pulseRenderer != null)
            {
                var pulseMat = new Material(Shader.Find("Standard"));
                pulseMat.SetColor("_Color", new Color(0f, 1f, 1f, 0.2f));
                pulseMat.SetColor("_EmissionColor", Color.cyan * 1.5f);
                pulseMat.EnableKeyword("_EMISSION");
                pulseMat.SetFloat("_Metallic", 0f);
                pulseMat.SetFloat("_Glossiness", 1f);

                pulseMat.SetFloat("_Mode", 3); // transparent
                pulseMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                pulseMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                pulseMat.SetInt("_ZWrite", 0);
                pulseMat.DisableKeyword("_ALPHATEST_ON");
                pulseMat.EnableKeyword("_ALPHABLEND_ON");
                pulseMat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                pulseMat.renderQueue = 3000;

                pulseRenderer.material = pulseMat;
            }
        }

        private void CreatePromptUI()
        {
            _promptObject = new GameObject("RevivePrompt");
            _promptObject.transform.SetParent(transform);
            _promptObject.transform.localPosition = Vector3.up * _promptYOffset;
            _promptObject.transform.localRotation = Quaternion.identity;

            _promptObject.AddComponent<Billboard>();

            _promptText = _promptObject.AddComponent<TextMeshPro>();
            _promptText.text = $"[{GetInteractButtonLabel()}] Revive {_deadPlayerName}";
            _promptText.fontSize = _promptFontSize;
            _promptText.alignment = TextAlignmentOptions.Center;
            _promptText.verticalAlignment = VerticalAlignmentOptions.Middle;
            _promptText.color = Color.white;
            _promptText.outlineColor = Color.black;
            _promptText.outlineWidth = 0.3f;

            var rectTransform = _promptText.rectTransform;
            rectTransform.sizeDelta = new Vector2(30, 10);

            _promptObject.SetActive(false);
        }

        private void Update()
        {
            if (_isInteracting)
            {
                UpdateInteractingVisuals();
                return;
            }

            _pulseTimer += Time.deltaTime * _pulseSpeedIdle;
            if (_pulseEffect != null)
            {
                float scale = _pulseBaseScale + Mathf.Sin(_pulseTimer) * _pulseAmplitudeIdle;
                _pulseEffect.transform.localScale = Vector3.one * scale;
            }

            if (_visualIndicator != null)
            {
                _visualIndicator.transform.Rotate(Vector3.up, _rotationSpeed * Time.deltaTime);
            }

            CheckForInteraction();
        }

        private void UpdateInteractingVisuals()
        {
            _pulseTimer += Time.deltaTime * _pulseSpeedInteracting;
            if (_pulseEffect != null)
            {
                float scale = _pulseBaseScale + Mathf.Sin(_pulseTimer) * _pulseAmplitudeInteracting;
                _pulseEffect.transform.localScale = Vector3.one * scale;
            }

            if (_visualIndicator != null)
            {
                var renderer = _visualIndicator.GetComponent<Renderer>();
                if (renderer != null)
                {
                    float t = (Mathf.Sin(_pulseTimer * 2f) + 1f) * 0.5f;
                    var emissionColor = Color.Lerp(_baseEmissionColor, Color.white * 5f, t);
                    renderer.material.SetColor("_EmissionColor", emissionColor);
                }
            }
        }

        private void CheckForInteraction()
        {
            var localPlayer = GameManager.Instance?.player;
            if (localPlayer == null)
            {
                HidePrompt();
                return;
            }

            if (localPlayer.inventory?.playerHealth?.hp <= 0)
            {
                HidePrompt();
                return;
            }

            float distance = Vector3.Distance(transform.position, localPlayer.transform.position);

            if (distance <= _interactRadius)
            {
                ShowPrompt(distance);

                // The game's own Interact action, so rebinding and controllers work.
                if (MyInputManager.GetButtonDown(MyInputManager.Interact))
                {
                    TryRevive();
                }
            }
            else
            {
                HidePrompt();
            }
        }

        private void ShowPrompt(float distance)
        {
            if (_promptObject == null) return;

            if (!_promptObject.activeSelf && !_isInteracting && _promptText != null)
            {
                // Update it every time, the device or binding may have changed.
                _promptText.text = $"[{GetInteractButtonLabel()}] Revive {_deadPlayerName}";
            }

            _promptObject.SetActive(true);

            float alpha = 1f - (distance / _interactRadius) * 0.5f;
            _promptText.alpha = Mathf.Clamp01(alpha);
        }

        // The key or button for Interact, like "E". Just "Interact" if Rewired doesn't know.
        private static string GetInteractButtonLabel()
        {
            try
            {
                var player = MyInputManager.GetPlayer();
                var controller = MyInputManager.currentController;
                if (player != null && controller != null)
                {
                    var map = player.controllers.maps.GetFirstElementMapWithAction(controller, MyInputManager.Interact, true);
                    if (map != null && !string.IsNullOrEmpty(map.elementIdentifierName))
                        return map.elementIdentifierName;
                }
            }
            catch
            {
                // Rewired isn't ready during some scene changes.
            }

            return "Interact";
        }

        private void HidePrompt()
        {
            if (_promptObject != null)
            {
                _promptObject.SetActive(false);
            }
        }

        private void TryRevive()
        {
            if (_isInteracting) return;
            _isInteracting = true;

            if (_promptText != null)
            {
                _promptText.text = $"Reviving {_deadPlayerName}...";
                _promptText.color = Color.cyan;
            }

            ModLogger.Msg(
                $"[ReviveShrine] Player initiating revive for {_deadPlayerName}...");

            if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
            {
                SteamNetworkClient.Instance.SendMessage(new PlayerReviveRequestMessage
                {
                    DeadPlayerSteamId = _deadPlayerSteamId,
                    RevivePosition = transform.position
                });

                ModLogger.Msg(
                    "[ReviveShrine] Sent revive request to host");
            }
            else if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                ProcessRevive(LocalSteamIdentity.UserId.m_SteamID);
            }
        }

        // Host: revives the player and tells every client.
        public void ProcessRevive(ulong reviverSteamId)
        {
            ModLogger.Msg(
                $"[ReviveShrine] Host processing revive for player {_deadPlayerSteamId}");

            SteamNetworkServer.Instance?.BroadcastMessage(new PlayerRevivedMessage
            {
                PlayerSteamId = _deadPlayerSteamId,
                ReviverSteamId = reviverSteamId,
                RevivePosition = transform.position
            });

            if (reviverSteamId == LocalSteamIdentity.UserId.m_SteamID)
                Managers.Party.TeamStats.AddLocalRevive();

            ExecuteRevive();

            CoroutineRunner.Start(DestroyWithEffect());
        }

        // Runs on every client when the revive message arrives.
        public void ExecuteRevive() => RevivePlayer(_deadPlayerSteamId, transform.position);

        internal static void RevivePlayer(ulong steamId, Vector3 position)
        {
            var remotePlayer = Managers.MatchContext.Current?.RemotePlayers.GetPlayer(new CSteamID(steamId));

            if (remotePlayer != null)
            {
                // State is a struct, so change a copy and write it back.
                var state = remotePlayer.State;
                state.IsDead = false;
                state.CurrentHp = state.MaxHp;
                state.Shield = state.MaxShield;
                remotePlayer.State = state;

                if (remotePlayer.ModelInstance != null)
                    remotePlayer.ModelInstance.SetActive(true);
                remotePlayer.transform.position = position;

                ModLogger.Msg(
                    $"[ReviveShrine] Revived remote player {steamId}");
            }
            else if (Managers.MatchContext.Current?.LocalPlayer.GetLocalSteamId().m_SteamID == steamId)
            {
                Managers.MatchContext.Current?.LocalPlayer.ReviveLocalPlayer(position);
            }
        }

        private IEnumerator DestroyWithEffect()
        {
            if (_promptText != null)
            {
                _promptText.text = "Revived!";
                _promptText.color = Color.green;
            }

            float duration = _destroyDuration;
            float elapsed = 0f;

            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                float t = elapsed / duration;

                if (_visualIndicator != null)
                {
                    _visualIndicator.transform.localScale =
                        Vector3.one * (_destroyIndicatorStartScale + t * _destroyIndicatorGrowth);
                    var renderer = _visualIndicator.GetComponent<Renderer>();
                    if (renderer != null)
                    {
                        var color = renderer.material.color;
                        color.a = 1f - t;
                        renderer.material.SetColor("_Color", color);
                    }
                }

                if (_pulseEffect != null)
                {
                    _pulseEffect.transform.localScale =
                        Vector3.one * (_destroyPulseStartScale + t * _destroyPulseGrowth);
                }

                yield return null;

                // This runs on CoroutineRunner, so it goes on when a floor change destroys the
                // shrine.
                if (!this)
                    yield break;
            }

            ModLogger.Msg(
                $"[ReviveShrine] Destroying shrine for {_deadPlayerName}");

            Destroy(gameObject);
        }

        private void OnDestroy()
        {
            Managers.MatchContext.Current?.ReviveShrines.RemoveShrine(_deadPlayerSteamId, this);
        }

        private void OnDrawGizmos()
        {
            Gizmos.color = Color.cyan;
            Gizmos.DrawWireSphere(transform.position, _interactRadius);
        }
    }
}

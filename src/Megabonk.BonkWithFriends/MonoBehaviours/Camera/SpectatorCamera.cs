using Megabonk.BonkWithFriends;
using Assets.Scripts.Actors.Enemies;
using Assets.Scripts.Camera;
using Assets.Scripts.Managers;
using Assets.Scripts.Utility;
using Megabonk.BonkWithFriends.Managers.Player;
using System.Linq;
using TMPro;
using Megabonk.BonkWithFriends.MonoBehaviours.Player;
using Steamworks;
using UnityEngine;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace Megabonk.BonkWithFriends.MonoBehaviours.Camera
{
    [RegisterTypeInIl2Cpp]
    public class SpectatorCamera : MonoBehaviour
    {
        private const float CAMERA_DISTANCE = 10f;
        private const float CAMERA_RADIUS = 0.3f;
        private const float SMOOTH_SPEED = 30f;         // zoom smoothing
        private const float POSITION_SMOOTH = 0.03f;
        private const float PLAYER_FEET_OFFSET = 2.5f;  // height above the player's feet

        private CameraState _originalCameraState;
        private Transform _targetTransform;
        private string _targetPlayerName = "";
        private int _targetIndex = -1;
        private bool _isFollowingTarget = false;

        private List<NetworkedPlayer> _alivePlayerCache = new List<NetworkedPlayer>();

        private float _currentDistance = CAMERA_DISTANCE;
        // Keep this as an Il2Cpp array. A managed one would be copied on every call.
        private Il2CppStructArray<RaycastHit> _sphereCastHits = new Il2CppStructArray<RaycastHit>(64);
        private float _yaw = 0f;
        private float _pitch = 10f;
        private Vector3 _lookRotation;
        private Vector3 _desiredLookRotation;
        private Vector3 _smoothedTargetPosition = Vector3.zero;

        private GameObject _deathMessageUI;
        private GameObject _spectatorInfoUI;
        private TextMeshProUGUI _deathMessageText;
        private TextMeshProUGUI _spectatorNameText;
        private TextMeshProUGUI _spectatorHintText;
        private bool _isUIInitialized = false;

        private bool _wasLeftClickPressed = false;
        private bool _wasRightClickPressed = false;

        public bool IsFollowingTarget => _isFollowingTarget;

        void Awake()
        {
            ModLogger.Msg("[SpectatorCamera] Initialized");
        }

        void OnDestroy()
        {
            ResetToLocalPlayer();

            if (_deathMessageUI) Destroy(_deathMessageUI);
            if (_spectatorInfoUI) Destroy(_spectatorInfoUI);
        }

        private float _nextActivateRetryTime;

        void Update()
        {
            if (!_isFollowingTarget)
            {
                // We may have died before the other avatars existed, so nobody was found to watch.
                // Keep trying.
                if (Time.unscaledTime >= _nextActivateRetryTime)
                {
                    _nextActivateRetryTime = Time.unscaledTime + 1f;

                    var localPlayer = Managers.MatchContext.Current?.LocalPlayer;
                    if (localPlayer?.IsInitialized == true && localPlayer.LocalPlayerState.IsDead)
                        ActivateSpectatorMode();
                }
                return;
            }

            HandleInput();
        }

        void LateUpdate()
        {
            if (!_isFollowingTarget || _targetTransform == null) return;
            if (GameManager.Instance?.playerCamera?.camera == null) return;

            UpdateCameraPosition();
        }

        public void ActivateSpectatorMode()
        {
            RefreshAlivePlayerCache();

            var firstAlive = _alivePlayerCache.FirstOrDefault();

            if (firstAlive == null)
            {
                ModLogger.Msg("[SpectatorCamera] No alive teammate visible yet — will retry from Update");
                return;
            }

            SwitchToPlayer(firstAlive.SteamId);
            ModLogger.Msg($"[SpectatorCamera] Activated - spectating {firstAlive.SteamId}");
        }

        public void ResetToLocalPlayer()
        {
            if (!_isFollowingTarget) return;

            RestoreOriginalCamera();

            var playerCam = GameManager.Instance?.playerCamera;
            if (playerCam != null)
            {
                playerCam.enabled = true;
            }

            _isFollowingTarget = false;
            _targetTransform = null;
            _targetPlayerName = "";
            _targetIndex = -1;
            _lookRotation = Vector3.zero;
            _desiredLookRotation = Vector3.zero;
            _smoothedTargetPosition = Vector3.zero;
            _currentDistance = CAMERA_DISTANCE;

            UpdateUI();

            ModLogger.Msg("[SpectatorCamera] Returned to local player");
        }

        private void HandleLookInput()
        {
            var input = GameManager.Instance?.player?.playerInput;
            if (!input || MyTime.paused || Cursor.lockState != CursorLockMode.Locked ||
                UiManager.Instance?.encounterWindows?.encounterInProgress == true || PlayerInput.IsConsoleOpen())
                return;

            // Dying turns off PlayerInput.Update. ManualRotation keeps vanilla's bindings,
            // sensitivity, inversion and smoothing, and only changes these two fields. Put them
            // back afterwards.
            var savedRotation = input.cameraRotation;
            var savedDesiredRotation = input.desiredCameraRotation;
            try
            {
                input.cameraRotation = _lookRotation;
                input.desiredCameraRotation = _desiredLookRotation;
                input.ManualRotation();
                _lookRotation = input.cameraRotation;
                _desiredLookRotation = input.desiredCameraRotation;
                _yaw = _lookRotation.y;
                _pitch = _lookRotation.x;
            }
            finally
            {
                input.cameraRotation = savedRotation;
                input.desiredCameraRotation = savedDesiredRotation;
            }
        }

        private void HandleInput()
        {
            HandleLookInput();

            bool leftClick = Input.GetMouseButton(0);
            bool rightClick = Input.GetMouseButton(1);
            // Xbox buttons on Windows: X = 2, A = 0.
            bool previousPressed = Input.GetKeyDown(KeyCode.JoystickButton2);
            bool nextPressed = Input.GetKeyDown(KeyCode.JoystickButton0);

            if (previousPressed || (leftClick && !_wasLeftClickPressed))
            {
                PreviousPlayer();
            }
            else if (nextPressed || (rightClick && !_wasRightClickPressed))
            {
                NextPlayer();
            }

            _wasLeftClickPressed = leftClick;
            _wasRightClickPressed = rightClick;
        }

        private void NextPlayer()
        {
            RefreshAlivePlayerCache();
            if (_alivePlayerCache.Count == 0) return;

            _targetIndex++;
            if (_targetIndex >= _alivePlayerCache.Count) _targetIndex = 0;

            SwitchToPlayer(_alivePlayerCache[_targetIndex].SteamId);
        }

        private void PreviousPlayer()
        {
            RefreshAlivePlayerCache();
            if (_alivePlayerCache.Count == 0) return;

            _targetIndex--;
            if (_targetIndex < 0) _targetIndex = _alivePlayerCache.Count - 1;

            SwitchToPlayer(_alivePlayerCache[_targetIndex].SteamId);
        }

        private void SwitchToPlayer(ulong steamId)
        {
            SaveOriginalCamera();

            var playerCam = GameManager.Instance?.playerCamera;
            if (playerCam != null && playerCam.enabled)
            {
                playerCam.enabled = false;
            }

            RefreshAlivePlayerCache();
            var target = _alivePlayerCache.FirstOrDefault(p => p.SteamId == steamId);

            if (target == null) return;

            string playerName = SteamFriends.GetFriendPersonaName(new CSteamID(steamId));

            _targetIndex = _alivePlayerCache.IndexOf(target);
            _targetPlayerName = $"{playerName}";
            _targetTransform = target.transform;
            _isFollowingTarget = true;

            if (GameManager.Instance?.playerCamera?.camera != null)
            {
                var cameraEuler = GameManager.Instance.playerCamera.camera.transform.eulerAngles;
                _yaw = cameraEuler.y;
                _pitch = cameraEuler.x;
                if (_pitch > 180f) _pitch -= 360f;
            }
            else
            {
                _yaw = 0f;
                _pitch = 10f;
            }

            _currentDistance = CAMERA_DISTANCE;
            _smoothedTargetPosition = Vector3.zero;
            _lookRotation = new Vector3(_pitch, _yaw, 0f);
            _desiredLookRotation = _lookRotation;

            UpdateUI();

            ModLogger.Msg(
                $"[SpectatorCamera] Switched to player {_targetPlayerName}");
        }

        private void RefreshAlivePlayerCache()
        {
            // Stays empty without a match.
            _alivePlayerCache.Clear();
            Managers.MatchContext.Current?.RemotePlayers.FillAlivePlayers(_alivePlayerCache);
        }

        private void UpdateCameraPosition()
        {
            var cameraTransform = GameManager.Instance.playerCamera.camera.transform;

            Vector3 rawTargetPosition = _targetTransform.position;
            rawTargetPosition.y += PLAYER_FEET_OFFSET;

            if (_smoothedTargetPosition == Vector3.zero)
            {
                _smoothedTargetPosition = rawTargetPosition;
            }
            else
            {
                float t = Mathf.Clamp01(Time.deltaTime / POSITION_SMOOTH);
                _smoothedTargetPosition = Vector3.Lerp(_smoothedTargetPosition, rawTargetPosition, t);
            }

            Quaternion rotation = Quaternion.Euler(_pitch, _yaw, 0f);
            Vector3 cameraDirection = rotation * Vector3.back;

            float safeDistance = GetSafeDistance(_smoothedTargetPosition, cameraDirection, CAMERA_DISTANCE);

            float speed = Mathf.Clamp01(Time.deltaTime * SMOOTH_SPEED);
            _currentDistance = Mathf.Lerp(_currentDistance, safeDistance, speed);

            Vector3 finalPosition = _smoothedTargetPosition + cameraDirection * _currentDistance;
            cameraTransform.position = finalPosition;
            cameraTransform.LookAt(_smoothedTargetPosition);
        }

        private float GetSafeDistance(Vector3 targetPosition, Vector3 cameraDirection, float desiredDistance)
        {
            Ray ray = new Ray(targetPosition, cameraDirection);
            int layerMask = ~GameManager.Instance.whatIsPlayer;

            int hitCount;
            while ((hitCount = Physics.SphereCastNonAlloc(
                ray,
                CAMERA_RADIUS,
                _sphereCastHits,
                desiredDistance,
                layerMask,
                QueryTriggerInteraction.Ignore)) == _sphereCastHits.Length)
            {
                // The buffer is full, so we may have missed a hit. Make it bigger, or the camera
                // could clip.
                _sphereCastHits = new Il2CppStructArray<RaycastHit>(_sphereCastHits.Length * 2);
            }

            float closestDistance = desiredDistance;

            for (int i = 0; i < hitCount; i++)
            {
                var hit = _sphereCastHits[i];
                if (hit.collider == null) continue;

                GameObject obj = hit.collider.gameObject;

                if (obj.CompareTag("MainCamera")) continue;
                if (obj.CompareTag("Player")) continue;
                if (obj.CompareTag("CameraFade")) continue;
                if (obj.CompareTag("CameraIgnore")) continue;
                if (obj.CompareTag("Ignore")) continue;
                if (obj.CompareTag("Interactable")) continue;
                if (obj.GetComponentInChildren<Enemy>() != null) continue;

                if (_targetTransform != null && obj.transform.IsChildOf(_targetTransform))
                {
                    continue;
                }

                if (hit.distance < closestDistance)
                {
                    closestDistance = hit.distance;
                }
            }

            return closestDistance;
        }

        private void SaveOriginalCamera()
        {
            if (_originalCameraState != null) return;

            var cam = GameManager.Instance?.playerCamera;
            if (cam == null || cam.camera == null) return;

            _originalCameraState = new CameraState
            {
                Position = cam.camera.transform.position,
                Rotation = cam.camera.transform.rotation
            };
        }

        private void RestoreOriginalCamera()
        {
            if (_originalCameraState == null) return;

            var cam = GameManager.Instance?.playerCamera;
            if (cam == null || cam.camera == null) return;

            cam.camera.transform.position = _originalCameraState.Position;
            cam.camera.transform.rotation = _originalCameraState.Rotation;

            cam.UpdateZoom();

            _originalCameraState = null;
        }

        private void CreateUI()
        {
            var canvasParent = UiManager.Instance.encounterWindows.transform;

            _deathMessageUI = new GameObject("SpectatorDeathMessage");
            _deathMessageUI.transform.SetParent(canvasParent, false);

            var deathRect = _deathMessageUI.AddComponent<RectTransform>();
            deathRect.anchorMin = new Vector2(0.5f, 1f);
            deathRect.anchorMax = new Vector2(0.5f, 1f);
            deathRect.pivot = new Vector2(0.5f, 1f);
            deathRect.anchoredPosition = new Vector2(0, -50);
            deathRect.sizeDelta = new Vector2(800, 100);

            _deathMessageText = _deathMessageUI.AddComponent<TextMeshProUGUI>();
            _deathMessageText.text = "skill issue, git gud!";
            _deathMessageText.fontSize = 72;
            _deathMessageText.fontStyle = FontStyles.Bold;
            _deathMessageText.color = Color.red;
            _deathMessageText.alignment = TextAlignmentOptions.Center;
            _deathMessageUI.SetActive(false);

            _spectatorInfoUI = new GameObject("SpectatorInfo");
            _spectatorInfoUI.transform.SetParent(canvasParent, false);

            var spectatorRect = _spectatorInfoUI.AddComponent<RectTransform>();
            spectatorRect.anchorMin = new Vector2(0.5f, 0f);
            spectatorRect.anchorMax = new Vector2(0.5f, 0f);
            spectatorRect.pivot = new Vector2(0.5f, 0f);
            spectatorRect.anchoredPosition = new Vector2(0, 20);
            spectatorRect.sizeDelta = new Vector2(800, 120);

            GameObject nameTextObj = new GameObject("PlayerName");
            nameTextObj.transform.SetParent(_spectatorInfoUI.transform, false);

            var nameRect = nameTextObj.AddComponent<RectTransform>();
            nameRect.anchorMin = new Vector2(0, 1f);
            nameRect.anchorMax = new Vector2(1f, 1f);
            nameRect.pivot = new Vector2(0.5f, 1f);
            nameRect.anchoredPosition = new Vector2(0, -20);
            nameRect.sizeDelta = new Vector2(0, 50);

            _spectatorNameText = nameTextObj.AddComponent<TextMeshProUGUI>();
            _spectatorNameText.fontSize = 36;
            _spectatorNameText.fontStyle = FontStyles.Bold;
            _spectatorNameText.color = Color.white;
            _spectatorNameText.alignment = TextAlignmentOptions.Center;

            GameObject hintTextObj = new GameObject("Hint");
            hintTextObj.transform.SetParent(_spectatorInfoUI.transform, false);

            var hintRect = hintTextObj.AddComponent<RectTransform>();
            hintRect.anchorMin = new Vector2(0, 1f);
            hintRect.anchorMax = new Vector2(1f, 1f);
            hintRect.pivot = new Vector2(0.5f, 1f);
            hintRect.anchoredPosition = new Vector2(0, -75);
            hintRect.sizeDelta = new Vector2(0, 30);

            _spectatorHintText = hintTextObj.AddComponent<TextMeshProUGUI>();
            _spectatorHintText.text = "Mouse / Right Stick: Look | X / Left Click: Previous | A / Right Click: Next";
            _spectatorHintText.fontSize = 20;
            _spectatorHintText.color = new Color(1f, 1f, 1f, 0.7f);
            _spectatorHintText.alignment = TextAlignmentOptions.Center;

            _spectatorInfoUI.SetActive(false);
        }

        private void UpdateUI()
        {
            if (!_isUIInitialized)
            {
                CreateUI();
                _isUIInitialized = true;
            }

            if (_isFollowingTarget)
            {
                _deathMessageUI.SetActive(true);
                _spectatorInfoUI.SetActive(true);

                int totalPlayers = _alivePlayerCache.Count;
                _spectatorNameText.text = $"Spectating: {_targetPlayerName} ({_targetIndex + 1}/{totalPlayers})";
            }
            else
            {
                _deathMessageUI.SetActive(false);
                _spectatorInfoUI.SetActive(false);
            }
        }

        private class CameraState
        {
            public Vector3 Position;
            public Quaternion Rotation;
        }
    }
}

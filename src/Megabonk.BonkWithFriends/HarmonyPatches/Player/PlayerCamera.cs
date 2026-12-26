using HarmonyLib;

using Assets.Scripts.Camera;
using Megabonk.BonkWithFriends.MonoBehaviours.Camera;
using UnityEngine;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Player
{
    [HarmonyPatch(typeof(PlayerCamera))]
    public static class PlayerCameraPatches
    {
        private static SpectatorCamera _spectatorCamera;

        private static SpectatorCamera GetSpectatorCamera()
        {
            if (_spectatorCamera != null) return _spectatorCamera;

            _spectatorCamera = Object.FindObjectOfType<SpectatorCamera>();

            if (_spectatorCamera == null)
            {
                var go = new GameObject("SpectatorCamera");
                Object.DontDestroyOnLoad(go);
                _spectatorCamera = go.AddComponent<SpectatorCamera>();

                ModLogger.Msg("[PlayerCameraPatches] Created SpectatorCamera");
            }

            return _spectatorCamera;
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(PlayerCamera.CameraInput))]
        public static bool CameraInput_Prefix(PlayerCamera __instance, Vector3 playerRotation)
        {
            var spectatorCamera = _spectatorCamera;

            if (spectatorCamera != null && spectatorCamera.IsFollowingTarget)
            {
                // The dead player's input is off, so SpectatorCamera reads it itself.
                return false;
            }

            return true;
        }

        public static bool IsSpectatorActive =>
            _spectatorCamera != null && _spectatorCamera.IsFollowingTarget;

        public static void ActivateSpectatorMode()
        {
            var spectatorCamera = GetSpectatorCamera();
            if (spectatorCamera != null)
            {
                spectatorCamera.ActivateSpectatorMode();
            }
        }

        public static void DeactivateSpectatorMode()
        {
            if (_spectatorCamera != null)
            {
                var spectatorCamera = _spectatorCamera;
                _spectatorCamera = null;
                try
                {
                    spectatorCamera.ResetToLocalPlayer();
                }
                finally
                {
                    // Its labels can be gone with the old scene and throw. Always remove the
                    // camera.
                    Object.Destroy(spectatorCamera.gameObject);
                }
            }
        }

        internal static void RestoreAfterRevive()
        {
            DeactivateSpectatorMode();
            var camera = GameManager.Instance?.playerCamera;
            if (!camera) return;

            // Only undo the death camera if it ran, otherwise keep the player's view mode.
            var state = camera.GetCameraState();
            if (state == PlayerCamera.ECameraState.Death)
            {
                if (camera.deathCamera) camera.HideDeathCamera();
                camera.SetCameraState(PlayerCamera.ECameraState.Player3rd);
            }

            camera.enabled = true;
            camera.UpdateZoom();
            ModLogger.Msg($"[PlayerCameraPatches] Revive: camera restored (state was {state}).");
        }
    }
}

using Megabonk.BonkWithFriends.MonoBehaviours.Player;
using Steamworks;
using System;
using System.Collections.Generic;
using System.Linq;

using Assets.Scripts._Data;
using Assets.Scripts._Data.Hats;
using Assets.Scripts.Camera;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Managers.Player
{
    public class RemotePlayerManager : IDisposable
    {
        public struct PlayerTarget
        {
            public Transform Transform;
            public Rigidbody Rigidbody;
        }

        private RemotePlayerStateManager _state;
        public bool IsInitialized => _state != null;

        // Cached because this runs every frame and on every enemy death, and it saves a
        // GetComponent and a detoured .transform read. Fetched again when the avatar is replaced or
        // destroyed.
        private NetworkedPlayer _cachedLocalPlayer;
        private Rigidbody _cachedLocalRigidbody;
        private Transform _cachedLocalTransform;

        // Colors are given out by sorted Steam id so they don't depend on join order. Bright, to be
        // readable on the minimap.
        private static readonly Color[] RemotePlayerColors =
        {
            new Color(0.10f, 0.85f, 1.00f, 1.00f), // cyan
            new Color(1.00f, 0.35f, 0.75f, 1.00f), // pink
            new Color(1.00f, 0.65f, 0.10f, 1.00f), // orange
            new Color(0.45f, 1.00f, 0.25f, 1.00f), // lime
            new Color(0.65f, 0.40f, 1.00f, 1.00f), // violet
            new Color(1.00f, 0.90f, 0.15f, 1.00f), // yellow
            new Color(0.20f, 0.45f, 1.00f, 1.00f), // blue
            new Color(1.00f, 0.25f, 0.20f, 1.00f)  // red
        };

        public int PlayerCount => _state?.PlayerCount ?? 0;

        public Color GetPlayerColor(ulong steamId)
        {
            // Counts directly because GetAllPlayers() allocates.
            int index = _state?.CountPlayersBefore(steamId) ?? 0;
            return RemotePlayerColors[index % RemotePlayerColors.Length];
        }

        #region Remote Combat State Access

        public RemoteCombatState GetCombatState(CSteamID steamId)
        {
            var player = GetPlayer(steamId);
            if (player == null) return null;
            return player.CombatState;
        }

        #endregion

        public void Initialize()
        {
            if (_state != null)
            {
                ModLogger.Warning("[RemotePlayerManager] Already initialized - clearing previous state");
                Shutdown();
            }

            _state = new RemotePlayerStateManager();

            ModLogger.Msg("[RemotePlayerManager] Initialized");
        }

        public void Shutdown()
        {
            // Do this before the _state check. These are scene objects and must always be released.
            _cachedLocalPlayer = null;
            _cachedLocalRigidbody = null;
            _cachedLocalTransform = null;

            if (_state == null)
            {
                ModLogger.Warning(
                    "[RemotePlayerManager] Shutdown called but not initialized");
                return;
            }

            _state.Dispose();
            _state = null;

            ModLogger.Msg("[RemotePlayerManager] Shutdown complete");
        }

        public void ClearState() => Shutdown();

        public void Dispose() => Shutdown();

        public void OnGameStarted(CSteamID steamId, ECharacter character, ESkinType skinType, EHat hat)
        {
            if (_state == null)
            {
                ModLogger.Error(
                    "[RemotePlayerManager] Cannot create player - not initialized! Call Initialize() first.");
                return;
            }

            _state.CreatePlayer(steamId, character, skinType, hat);
        }

        public void OnPlayerLeft(CSteamID steamId)
        {
            if (_state == null)
            {
                ModLogger.Warning(
                    "[RemotePlayerManager] Cannot remove player - not initialized");
                return;
            }

            _state.RemovePlayer(steamId);
        }

        public NetworkedPlayer GetPlayer(CSteamID steamId)
        {
            if (_state == null) return null;
            return _state.GetPlayer(steamId);
        }

        public IEnumerable<NetworkedPlayer> GetAllPlayers()
        {
            if (_state == null) return Enumerable.Empty<NetworkedPlayer>();
            return _state.GetAllPlayers();
        }

        // Adds every living remote player to dst. Doesn't clear it, AlivePlayerPool.Fill adds the
        // local player too.
        public void FillAlivePlayers(List<NetworkedPlayer> dst)
        {
            if (dst == null)
                throw new ArgumentNullException(nameof(dst));

            _state?.FillAlivePlayers(dst);
        }

        // Clears dst and fills it. Use this instead of GetAllPlayers in code that runs often, since
        // that one allocates.
        public void FillAllPlayers(List<NetworkedPlayer> dst)
        {
            if (dst == null)
                throw new ArgumentNullException(nameof(dst));

            dst.Clear();
            _state?.FillAllPlayers(dst);
        }

        public void UpdatePlayerState(CSteamID steamId, PlayerState state)
        {
            if (_state == null)
            {
                ModLogger.Warning(
                    "[RemotePlayerManager] Cannot update state - not initialized");
                return;
            }

            _state.UpdatePlayerState(steamId, state);
        }

        // For a death that arrives before the avatar exists. CreatePlayer applies it, otherwise
        // that player would count as alive forever and the run couldn't end.
        public void MarkDeathBeforeCreation(CSteamID steamId)
        {
            _state?.MarkDeathBeforeCreation(steamId);
        }

        public bool AreAllRemotePlayersDead()
        {
            if (_state == null) return true;
            return _state.AreAllPlayersDead();
        }

        public bool IsAnyPlayerDead() => _state != null && _state.IsAnyPlayerDead();

        public void FillAllPlayerTargets(List<PlayerTarget> dst)
        {
            if (dst == null)
                throw new ArgumentNullException(nameof(dst));

            dst.Clear();

            var local = Managers.MatchContext.Current?.LocalPlayer;
            if (local?.IsInitialized == true && local.LocalPlayer != null && !local.LocalPlayerState.IsDead)
            {
                var localPlayer = local.LocalPlayer;

                if (_cachedLocalPlayer != localPlayer || !_cachedLocalRigidbody || !_cachedLocalTransform)
                {
                    _cachedLocalPlayer = localPlayer;
                    _cachedLocalRigidbody = localPlayer.GetComponent<Rigidbody>();
                    _cachedLocalTransform = localPlayer.transform;
                }

                if (_cachedLocalRigidbody)
                {
                    dst.Add(new PlayerTarget
                    {
                        Transform = _cachedLocalTransform,
                        Rigidbody = _cachedLocalRigidbody
                    });
                }
            }

            if (_state != null)
            {
                _state.FillPlayerTargets(dst);
            }
        }

        public void AddMinimapIcons()
        {
            if (_state == null)
            {
                ModLogger.Warning(
                    "[RemotePlayerManager] Cannot add minimap icons - not initialized");
                return;
            }

            _state.AddMinimapIcons();
        }

        private class RemotePlayerStateManager : IDisposable
        {
            private readonly Dictionary<CSteamID, NetworkedPlayer> _remotePlayers = new();
            // Only for this floor. The portal revives everyone.
            private readonly HashSet<CSteamID> _deathsBeforeCreation = new();
            private MinimapCamera _minimapCamera;
            private bool _disposed = false;

            public void MarkDeathBeforeCreation(CSteamID steamId)
            {
                if (_remotePlayers.ContainsKey(steamId))
                    return;

                _deathsBeforeCreation.Add(steamId);
                ModLogger.Warning(
                    $"[RemotePlayerManager] Death for {steamId} arrived before their avatar exists — deferred");
            }

            public int PlayerCount => _remotePlayers.Count;

            public void CreatePlayer(CSteamID steamId, ECharacter character, ESkinType skinType, EHat hat)
            {
                if (_remotePlayers.ContainsKey(steamId))
                {
                    ModLogger.Warning(
                        $"[RemotePlayerManager] Player {steamId} already exists, skipping creation");
                    return;
                }

                var networkedPlayer = new GameObject($"RemotePlayer_{steamId}")
                    .AddComponent<NetworkedPlayer>();

                networkedPlayer.transform.position = Vector3.zero;
                networkedPlayer.transform.rotation = Quaternion.identity;
                networkedPlayer.gameObject.SetActive(true);

                networkedPlayer.Initialize(steamId.m_SteamID, isLocal: false, isHost: false);

                // Add this before SetupVisuals. It fires A_WeaponAdded, and AuraSyncPatches looks
                // the avatar up here, so auras of starting weapons would be lost.
                //
                // MaxHp stays 0 until the first PlayerStateMessage, which every player sends right
                // after spawning.
                _remotePlayers[steamId] = networkedPlayer;

                networkedPlayer.SetupVisuals(character, skinType, hat);

                // Avatars are rebuilt every floor, so put back auras they picked up earlier.
                HarmonyPatches.Combat.AuraSyncPatches.ReattachAurasFor(steamId.m_SteamID);

                // They died before this avatar existed.
                if (_deathsBeforeCreation.Remove(steamId))
                {
                    var deadState = networkedPlayer.State;
                    deadState.IsDead = true;
                    deadState.CurrentHp = 0;
                    networkedPlayer.State = deadState;
                    ModLogger.Warning(
                        $"[RemotePlayerManager] Applied deferred death to {steamId}");
                }

                ModLogger.Msg(
                    $"[RemotePlayerManager] Created remote player: {steamId}");
            }

            public void RemovePlayer(CSteamID steamId)
            {
                if (!_remotePlayers.TryGetValue(steamId, out var networkedPlayer))
                {
                    ModLogger.Warning(
                        $"[RemotePlayerManager] Attempted to remove non-existent player: {steamId}");
                    return;
                }

                if (networkedPlayer && networkedPlayer.gameObject)
                {
                    RemoveMinimapArrow(networkedPlayer);
                    UnityEngine.Object.Destroy(networkedPlayer.gameObject);
                }

                _remotePlayers.Remove(steamId);

                ModLogger.Msg(
                    $"[RemotePlayerManager] Removed remote player: {steamId}");
            }

            public NetworkedPlayer GetPlayer(CSteamID steamId)
            {
                _remotePlayers.TryGetValue(steamId, out var player);
                return player;
            }

            public IEnumerable<NetworkedPlayer> GetAllPlayers()
            {
                return _remotePlayers.Values.Where(p => p != null);
            }

            public void FillAllPlayers(List<NetworkedPlayer> dst)
            {
                foreach (var networkedPlayer in _remotePlayers.Values)
                {
                    if (networkedPlayer == null) continue;
                    dst.Add(networkedPlayer);
                }
            }

            public int CountPlayersBefore(ulong steamId)
            {
                int count = 0;
                foreach (var networkedPlayer in _remotePlayers.Values)
                {
                    if (networkedPlayer == null || networkedPlayer.gameObject == null) continue;
                    if (networkedPlayer.SteamId < steamId) count++;
                }
                return count;
            }

            public void UpdatePlayerState(CSteamID steamId, PlayerState state)
            {
                if (!_remotePlayers.TryGetValue(steamId, out var player))
                {
                    ModLogger.Warning(
                        $"[RemotePlayerManager] Cannot update state for non-existent player: {steamId}");
                    return;
                }

                if (player)
                {
                    player.State = state;
                }
            }

            public bool IsAnyPlayerDead()
            {
                foreach (var player in _remotePlayers.Values)
                    if (player && player.State.IsDead)
                        return true;
                return false;
            }

            public bool AreAllPlayersDead()
            {
                if (_remotePlayers.Count == 0) return true;

                foreach (var player in _remotePlayers.Values)
                {
                    if (player && !player.State.IsDead)
                    {
                        return false;
                    }
                }

                ModLogger.Msg(
                    "[RemotePlayerManager] All remote players are dead");
                return true;
            }

            public void FillAlivePlayers(List<NetworkedPlayer> dst)
            {
                foreach (var networkedPlayer in _remotePlayers.Values)
                {
                    if (networkedPlayer == null) continue;
                    if (networkedPlayer.State.IsDead) continue;

                    dst.Add(networkedPlayer);
                }
            }

            public void FillPlayerTargets(List<PlayerTarget> dst)
            {
                foreach (var networkedPlayer in _remotePlayers.Values)
                {
                    if (networkedPlayer == null || networkedPlayer.gameObject == null) continue;
                    if (networkedPlayer.State.IsDead) continue;

                    dst.Add(new PlayerTarget
                    {
                        Transform = networkedPlayer.transform,
                        Rigidbody = networkedPlayer.CachedRigidbody
                    });
                }
            }

            private MinimapCamera GetMinimapCamera()
            {
                if (!_minimapCamera)
                {
                    // There can be more than one. The arrows are on the player's.
                    var player = GameManager.Instance?.player;
                    if (player && player.minimapCamera)
                        _minimapCamera = player.minimapCamera.GetComponent<MinimapCamera>();
                }
                if (!_minimapCamera)
                {
                    _minimapCamera = UnityEngine.Object.FindObjectOfType<MinimapCamera>();
                }
                return _minimapCamera;
            }

            public void AddMinimapIcons()
            {
                var minimapCam = GetMinimapCamera();
                if (!minimapCam)
                {
                    ModLogger.Warning(
                        "[RemotePlayerManager] MinimapCamera not found, cannot add icons");
                    return;
                }

                int successCount = 0;
                var players = _remotePlayers.Values
                    .Where(player => player != null && player.gameObject != null)
                    .OrderBy(player => player.SteamId)
                    .ToArray();

                for (int i = 0; i < players.Length; i++)
                {
                    var networkedPlayer = players[i];
                    var color = RemotePlayerColors[i % RemotePlayerColors.Length];

                    try
                    {
                        AddMinimapIcon(networkedPlayer, color);
                        successCount++;
                    }
                    catch (Exception ex)
                    {
                        ModLogger.Error(
                            $"[RemotePlayerManager] Failed to add minimap icon: {ex}");
                    }
                }

                ModLogger.Msg(
                    $"[RemotePlayerManager] Added minimap icons for {successCount}/{_remotePlayers.Count} players");
            }

            private void AddMinimapIcon(NetworkedPlayer player, Color color)
            {
                var minimapCamera = GameManager.Instance.player.minimapCamera.GetComponent<MinimapCamera>();
                var playerIconPrefab = minimapCamera.playerIcon.gameObject;
                if (playerIconPrefab == null)
                {
                    ModLogger.Warning(
                        "[RemotePlayerManager] MinimapIcon prefab not found");
                    return;
                }

                var icon = UnityEngine.Object.Instantiate(playerIconPrefab, player.transform);
                icon.name = $"RemotePlayerMinimapIcon_{player.SteamId}";

                // Give the icon its own material, or changing the color would also change everyone
                // else's.
                foreach (var renderer in icon.GetComponentsInChildren<Renderer>(true))
                {
                    if (!renderer) continue;

                    var material = renderer.material;
                    if (material != null && material.HasProperty("_Color"))
                        material.color = color;
                }

                // AddArrow creates the arrow at the minimap's edge. If this player already has one,
                // update it instead.
                if (minimapCamera.arrowDict != null &&
                    minimapCamera.arrowDict.TryGetValue(player.transform, out var existingArrow) &&
                    existingArrow)
                {
                    existingArrow.Set(player.transform, color);
                }
                else
                {
                    minimapCamera.AddArrow(player.transform, color);
                }
            }

            private void RemoveMinimapArrow(NetworkedPlayer player)
            {
                var minimapCam = GetMinimapCamera();
                if (!minimapCam) return;

                try
                {
                    minimapCam.RemoveArrow(player.transform);
                }
                catch (Exception ex)
                {
                    ModLogger.Error(
                        $"[RemotePlayerManager] Failed to remove minimap arrow: {ex}");
                }
            }

            public void Dispose()
            {
                if (_disposed) return;

                var minimapCam = GetMinimapCamera();

                foreach (var player in _remotePlayers.Values)
                {
                    if (player == null || player.gameObject == null) continue;

                    if (minimapCam)
                    {
                        try
                        {
                            minimapCam.RemoveArrow(player.transform);
                        }
                        catch (Exception ex)
                        {
                            ModLogger.Error(
                                $"[RemotePlayerManager] Failed to remove minimap arrow: {ex}");
                        }
                    }

                    UnityEngine.Object.Destroy(player.gameObject);
                }

                _remotePlayers.Clear();
                _minimapCamera = null;
                _disposed = true;

                ModLogger.Msg(
                    "[RemotePlayerManager] State disposed");
            }
        }
    }
}

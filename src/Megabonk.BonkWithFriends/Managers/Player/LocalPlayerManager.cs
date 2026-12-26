
using Assets.Scripts._Data.MapsAndStages;
using Assets.Scripts.Actors.Player;
using Assets.Scripts.Camera;
using Assets.Scripts.Game.Other;
using Assets.Scripts.Inventory__Items__Pickups.Weapons;
using Assets.Scripts.Managers;
using Assets.Scripts.Menu.Shop;
using Assets.Scripts.Movement;
using Il2CppInterop.Runtime;
using Il2CppSystem;
using Megabonk.BonkWithFriends.HarmonyPatches.Game;
using Megabonk.BonkWithFriends.MonoBehaviours.Player;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Networking.Steam;
using Megabonk.BonkWithFriends.Steam;
using Megabonk.BonkWithFriends.UI;
using Steamworks;
using UnityEngine;
using UnityEngine.SceneManagement;
using System;
using System.Linq;
using ArgumentException = System.ArgumentException;
using ArgumentNullException = System.ArgumentNullException;
using Convert = Il2CppSystem.Convert;
using Exception = System.Exception;
using Math = System.Math;

namespace Megabonk.BonkWithFriends.Managers.Player
{
    public class LocalPlayerManager : System.IDisposable
    {
        private LocalPlayerStateManager _state;
        public bool IsInitialized => _state?.Player != null;


        public LocalPlayerManager()
        {
        }

        internal void OnLobbyEntered(SteamNetworkLobby steamNetworkLobby)
        {
            ModLogger.Msg("[LocalPlayerManager] Lobby entered");
        }

        internal void OnLobbyLeft(SteamNetworkLobby steamNetworkLobby)
        {
            OnGameEnded();
            Dispose();
        }

        public void Initialize(NetworkedPlayer localPlayer, ulong steamUserId)
        {
            if (_state != null)
            {
                ModLogger.Warning("[LocalPlayerManager] Already initialized - clearing previous state");
                Dispose();
            }

            if (localPlayer == null)
                throw new ArgumentNullException(nameof(localPlayer));

            if (steamUserId == 0)
                throw new ArgumentException("Invalid Steam ID (0)", nameof(steamUserId));

            _state = new LocalPlayerStateManager(localPlayer, steamUserId);

            ModLogger.Msg($"[LocalPlayerManager] Initialized for Steam ID: {steamUserId}");
        }

        // Only destroys our NetworkedPlayer, never MyPlayer. Destroying that broke the second run.
        // The scene unload takes care of it.
        public void Dispose()
        {
            if (_state == null) return;

            var playerComponent = _state.Player;
            _state = null;

            if (playerComponent != null)
                UnityEngine.Object.Destroy(playerComponent);

            ModLogger.Msg("[LocalPlayerManager] Disposed complete (NetworkedPlayer component destroyed, game player untouched)");
        }

        // Null in the lobby and while a floor loads.
        public NetworkedPlayer LocalPlayer => _state?.Player;

        public PlayerState LocalPlayerState
        {
            get => _state?.State ?? default;
        }

        public bool IsGameActive
        {
            get => _state?.IsGameActive ?? false;
        }

        public MyPlayer _myPlayer
        {
            get => _state?.MyPlayer;
        }

        // The host starts the match, see MatchStarter.StartFromConfig.

        public void OnGameEnded()
        {
            if (_state != null)
            {
                _state.IsGameActive = false;
            }

            ModLogger.Msg(
                "[LocalPlayerManager] Game ended - IsGameActive = false");
        }

        public void Clear()
        {
            OnGameEnded();
            Dispose();
        }

        public System.Collections.IEnumerator AddNetworkedPlayerComponent()
        {
            if (_state != null)
            {
                ModLogger.Warning("[LocalPlayerManager] Clearing stale local player state before scene initialization");
                Dispose();
            }

            // OnSceneLoaded runs before Start, so the player may not exist yet.
            MyPlayer myPlayer = null;
            float waitStart = UnityEngine.Time.realtimeSinceStartup;
            const float MAX_WAIT = 15f;

            while (myPlayer == null)
            {
                if (GameManager.Instance != null)
                    myPlayer = GameManager.Instance.GetPlayer();

                if (myPlayer != null)
                    break;

                if (UnityEngine.Time.realtimeSinceStartup - waitStart >= MAX_WAIT)
                {
                    ModLogger.Error("[LocalPlayerManager] Timed out waiting for MyPlayer from GameManager");
                    yield break;
                }

                yield return null;
            }

            ModLogger.Msg(
                $"[LocalPlayerManager] MyPlayer: {myPlayer.gameObject.name}");

            try
            {
                var networkedPlayer = myPlayer.gameObject.AddComponent<NetworkedPlayer>();
                ModLogger.Msg(
                    "[LocalPlayerManager] Added NetworkedPlayer component to local player");

                if (networkedPlayer)
                {
                    ulong steamUserId = BWFSteamManager.Instance.CurrentUserId.m_SteamID;

                    networkedPlayer.Initialize(
                        steamUserId,
                        isLocal: true,
                        isHost: SteamNetworkManager.Mode == SteamNetworkMode.Server
                    );

                    Initialize(networkedPlayer, steamUserId);

                    if (_state != null)
                    {
                        _state.MyPlayer = myPlayer;
                    }

                    ModLogger.Msg(
                        "[LocalPlayerManager] Initialization complete");
                }
            }
            catch (Exception ex)
            {
                ModLogger.Error(
                    $"[LocalPlayerManager] Error in AddNetworkedPlayerComponent: {ex}");
            }
        }

        public void UpdatePlayerHp(int newHp)
        {
            if (_state == null) return;
            _state.UpdateHp(newHp);
        }

        public void UpdatePlayerMaxHp(int newMaxHp)
        {
            if (_state == null) return;
            _state.UpdateMaxHp(newMaxHp);
        }

        public void UpdatePlayerShield(float newShield)
        {
            if (_state == null) return;
            _state.UpdateShield(newShield);
        }

        public void UpdatePlayerMaxShield(float newMaxShield)
        {
            if (_state == null) return;
            _state.UpdateMaxShield(newMaxShield);
        }

        public void UpdatePlayerLevel(int newLevel)
        {
            if (_state == null) return;
            _state.UpdateLevel(newLevel);
        }

        public void UpdatePlayerXp(int newXp)
        {
            if (_state == null) return;
            _state.UpdateXp(newXp);
        }

        public void UpdatePlayerDeath(bool isDead)
        {
            if (_state == null) return;

            _state.UpdateDeath(isDead);

            BroadcastPlayerStateChange(forceImmediate: true);
        }

        public CSteamID GetLocalSteamId()
        {
            if (_state == null)
            {
                ModLogger.Warning(
                    "[LocalPlayerManager] GetLocalSteamId called before initialization");
                return CSteamID.Nil;
            }
            return new CSteamID(_state.SteamUserId);
        }

        public void SetAliveState()
        {
            UpdatePlayerDeath(false);
        }

        // Every local revive goes through here (shrine and portal). Does nothing if alive.
        public void ReviveLocalPlayer(Vector3? revivePosition = null)
        {
            if (_state == null) return;
            if (!LocalPlayerState.IsDead) return;

            var localPlayer = GameManager.Instance?.player;
            if (localPlayer == null)
            {
                ModLogger.Warning("[LocalPlayerManager] Cannot revive - local player not found.");
                return;
            }

            // One failed step must not skip the others, SetAliveState most of all.
            int failedSteps = 0;
            void Step(string name, System.Action action)
            {
                try { action(); }
                catch (System.Exception ex)
                {
                    failedSteps++;
                    ModLogger.Error($"[LocalPlayerManager] Revive step '{name}' failed; continuing the revive.", ex);
                }
            }

            // Move the rigidbody too, or physics moves us back.
            if (revivePosition.HasValue)
            {
                Step("position", () =>
                {
                    localPlayer.transform.position = revivePosition.Value;
                    var body = localPlayer.playerMovement != null ? localPlayer.playerMovement.rb : null;
                    if (body != null)
                        body.position = revivePosition.Value;
                });
            }

            // Heal doesn't work at zero HP. Writing it directly skips the HealthUI events, so
            // that's redrawn below.
            var health = localPlayer.inventory?.playerHealth;
            Step("health", () =>
            {
                if (health != null)
                {
                    health.hp = health.maxHp;
                    health.shield = health.maxShield;
                }
            });

            // Undoes the Freeze(true) from DisableDeadPlayerControl.
            Step("movement", () =>
            {
                var movement = localPlayer.playerMovement;
                var rb = movement != null ? movement.rb : null;
                if (rb != null)
                {
                    movement.Freeze(false);
                    rb.velocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                }
            });

            Step("renderer", () =>
            {
                var playerRenderer = localPlayer.playerRenderer;
                if (playerRenderer != null)
                {
                    playerRenderer.gameObject.SetActive(true);

                    if (playerRenderer.animator != null)
                        playerRenderer.animator.speed = 1f;

                    playerRenderer.ResetMaterial();
                }
            });

            // MusicController.OnPlayerDied may have stopped the music.
            Step("music", () =>
            {
                var music = UnityEngine.Object.FindObjectOfType<MusicController>();
                var audioSource = music != null ? music.GetComponent<AudioSource>() : null;
                if (audioSource != null && !audioSource.isPlaying)
                    audioSource.Play();
            });

            // Only what death disabled. Some things are off by design.
            Step("behaviours", () =>
            {
                if (!localPlayer.enabled)
                    localPlayer.enabled = true;

                HarmonyPatches.Player.PlayerHealthPatches.RestoreBehavioursDisabledByDeath();
            });

            Step("camera", HarmonyPatches.Player.PlayerCameraPatches.RestoreAfterRevive);
            Step("post-processing", HarmonyPatches.Player.DeathPPPatches.ResetDeathEffect);

            Step("health HUD", () =>
            {
                if (health != null && !RefreshLocalHealthUi())
                    ModLogger.Warning("[LocalPlayerManager] HealthUI not found after revive; HUD will refresh when it initializes or on the next health event.");
            });

            // The minimap camera can be off or stuck at the place we died.
            Step("minimap", GameStatePatches.ResetMinimapFollow);

            // Also lets PlayerDied_Prefix run again next time.
            Step("alive state", SetAliveState);

            if (failedSteps == 0)
                ModLogger.Msg("[LocalPlayerManager] Local player revived.");
            else
                ModLogger.Error($"[LocalPlayerManager] Local player revived with {failedSteps} failed step(s); see the errors above.");
        }

        public PlayerInventory GetPlayerInventory()
        {
            if (_state?.MyPlayer == null) return null;
            return _state.MyPlayer.inventory;
        }

        internal bool RefreshLocalHealthUi()
        {
            // There are several HealthUIs (HUD and the bar over the player), redraw all of them.
            var health = GameManager.Instance?.player?.inventory?.playerHealth;
            if (health == null) return false;

            bool repainted = false;
            foreach (var healthUi in UnityEngine.Object.FindObjectsOfType<HealthUI>())
            {
                if (healthUi == null) continue;
                healthUi.UpdateBars(health);
                repainted = true;
            }
            return repainted;
        }

        public void BroadcastPlayerStateChange(bool forceImmediate = false)
        {
            if (_state == null || _state.Player == null) return;

            var inv = GetPlayerInventory();
            if (inv == null) return;

            // The game has no health event we can hook, so poll. Only counts as changed when a
            // value is different.
            var ph = inv.playerHealth;
            if (ph != null)
            {
                _state.UpdateHp(Math.Max(0, ph.hp));
                _state.UpdateMaxHp(Math.Max(0, ph.maxHp));
                _state.UpdateShield(Math.Max(0, ph.shield));
                _state.UpdateMaxShield(Math.Max(0, ph.maxShield));
            }

            if (!_state.ShouldBroadcastState(Time.unscaledTime, forceImmediate))
                return;

            var message = new PlayerStateMessage
            {
                SteamUserId = SteamNetworkManager.Mode == SteamNetworkMode.Client ? _state.SteamUserId : 0,
                Hp = Math.Max(0, inv.playerHealth.hp),
                MaxHp = Math.Max(0, inv.playerHealth.maxHp),
                Shield = Math.Max(0, inv.playerHealth.shield),
                MaxShield = Math.Max(0, inv.playerHealth.maxShield),
                // HP can regenerate while dead, so hp <= 0 alone isn't enough.
                IsDead = _state.State.IsDead || inv.playerHealth.hp <= 0
            };

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                SteamNetworkServer.Instance?.BroadcastMessage(message);
            }
            else if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
            {
                SteamNetworkClient.Instance?.SendMessage(message);
            }

            _state.MarkStateBroadcasted(Time.unscaledTime);
        }

        public uint SendAttackStarted(WeaponBase weapon, Vector3 spawnPosition, Quaternion spawnRotation)
        {
            if (_state == null)
            {
                ModLogger.Warning(
                    "[LocalPlayerManager] Cannot send attack - not initialized");
                return 0;
            }

            if (SteamNetworkManager.Mode == SteamNetworkMode.None) return 0;

            uint attackId = _state.GetNextAttackId();

            var projectileCount = WeaponUtility.GetAttackQuantity(weapon);
            var burstInterval = WeaponUtility.GetBurstInterval(weapon);
            var size = WeaponUtility.GetAttackSizeMultiplier(weapon);

            var message = new WeaponAttackStartedMessage
            {
                SteamUserId = SteamNetworkManager.Mode == SteamNetworkMode.Client ? _state.SteamUserId : 0,
                WeaponType = (int)weapon.weaponData.eWeapon,
                ProjectileCount = projectileCount,
                BurstInterval = burstInterval,
                ProjectileSize = size,
                SpawnPosition = spawnPosition,
                SpawnRotation = spawnRotation,
                AttackId = attackId
            };

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                SteamNetworkServer.Instance?.BroadcastMessage(message);
            }
            else if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
            {
                SteamNetworkClient.Instance?.SendMessage(message);
            }

            return attackId;
        }

        public void SendProjectileSpawned(
            uint attackId,
            uint projectileId,
            int weaponType,
            int projectileIndex,
            Vector3 position,
            Quaternion rotation,
            float size)
        {
            if (_state == null) return;
            if (SteamNetworkManager.Mode == SteamNetworkMode.None) return;

            var message = new WeaponProjectileSpawnedMessage
            {
                AttackId = attackId,
                ProjectileId = projectileId,
                OwnerSteamId = _state.SteamUserId,
                WeaponType = weaponType,
                ProjectileIndex = projectileIndex,
                Position = position,
                Rotation = rotation,
                Size = size
            };

            if (ModLogger.IsVerboseEnabled)
            {
                ModLogger.Msg(
                    $"[LocalPlayerManager] Projectile spawned: Attack={attackId}, Id={projectileId}, Weapon={weaponType}, Index={projectileIndex}");
            }

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                SteamNetworkServer.Instance?.BroadcastMessage(message);
            }
            else if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
            {
                SteamNetworkClient.Instance?.SendMessage(message);
            }
        }

        public void AnalyzeMinimapSetup()
        {
            var minimapCamera = GameObject.FindObjectOfType<MinimapCamera>();
            if (minimapCamera == null)
            {
                ModLogger.Msg("[LocalPlayerManager] MinimapCamera not found!");
                return;
            }

            var camera = minimapCamera.GetComponent<Camera>();
            if (camera != null)
            {
                ModLogger.Msg(
                    $"[LocalPlayerManager] Minimap camera culling mask: {camera.cullingMask}");
                ModLogger.Msg(
                    $"[LocalPlayerManager] Minimap camera culling mask (binary): {Convert.ToString(camera.cullingMask, 2)}");

                for (int i = 0; i < 32; i++)
                {
                    if ((camera.cullingMask & (1 << i)) != 0)
                    {
                        ModLogger.Msg(
                            $"[LocalPlayerManager] Minimap Layer {i} ({LayerMask.LayerToName(i)}) is visible");
                    }
                }
            }

            var playerIcon = GameObject.FindObjectOfType<MinimapPlayerIcon>();
            if (playerIcon != null)
            {
                ModLogger.Msg(
                    $"[LocalPlayerManager] Player icon layer: {playerIcon.gameObject.layer} ({LayerMask.LayerToName(playerIcon.gameObject.layer)})");
            }

            var shrines = GameObject.FindObjectsOfType<InteractableShrineChallenge>();
            foreach (var shrine in shrines)
            {
                if (shrine.minimapIcon != null)
                {
                    ModLogger.Msg(
                        $"[LocalPlayerManager] Shrine icon layer: {shrine.minimapIcon.layer} ({LayerMask.LayerToName(shrine.minimapIcon.layer)})");

                    Transform parent = shrine.minimapIcon.transform.parent;
                    ModLogger.Msg(
                        $"[LocalPlayerManager] Shrine icon parent: {(parent != null ? parent.name : "null")}");
                }
            }

            var arrowPrefab = minimapCamera.GetType().GetField("arrowPrefab",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                ?.GetValue(minimapCamera);
            if (arrowPrefab != null && arrowPrefab is Transform arrowTransform)
            {
                ModLogger.Msg(
                    $"[LocalPlayerManager] Arrow prefab layer: {arrowTransform.gameObject.layer} ({LayerMask.LayerToName(arrowTransform.gameObject.layer)})");
            }
        }

        private class LocalPlayerStateManager
        {
            private const float STATE_BROADCAST_RATE = 0.1f; // 10 Hz
            private const float STATE_HEARTBEAT_INTERVAL = 2f;

            public NetworkedPlayer Player { get; }
            public ulong SteamUserId { get; }
            public MyPlayer MyPlayer { get; set; }

            public bool IsGameActive { get; set; }
            public PlayerState State { get; private set; }

            private uint _nextAttackId = 1;

            private float _lastStateBroadcastTime = 0f;
            private bool _stateDirty = false;

            public LocalPlayerStateManager(NetworkedPlayer player, ulong steamUserId)
            {
                Player = player ?? throw new ArgumentNullException(nameof(player));
                SteamUserId = steamUserId;
                State = new PlayerState();
                IsGameActive = false;
            }

            public uint GetNextAttackId()
            {
                return _nextAttackId++;
            }

            public void ClearAttackState()
            {
                _nextAttackId = 1;
            }

            public void UpdateHp(int newHp)
            {
                if (State.CurrentHp == newHp) return;
                var state = State;
                state.CurrentHp = newHp;
                State = state;
                _stateDirty = true;
            }

            public void UpdateMaxHp(int newMaxHp)
            {
                if (State.MaxHp == newMaxHp) return;
                var state = State;
                state.MaxHp = newMaxHp;
                State = state;
                _stateDirty = true;
            }

            public void UpdateShield(float newShield)
            {
                if (Mathf.Approximately(State.Shield, newShield)) return;
                var state = State;
                state.Shield = newShield;
                State = state;
                _stateDirty = true;
            }

            public void UpdateMaxShield(float newMaxShield)
            {
                if (Mathf.Approximately(State.MaxShield, newMaxShield)) return;
                var state = State;
                state.MaxShield = newMaxShield;
                State = state;
                _stateDirty = true;
            }

            public void UpdateLevel(int newLevel)
            {
                if (State.Level == newLevel) return;
                var state = State;
                state.Level = newLevel;
                State = state;
                _stateDirty = true;
            }

            public void UpdateXp(int newXp)
            {
                if (State.Xp == newXp) return;
                var state = State;
                state.Xp = newXp;
                State = state;
                _stateDirty = true;
            }

            public void UpdateDeath(bool isDead)
            {
                if (State.IsDead == isDead) return;
                var state = State;
                state.IsDead = isDead;
                State = state;
                _stateDirty = true;
            }

            public bool ShouldBroadcastState(float currentTime, bool forceImmediate)
            {
                if (forceImmediate) return true;

                float elapsed = currentTime - _lastStateBroadcastTime;
                // States sent early in a floor get lost, so resend now and then even without
                // changes.
                if (elapsed >= STATE_HEARTBEAT_INTERVAL) return true;
                return elapsed >= STATE_BROADCAST_RATE && _stateDirty;
            }

            public void MarkStateBroadcasted(float currentTime)
            {
                _lastStateBroadcastTime = currentTime;
                _stateDirty = false;
            }
        }
    }

    public struct PlayerState
    {
        public int CurrentHp;
        public int MaxHp;
        public float Shield;
        public float MaxShield;
        public int Level;
        public int Xp;
        public bool IsDead;
    }
}

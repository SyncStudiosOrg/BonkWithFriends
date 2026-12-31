using Megabonk.BonkWithFriends.Steam;
using System;
using HarmonyLib;
using UnityEngine;

using System.Collections.Generic;

using Actors.Enemies;
using Assets.Scripts.Actors;
using Assets.Scripts.Actors.Enemies;
using Assets.Scripts.Game.Spawning;
using Assets.Scripts.Managers;
using Megabonk.BonkWithFriends.Managers.Enemies;
using Megabonk.BonkWithFriends.Managers.Player;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Steam;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using EnemyManager = Assets.Scripts.Managers.EnemyManager;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Enemies
{
    [HarmonyPatch]
    public static class EnemyPatches
    {
        #region Spawn Prevention Patches

        private static bool _isSpawningFromNetwork = false;

        [HarmonyPrefix]
        [HarmonyPatch(typeof(EnemyManager), nameof(EnemyManager.SpawnEnemy), new Type[] { typeof(EnemyData), typeof(int), typeof(bool), typeof(EEnemyFlag), typeof(bool) })]
        private static bool SpawnEnemy_BySummoner_Prefix()
        {
            if (SteamNetworkLobbyManager.State == SteamNetworkLobbyState.Joined && SteamNetworkManager.Mode == SteamNetworkMode.Client)
            {
                return _isSpawningFromNetwork;
            }
            return true;
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(EnemyManager), nameof(EnemyManager.SpawnEnemy), new Type[] { typeof(EnemyData), typeof(Vector3), typeof(int), typeof(bool), typeof(EEnemyFlag), typeof(bool), typeof(float) })]
        private static bool SpawnEnemy_ByPos_Prefix(EnemyManager __instance)
        {
            if (SteamNetworkLobbyManager.State == SteamNetworkLobbyState.Joined && SteamNetworkManager.Mode == SteamNetworkMode.Client)
            {
                return _isSpawningFromNetwork;
            }
            // Vanilla passes its counter to InitEnemy and then increments it. Skip zero so ids are
            // never 0.
            if (SteamNetworkManager.Mode == SteamNetworkMode.Server && __instance.id == 0)
                __instance.id = 1;
            return true;
        }

        internal static bool IsSpawningFromNetwork => _isSpawningFromNetwork;
        internal static void SetSpawningFromNetwork(bool value) => _isSpawningFromNetwork = value;

        #endregion

        #region Spawn Broadcasting Patch (Host Only)

        [HarmonyPostfix]
        [HarmonyPatch(typeof(Enemy), nameof(Enemy.InitEnemy))]
        private static void OnEnemyAwake_Postfix(Enemy __instance, float __6)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server) return;
            if (__instance == null || __instance.id == 0) return;

            if (IsSpawningFromNetwork) return;

            Managers.MatchContext.Current?.EnemySpawn.RegisterHostEnemy(__instance);

            Managers.MatchContext.Current?.SmartSpatial.RegisterEnemy(__instance);

            Managers.MatchContext.Current?.EnemySpawn.BroadcastEnemySpawn(__instance, __6);
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(Enemy), nameof(Enemy.SetSwarmMultiplierHp))]
        private static void SetSwarmMultiplierHp_Postfix(Enemy __instance)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server || !__instance)
                return;

            // Can run after InitEnemy and our spawn packet, sometimes twice for bosses.
            Managers.MatchContext.Current?.EnemySpawn.BroadcastEnemyMaxHpUpdated(__instance);
        }

        #endregion

        #region Spawn Position Patches

        [HarmonyPatch]
        public static class SpawnPositions_Patch
        {
            private struct PlayerSpawnData
            {
                public Vector3 Position;
                public Vector3 Forward;
                public bool IsValid;
            }

            // Sized from Preferences.MaxPlayers, grows if that goes up.
            private static PlayerSpawnData[] _playerCache = new PlayerSpawnData[Preferences.MaxPlayers?.Value ?? 4];
            private static readonly List<Managers.Player.RemotePlayerManager.PlayerTarget> _tempPlayerList = new(Preferences.MaxPlayers?.Value ?? 4);

            private static int _activePlayerCount = 0;
            private static int _lastCacheFrame = -1;

            private const int CACHE_REFRESH_INTERVAL = 30;

            private const float MIN_SPAWN_RADIUS = 25f;
            private const float MAX_SPAWN_RADIUS = 50f;

            private static void UpdatePlayerCache()
            {
                int currentFrame = Time.frameCount;
                if (currentFrame == _lastCacheFrame) return;
                _lastCacheFrame = currentFrame;

                if (currentFrame % CACHE_REFRESH_INTERVAL == 0 || _activePlayerCount == 0)
                {
                    int cap = Preferences.MaxPlayers?.Value ?? 4;
                    if (cap < 1) cap = 4;
                    if (_playerCache.Length < cap) _playerCache = new PlayerSpawnData[cap];

                    _tempPlayerList.Clear();
                    Managers.MatchContext.Current?.RemotePlayers.FillAllPlayerTargets(_tempPlayerList);

                    _activePlayerCount = 0;
                    for (int i = 0; i < _tempPlayerList.Count && _activePlayerCount < _playerCache.Length; i++)
                    {
                        if (_tempPlayerList[i].Transform)
                            _tempPlayerList[_activePlayerCount++] = _tempPlayerList[i];
                    }
                }

                for (int i = 0; i < _activePlayerCount; i++)
                {
                    var target = _tempPlayerList[i];
                    if (target.Transform)
                    {
                        _playerCache[i].Position = target.Transform.position;
                        _playerCache[i].Forward = target.Transform.forward;
                        _playerCache[i].IsValid = true;
                    }
                    else
                    {
                        _playerCache[i].IsValid = false;
                    }
                }
            }

            private static int GetRandomValidPlayerIndex()
            {
                if (_activePlayerCount == 0) return -1;

                int randomIndex = UnityEngine.Random.Range(0, _activePlayerCount);
                int attempts = 0;

                while (!_playerCache[randomIndex].IsValid && attempts < _activePlayerCount)
                {
                    randomIndex = (randomIndex + 1) % _activePlayerCount;
                    attempts++;
                }

                return _playerCache[randomIndex].IsValid ? randomIndex : -1;
            }

            private static bool TryGroundedSpawn(Vector3 playerPos, Vector3 direction, out Vector3 spawnPos)
            {
                float distance = UnityEngine.Random.Range(MIN_SPAWN_RADIUS, MAX_SPAWN_RADIUS);
                Vector3 candidate = playerPos + direction * distance;
                Vector3 rayStart = candidate + Vector3.up * 15f;
                if (GameManager.Instance != null && Physics.Raycast(rayStart, Vector3.down,
                        out RaycastHit hit, 30f, GameManager.Instance.whatIsGround,
                        QueryTriggerInteraction.Ignore) && Mathf.Abs(hit.point.y - playerPos.y) <= 15f)
                {
                    spawnPos = hit.point;
                    return true;
                }

                spawnPos = default;
                return false;
            }

            [HarmonyPrefix]
            [HarmonyPatch(typeof(SpawnPositions), nameof(SpawnPositions.GetEnemySpawnPosition))]
            public static bool GetEnemySpawnPosition(ref Vector3 __result, EnemyData enemyData, int attempts, bool useDirectionBias)
            {
                if (SteamNetworkManager.Mode != SteamNetworkMode.Server) return true;

                UpdatePlayerCache();

                int playerIndex = GetRandomValidPlayerIndex();
                if (playerIndex < 0) return true;

                Vector3 playerPos = _playerCache[playerIndex].Position;

                for (int i = 0; i < Mathf.Max(1, attempts); i++)
                {
                    Vector2 circle = UnityEngine.Random.insideUnitCircle.normalized;
                    if (TryGroundedSpawn(playerPos, new Vector3(circle.x, 0f, circle.y), out __result))
                        return false;
                }
                return true;
            }

            [HarmonyPrefix]
            [HarmonyPatch(typeof(SpawnPositions), nameof(SpawnPositions.GetEnemySpawnPositionBiased))]
            public static bool GetEnemySpawnPositionBiased(ref Vector3 __result, EnemyData enemyData, float playerDirectionBias, int attempts)
            {
                if (SteamNetworkManager.Mode != SteamNetworkMode.Server) return true;

                UpdatePlayerCache();

                int playerIndex = GetRandomValidPlayerIndex();
                if (playerIndex < 0) return true;

                var playerData = _playerCache[playerIndex];
                Vector3 playerPos = playerData.Position;

                Vector3 playerForward = playerData.Forward;
                playerForward.y = 0;
                playerForward.Normalize();

                for (int i = 0; i < Mathf.Max(1, attempts); i++)
                {
                    Vector2 circle = UnityEngine.Random.insideUnitCircle.normalized;
                    Vector3 randomDir = new Vector3(circle.x, 0f, circle.y);
                    Vector3 spawnDir = Vector3.Slerp(randomDir, playerForward, playerDirectionBias).normalized;
                    if (TryGroundedSpawn(playerPos, spawnDir, out __result))
                        return false;
                }
                return true;
            }

            public static void ClearCache()
            {
                _activePlayerCount = 0;
                _lastCacheFrame = -1;
                Array.Clear(_playerCache, 0, _playerCache.Length);
                _tempPlayerList.Clear();
            }
        }

        #endregion

        #region Enemy Update Patches (Client Only Interception)

        // Disabled, no [HarmonyPatch] attribute.
        public static bool Enemy_MyFixedUpdate_Prefix(Enemy __instance)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
            {
                return false;
            }
            return true;
        }

        // Disabled, no [HarmonyPatch] attribute.
        public static bool Enemy_MyUpdate_Prefix(Enemy __instance)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
            {
                return false;
            }
            return true;
        }

        // Clients don't teleport enemies. Methods in this file without a [HarmonyPatch] attribute
        // are installed by ModeGatedPatches, unless marked disabled.
        public static bool Enemy_TeleportToPlayer_Prefix(Enemy __instance)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return true;

            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return false;

            return true;
        }

        public static bool Enemy_StartTeleporting_Prefix(Enemy __instance)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return true;

            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return false;

            return true;
        }

        public static bool Enemy_TryTeleport_Prefix(Enemy __instance)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return true;

            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return false;

            return true;
        }


        #endregion

        #region Enemy Damage Synchronization Patches

        [HarmonyPrefix]
        [HarmonyPatch(typeof(Enemy), nameof(Enemy.DamageFromPlayerWeapon))]
        public static bool Enemy_DamageFromPlayerWeapon_Prefix(DamageContainer dc)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return true;

            // Calls Enemy.Damage and then PostDamage. A teammate's copied hit must skip both.
            return !Managers.Combat.WeaponOwnerRegistry.TryGetDamageContainerOwner(dc, out ulong ownerId)
                || ownerId == LocalSteamIdentity.UserId.m_SteamID;
        }

        // Clients only report hits. The host changes HP and sends the result to everyone.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(Enemy), nameof(Enemy.Damage))]
        public static bool Enemy_Damage_Prefix(Enemy __instance, DamageContainer damageContainer)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.None
                && !EnemyReplayAuthority.AllowsDamage(__instance, damageContainer)
                && Managers.Combat.WeaponOwnerRegistry.TryGetDamageContainerOwner(damageContainer, out ulong ownerId)
                && ownerId != LocalSteamIdentity.UserId.m_SteamID)
            {
                // A teammate's copied weapon. They already report the hit.
                return false;
            }

            if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
                return true;

            // Only the hit sent by the host may touch a client's copy.
            if (EnemyReplayAuthority.IsReplayingDamage)
                return EnemyReplayAuthority.AllowsDamage(__instance, damageContainer);
            if (EnemyReplayAuthority.IsReplayingDeath)
                return false;

            // Same early exit as vanilla. Dead or released copies still get collision callbacks.
            if (!__instance || __instance.hp <= 0f || (int)__instance.state == 1 || __instance.isInvulnerable)
                return false;

            // The host applies this hit, so add our elite multiplier like vanilla would.
            if (damageContainer != null)
                damageContainer.damage *= EliteDamageMultiplier(__instance);

            Managers.MatchContext.Current?.EnemySpawn.BroadcastEnemyDamage(__instance, damageContainer);
            return false;
        }

        // The elite multiplier vanilla Enemy.Damage takes from this machine's stats.
        internal static float EliteDamageMultiplier(Enemy enemy)
        {
            if (!enemy || (enemy.enemyFlag & EEnemyFlag.Elite) == 0)
                return 1f;

            float multiplier = Assets.Scripts.Inventory.Stats.PlayerStats.GetStat(Assets.Scripts.Menu.Shop.EStat.EliteDamageMultiplier);
            return float.IsFinite(multiplier) && multiplier > 0f ? multiplier : 1f;
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(Enemy), nameof(Enemy.Damage))]
        public static void Enemy_Damage_Postfix(Enemy __instance, DamageContainer damageContainer, bool __runOriginal)
        {
            // Postfixes run even when the prefix blocked the hit.
            if (!__runOriginal) return;

            if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
            {
                Managers.MatchContext.Current?.RemoteEnemies.TrackHitFlash(__instance);
                return;
            }

            // Only the host's own hits here. Client hits go out from the prefix, network damage
            // through EnemySystem.
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server) return;

            // Don't send back damage that came from the network.
            if (EnemyReplayAuthority.AllowsDamage(__instance, damageContainer)) return;

            Managers.MatchContext.Current?.EnemySpawn.BroadcastEnemyDamage(__instance, damageContainer);
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(Enemy), nameof(Enemy.EnemyDied), new Type[] { typeof(DamageContainer) })]
        public static bool EnemyDied_DamageReplay_Prefix(Enemy __instance, DamageContainer __0)
        {
            // A replayed hit can look lethal here, but only the host's death message kills a
            // client's copy.
            return SteamNetworkManager.Mode != SteamNetworkMode.Client
                || !EnemyReplayAuthority.AllowsDamage(__instance, __0);
        }

        #endregion

        #region Enemy Movement Targeting Patch (Host Only)

        public static bool GetTargetPosition_Smart(EnemyMovementRb __instance, ref Vector3 __result)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server) return true;

            // Vanilla order (IDA): suck target, flee point, followTarget, then enemy.target. Only
            // the cases about the player may use the nearest player.
            if ((int)__instance.state == 1) return true;
            var enemy = __instance.enemy;
            if (enemy == null || (int)enemy.state == 3) return true;

            Vector3 targetPos = default;
            if (Managers.MatchContext.Current?.SmartSpatial.TryGetTargetPosition(enemy.id, out targetPos) != true)
                return true;

            __result = targetPos;
            return false;
        }

        #endregion

        #region Silent Removal (ReleaseToPool) Sync

        public struct EnemyReleaseState
        {
            internal bool AllowRelease;
            internal uint Id;
            internal int Type;
            internal int Flag;
        }

        // Deaths, timed despawns and falling off the map all end in ReleaseToPool. This syncs the
        // ones with no message of their own. Dead enemies are already unregistered, so nothing
        // happens for them.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(Enemy), nameof(Enemy.ReleaseToPool))]
        public static bool OnReleaseToPool_Prefix(Enemy __instance, out EnemyReleaseState __state)
        {
            __state = new EnemyReleaseState { AllowRelease = true };

            if (__instance != null)
            {
                __state.Id = SteamNetworkManager.Mode == SteamNetworkMode.Client
                    ? (Managers.MatchContext.Current?.RemoteEnemies.TryGetNetworkId(__instance, out uint networkId) == true ? networkId : 0)
                    : __instance.id;
                __state.Type = __instance.enemyData != null ? (int)__instance.enemyData.enemyName : 0;
                __state.Flag = (int)__instance.enemyFlag;
            }

            if (SteamNetworkManager.Mode != SteamNetworkMode.Client || __instance == null)
                return true;

            // Copies only go away on the host's death or despawn message.
            bool allowRelease =
                Managers.MatchContext.Current?.RemoteEnemies.IsTrackingInstance(__instance) != true;
            __state.AllowRelease = allowRelease;
            return allowRelease;
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(Enemy), nameof(Enemy.ReleaseToPool))]
        public static void OnReleaseToPool_Postfix(Enemy __instance, EnemyReleaseState __state)
        {
            if (!__state.AllowRelease) return;
            if (SteamNetworkManager.Mode == SteamNetworkMode.None) return;
            if (__instance == null) return;

            uint id = __state.Id;
            if (id == 0) return;

            var ctx = Managers.MatchContext.Current;
            if (ctx == null) return;

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                // Dead enemies are already unregistered, and a reused object has a new id.
                if (ctx.HostEnemies.GetTrackedEnemy(id) != __instance) return;

                ctx.HostEnemies.UnregisterHostEnemy(id, false);
                Networking.Handlers.EnemyLifecycleReplication.Queue(new EnemyLifecycleBatchMessage.Entry
                {
                    Kind = EnemyLifecycleBatchMessage.Kind.Despawned,
                    EnemyId = id,
                    EnemyType = __state.Type,
                    Flags = __state.Flag
                });
            }
            else
            {
                ctx.RemoteEnemies.OnGameReleasedEnemy(__instance);
            }
        }

        #endregion

        #region Death Patches

        [HarmonyPrefix]
        [HarmonyPatch(typeof(Enemy), nameof(Enemy.EnemyDied), new Type[] { })]
        public static bool OnEnemyDied_NoArgs_Prefix(Enemy __instance)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None) return true;

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                Managers.MatchContext.Current?.EnemySpawn.ProcessEnemyDeath(__instance);
                return true;
            }

            return EnemyReplayAuthority.AllowsDeath(__instance);
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(Enemy), nameof(Enemy.EnemyDied), new Type[] { typeof(DamageContainer) })]
        public static bool OnEnemyDied_WithDamage_Prefix(Enemy __instance, DamageContainer dc)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None) return true;

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                Managers.MatchContext.Current?.EnemySpawn.ProcessEnemyDeath(__instance, dc);
                return true;
            }

            return EnemyReplayAuthority.AllowsDeath(__instance);
        }

        #endregion

        #region Max Pool Size Patch

        [HarmonyPatch]
        public static class EnemyManager_GetNumMaxEnemies_Patch
        {
            // The game never creates more than 700 enemy objects, not even for bosses (IDA). Our
            // cap can be higher (550 x 5 at the highest setting), so raise that too.
            private const int PoolLimit = 3000;
            // Left free for bosses and other forced spawns.
            private const int PoolReserve = 200;

            private static float SpawnRateMultiplier => Preferences.EnemySpawnRate.Value;

            // Call this before anything else touches enemies or weapons. Their hit buffers get
            // their size from this number once. Clients need it too, they create the same enemies.
            internal static void RaisePoolLimit()
            {
                try
                {
                    EnemyManager.maxNumEnemiesPooled = PoolLimit;
                }
                catch (Exception ex)
                {
                    ModLogger.Error("[EnemyPatches] Could not raise the enemy pool limit.", ex);
                }
            }

            [HarmonyPostfix]
            [HarmonyPatch(typeof(EnemyManager), nameof(EnemyManager.GetNumMaxEnemies))]
            public static void GetNumMaxEnemies(ref int __result)
            {
                if (SteamNetworkManager.Mode == SteamNetworkMode.Server && SpawnRateMultiplier > 0f)
                {
                    float newMax = __result * SpawnRateMultiplier;
                    __result = Mathf.Clamp(Mathf.CeilToInt(newMax), 1, PoolLimit - PoolReserve);
                }
            }
        }

        #endregion

        #region Enemy Behavior Patches


        public static bool Heal_Prefix() => SteamNetworkManager.Mode != SteamNetworkMode.Client;

        public static bool IsRunningFromPlayer_Prefix(ref bool __result)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return true;

            __result = false;
            return false;
        }

        public static bool IsStationary_Prefix(ref bool __result)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return true;

            __result = false;
            return false;
        }

        #endregion
    }
}

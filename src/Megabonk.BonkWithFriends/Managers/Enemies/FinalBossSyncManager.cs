using System;
using System.Collections;
using Assets.Scripts.Actors.Enemies;
using Assets.Scripts.Managers;
using Assets.Scripts.Utility;
using Megabonk.BonkWithFriends.Networking.Messages.Client;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Steam;
using Steamworks;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Managers.Enemies;

// Gets everyone ready for the final boss fight. The player must exist before we report ready, and
// the boss waits until everyone is. Uses the scene's own pylons, never copies.
public sealed class FinalBossSyncManager : IDisposable
{
    // Separate from normal ids, boss portals (bit 30) and final portals (bit 29).
    private const int PylonIdBase = 1 << 28;
    private FinalFightController _controller;
    private Coroutine _routine;
    private bool _active;
    private bool _localReady;
    private bool _spawnRequested;
    private bool _bossDefeated;
    private int _revision;
    private int _pylonGeneration;
    private int _appliedRevision;
    private int _appliedPylonGeneration;
    private FinalBossStateMessage _pendingState;

    internal bool CinematicReady => _spawnRequested && _controller;
    internal bool IsSpawningBoss { get; private set; }
    internal bool IsApplyingState { get; private set; }

    internal void BeginScene()
    {
        if (_active) return;
        _active = true;
        _routine = CoroutineRunner.Start(Run());
        ModLogger.Diag("[FinalBossSync] Arena loaded; allowing intro to create the player.");
    }

    internal void MarkLocalReady()
    {
        _localReady = true;
        RegisterPylons();
        ModLogger.Diag($"[FinalBossSync] Player ready; controller={(_controller ? "available" : "pending")}.");
    }

    internal bool TrySpawnBoss(FinalFightController controller)
    {
        _controller = controller;
        _spawnRequested = true;
        if (SteamNetworkManager.Mode != SteamNetworkMode.Server || !_active || !_localReady
            || MatchContext.Current?.SpawnSync.AreAllPlayersReady() != true
            || controller.boss || _bossDefeated)
            return false;

        IsSpawningBoss = true;
        return true;
    }

    internal void FinishBossSpawn(FinalFightController controller)
    {
        if (!IsSpawningBoss) return;
        IsSpawningBoss = false;
        if (!controller.boss)
            return;

        var ctx = MatchContext.Current;
        var boss = controller.boss;
        if (boss.id == 0)
            boss.id = ctx.EnemySpawn.GenerateNextSpecialEnemyNetworkId();
        if (ctx.HostEnemies.GetTrackedEnemy(boss.id) != boss)
        {
            ctx.HostEnemies.RegisterHostEnemy(boss);
            ctx.SmartSpatial.RegisterEnemy(boss);
        }
        _revision++;
        ctx.EnemyRetarget.AssignInitialTarget(boss);
        Publish();
        ModLogger.Diag($"[FinalBossSync] Host spawned boss {boss.id} after arena readiness.");
    }

    internal void EndSpawnAttempt() => IsSpawningBoss = false;

    internal void PylonsStarted(FinalFightController controller)
    {
        _controller = controller;
        RegisterPylons();
        _pylonGeneration++;
        _revision++;
        Publish();
        ModLogger.Diag($"[FinalBossSync] Host activated {controller.activePylons.Count} pylons (phase {controller.currentPhase}).");
    }

    internal void PylonCharged()
    {
        _revision++;
        Publish();
    }

    internal void EnemyReleased(Enemy enemy)
    {
        if (_controller && _controller.boss == enemy)
        {
            _bossDefeated = true;
            _pendingState = null;
        }
    }

    private void RegisterPylons()
    {
        if (!_controller || _controller.pylons == null) return;
        for (int i = 0; i < _controller.pylons.Length; i++)
        {
            var pylon = _controller.pylons[i];
            if (pylon)
                MatchContext.Current.SpawnedObjects.RegisterSharedObject(PylonIdBase + i, pylon.gameObject);
        }
    }

    private IEnumerator Run()
    {
        float nextRequest = 0f;
        float nextError = 0f;
        while (_active && MatchContext.Current?.FinalBossSync == this)
        {
            try
            {
                var ctx = MatchContext.Current;
                if (_localReady && !_bossDefeated)
                {
                    if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
                    {
                        if (_spawnRequested && _controller && !_controller.boss
                            && ctx.SpawnSync.AreAllPlayersReady())
                            _controller.SpawnBoss();
                    }
                    else if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
                    {
                        if (!_controller)
                            _controller = MusicController.Instance?.finalFightController;
                        if (_pendingState != null && Apply(_pendingState))
                            _pendingState = null;
                        // Keep sending until the boss is linked. After that, every phase change
                        // sends a full reliable snapshot.
                        if ((!_controller || !_controller.boss) && Time.realtimeSinceStartup >= nextRequest
                            && ctx.SpawnSync.HasServerStartedSync())
                        {
                            nextRequest = Time.realtimeSinceStartup + 1f;
                            SteamNetworkClient.Instance?.SendMessage(new FinalBossStateRequestMessage
                            {
                                SessionId = ctx.SpawnSync.ServerSessionId,
                                RoundId = ctx.SpawnSync.ServerRoundId
                            });
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                IsSpawningBoss = false;
                if (Time.realtimeSinceStartup >= nextError)
                {
                    nextError = Time.realtimeSinceStartup + 5f;
                    ModLogger.Error("[FinalBossSync] Encounter synchronization failed; will retry", ex);
                }
            }
            yield return new WaitForSecondsRealtime(0.1f);
        }
    }

    internal void SendState(CSteamID client, ulong sessionId, int roundId)
    {
        var sync = MatchContext.Current?.SpawnSync;
        if (!_active || SteamNetworkManager.Mode != SteamNetworkMode.Server || sync == null
            || sessionId == 0 || sessionId != sync.CurrentSessionId || roundId != sync.CurrentRoundId)
            return;
        var state = Capture();
        if (state != null)
            SteamNetworkServer.Instance?.SendMessage(state, client);
    }

    private void Publish()
    {
        var state = Capture();
        if (state != null)
            SteamNetworkServer.Instance?.BroadcastMessage(state);
    }

    private FinalBossStateMessage Capture()
    {
        if (!_active || _bossDefeated || !_controller || !_controller.boss || _controller.boss.hp <= 0f)
            return null;
        var boss = _controller.boss;
        var sync = MatchContext.Current.SpawnSync;
        var state = new FinalBossStateMessage
        {
            SessionId = sync.CurrentSessionId,
            RoundId = sync.CurrentRoundId,
            Revision = _revision,
            PylonGeneration = _pylonGeneration,
            Phase = _controller.currentPhase,
            BossHp = boss.hp,
            PylonCount = _controller.pylons.Length,
            Boss = new EnemySpawnedMessage
            {
                SessionId = sync.CurrentSessionId,
                RoundId = sync.CurrentRoundId,
                EnemyId = boss.id,
                EnemyType = (int)boss.enemyData.enemyName,
                Position = boss.transform.position,
                EulerAngles = boss.transform.eulerAngles,
                MaxHp = boss.maxHp,
                Flags = (int)boss.enemyFlag,
                TargetSteamId = EnemyTargetTracker.GetTarget(boss.id),
                extraSizeMultiplier = 1f
            }
        };
        for (int i = 0; i < state.PylonCount; i++)
        {
            if (_controller.activePylons != null && _controller.activePylons.Contains(_controller.pylons[i]))
                state.ActivePylons.Add(i);
        }
        return state;
    }

    internal void Receive(FinalBossStateMessage state)
    {
        var sync = MatchContext.Current?.SpawnSync;
        if (!_active || _bossDefeated || SteamNetworkManager.Mode != SteamNetworkMode.Client
            || sync == null || state.SessionId == 0 || state.SessionId != sync.ServerSessionId
            || state.RoundId != sync.ServerRoundId || state.Revision <= _appliedRevision
            || state.Boss.EnemyId == 0 || state.BossHp <= 0f)
            return;
        if (_pendingState == null || state.Revision >= _pendingState.Revision)
            _pendingState = state;
        // Link the boss before handling later messages (charge, orbs, boss death). If the scene
        // isn't ready, keep the snapshot for later.
        if (_localReady && Apply(_pendingState))
            _pendingState = null;
    }

    private bool Apply(FinalBossStateMessage state)
    {
        if (!_controller || !_localReady || GameManager.Instance?.player?.inventory == null)
            return false;
        if (_controller.pylons.Length != state.PylonCount)
            throw new InvalidOperationException("Final arena pylon layout differs from host");
        var ctx = MatchContext.Current;
        var spawn = state.Boss;
        var boss = ctx.RemoteEnemies.GetEnemy(spawn.EnemyId);
        if (boss && ((int)boss.enemyData.enemyName != spawn.EnemyType
            || boss.enemyFlag != (EEnemyFlag)spawn.Flags))
        {
            ModLogger.Warning($"[FinalBossSync] Enemy ID {spawn.EnemyId} belongs to a different enemy; cannot bind boss.");
            return false;
        }
        bool spawned = !boss;
        if (spawned)
        {
            ctx.RemoteEnemies.SpawnRemoteEnemy(spawn.EnemyId, spawn.EnemyType, spawn.Position,
                spawn.EulerAngles, spawn.VelXZ, spawn.MaxHp, (EEnemyFlag)spawn.Flags, spawn.extraSizeMultiplier);
            boss = ctx.RemoteEnemies.GetEnemy(spawn.EnemyId);
            if (!boss) return false;
            boss.hp = state.BossHp;
            boss.controlHp = state.BossHp;
            boss._hp_k__BackingField = state.BossHp;
        }
        ctx.RemoteEnemies.ApplyTarget(spawn.EnemyId, spawn.TargetSteamId);
        if (_controller.boss != boss)
        {
            _controller.boss = boss;
            boss.teleportTime = 3.5f;
            _controller.numWeaponsToTake = GameManager.Instance.player.inventory.weaponInventory.GetNumWeapons();
            _controller.takeWeaponAtTime = MyTime.time + 4f;
            _controller.goonsDeadAtTime = MyTime.time;
            FinalFightController.isFightingFinalBoss = true;
            ModLogger.Diag($"[FinalBossSync] Client bound boss network ID {spawn.EnemyId} (local ID {boss.id}) to the final encounter.");
        }

        RegisterPylons();
        bool newPylons = state.PylonGeneration > _appliedPylonGeneration;
        if (_controller.activePylons == null)
            _controller.activePylons = new Il2CppSystem.Collections.Generic.List<BossPylon>();
        if (newPylons)
        {
            foreach (var oldPylon in _controller.activePylons)
                if (oldPylon) oldPylon.Despawn();
            _controller.activePylons.Clear();
        }
        _controller._currentPhase_k__BackingField = state.Phase;
        for (int i = 0; i < _controller.pylons.Length; i++)
        {
            var pylon = _controller.pylons[i];
            if (!pylon) continue;
            if (state.ActivePylons.Contains(i))
            {
                if (!_controller.activePylons.Contains(pylon))
                {
                    _controller.activePylons.Add(pylon);
                    pylon.Set(boss);
                }
            }
            else if (_controller.activePylons.Contains(pylon))
            {
                // Keep vanilla's end effects and give this player their weapons back.
                IsApplyingState = true;
                try { pylon.Complete(); }
                finally { IsApplyingState = false; }
            }
        }
        boss.MakeInvulnerable(state.ActivePylons.Count > 0);
        if (newPylons)
        {
            _controller.audioPylonsSpawn?.Play();
            FinalFightController.A_PylonsStarted?.Invoke();
            ModLogger.Diag($"[FinalBossSync] Client applied {state.ActivePylons.Count} pylons (phase {state.Phase}).");
        }
        _appliedPylonGeneration = state.PylonGeneration;
        _appliedRevision = state.Revision;
        return true;
    }

    public void Dispose()
    {
        _active = false;
        if (_routine != null) CoroutineRunner.Stop(_routine);
        _routine = null;
        _controller = null;
        _pendingState = null;
        IsSpawningBoss = false;
        IsApplyingState = false;
    }
}

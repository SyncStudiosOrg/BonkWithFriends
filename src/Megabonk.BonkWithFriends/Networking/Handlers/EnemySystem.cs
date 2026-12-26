

using Megabonk.BonkWithFriends.Steam;
using Assets.Scripts.Actors;
using Assets.Scripts.Actors.Enemies;
using Assets.Scripts.Game.Combat;
using Assets.Scripts.Game.Combat.EnemySpecialAttacks;
using Megabonk.BonkWithFriends.HarmonyPatches.Enemies;
using Megabonk.BonkWithFriends.HarmonyPatches.Enemies.SpecialAttacks;
using Megabonk.BonkWithFriends.Managers.Enemies;
using Megabonk.BonkWithFriends.Managers.Player;
using Megabonk.BonkWithFriends.Networking.Messages;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Networking.Steam;
using Steamworks;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Systems
{
    public static class EnemySystem
    {
        // Reused for every packet, since this would be the mod's biggest source of garbage in a
        // swarm. Safe because messages are handled one at a time on the main thread.
        private static readonly EnemyStateBatchMessage _stateBatchScratch = new();
        // Same here. The hits inside are still new objects, because the host's queue keeps them.
        private static readonly EnemyDamageBatchMessage _damageBatchScratch = new();
        private static readonly EnemyLifecycleBatchMessage _lifecycleBatchScratch = new();
        private static readonly EnemyRetargetBatchMessage _retargetBatchScratch = new();

        [NetworkMessageHandler(MessageType.EnemySpawned)]
        private static void HandleEnemySpawned(SteamNetworkMessage message)
        {
            var msg = message.Deserialize<EnemySpawnedMessage>();
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client || !EnemyMessageStamp.IsCurrent(msg.SessionId, msg.RoundId))
                return;
            var remoteEnemies = Managers.MatchContext.Current?.RemoteEnemies;
            remoteEnemies?.QueueSpawn(msg);
        }

        [NetworkMessageHandler(MessageType.EnemyMaxHpUpdated)]
        private static void HandleEnemyMaxHpUpdated(SteamNetworkMessage message)
        {
            var msg = message.Deserialize<EnemyMaxHpUpdatedMessage>();
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client
                || !EnemyMessageStamp.IsCurrent(msg.SessionId, msg.RoundId))
                return;

            Managers.MatchContext.Current?.RemoteEnemies.ApplyMaxHpUpdate(msg.EnemyId, msg.MaxHp, msg.Hp);
        }

        [NetworkMessageHandler(MessageType.EnemyDamaged)]
        private static void HandleEnemyDamaged(SteamNetworkMessage message)
        {
            HandleDamage(message.Deserialize<EnemyDamagedMessage>(), message.SteamUserId.m_SteamID);
        }

        [NetworkMessageHandler(MessageType.EnemyDamageBatch)]
        private static void HandleEnemyDamageBatch(SteamNetworkMessage message)
        {
            // Late packet after a disconnect.
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return;
            using var meter = Managers.Diagnostics.PerformanceDiagnostics.Measure("enemy.damage-receive");
            var batch = _damageBatchScratch;
            message.Deserialize(batch);
            foreach (var hit in batch.Hits) HandleDamage(hit, message.SteamUserId.m_SteamID);
        }

        private static void HandleDamage(EnemyDamagedMessage msg, ulong sender)
        {
            if (!EnemyMessageStamp.IsCurrent(msg.SessionId, msg.RoundId))
                return;

            if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
            {
                ApplyEnemyDamage(msg);
            }
            else if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                if (!float.IsFinite(msg.Damage) || msg.Damage < 0f
                    || !float.IsFinite(msg.DamageProcCoefficient) || !float.IsFinite(msg.DamageKnockback))
                    return;
                // Use the real sender, not the id in the message.
                msg.AttackerId = sender;
                // Send the result to everyone, including the attacker.
                if (ApplyEnemyDamage(msg))
                {
                    var enemy = Managers.MatchContext.Current?.HostEnemies.GetTrackedEnemy(msg.EnemyId);
                    msg.ResultHp = enemy ? enemy.hp : 0f;
                    if (msg.ResultHp > 0f)
                        Networking.Handlers.EnemyDamageReplication.Queue(msg);
                }
            }
        }

        // One container reused for all replayed hits, like vanilla's weapons do (IDA). Nobody keeps
        // it after Damage returns, and reusing it resets every field (IDA 0x1804A64D0). Nested
        // replays and hits without an attacker get a new one, so they don't take over the last
        // owner.
        private static DamageContainer _replayContainer;
        private static bool _replayContainerInUse;

        private static DamageContainer RentReplayContainer(bool stamped, float procCoefficient, string damageSource)
        {
            if (!stamped || _replayContainerInUse)
                return new DamageContainer(procCoefficient, damageSource);

            _replayContainerInUse = true;
            if (_replayContainer == null)
                _replayContainer = new DamageContainer(procCoefficient, damageSource);
            else
                _replayContainer.Reuse(procCoefficient, damageSource);
            return _replayContainer;
        }

        private static void ReturnReplayContainer(DamageContainer container)
        {
            if (ReferenceEquals(container, _replayContainer))
                _replayContainerInUse = false;
        }

        internal static void ClearReplayContainer()
        {
            _replayContainer = null;
            _replayContainerInUse = false;
        }

        private static bool ApplyEnemyDamage(EnemyDamagedMessage msg)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.Client
                && Managers.MatchContext.Current?.RemoteEnemies.BufferDamage(
                    msg.EnemyId, msg.EnemyType, msg.EnemyFlag, msg.ResultHp) == true)
                return true;

            Enemy enemy = null;
            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                enemy = Managers.MatchContext.Current?.HostEnemies.GetTrackedEnemy(msg.EnemyId);
            }
            else
            {
                enemy = Managers.MatchContext.Current?.RemoteEnemies.GetEnemy(msg.EnemyId);
            }

            if (enemy == null)
                return false;

            if ((int)enemy.enemyData.enemyName != msg.EnemyType || (int)enemy.enemyFlag != msg.EnemyFlag)
            {
                ModLogger.Warning($"[EnemySystem] Ignored damage for enemy {msg.EnemyId}: sender type/flag {msg.EnemyType}/{msg.EnemyFlag}, local enemy is {enemy.enemyData.enemyName}/{enemy.enemyFlag}.");
                return false;
            }

            if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
            {
                // Only the host's death message kills.
                if (!float.IsFinite(msg.ResultHp) || msg.ResultHp <= 0f
                    || !float.IsFinite(msg.Damage) || msg.Damage < 0f)
                    return false;

                // Start from the host's HP plus this hit, or our own old HP could make vanilla kill
                // it.
                float replayStartHp = msg.ResultHp + msg.Damage;
                // Armor can push that over max HP.
                if (enemy.maxHp > 0f)
                    replayStartHp = Mathf.Min(replayStartHp, enemy.maxHp);
                if (float.IsFinite(replayStartHp) && enemy.hp < replayStartHp)
                {
                    enemy.hp = replayStartHp;
                    enemy.controlHp = replayStartHp;
                }
            }
            else if (enemy.hp <= 0f)
            {
                // Already dead, so this hit is late or a duplicate.
                return false;
            }

            // The attacker's elite multiplier is already in msg.Damage, so cancel vanilla's.
            var damageContainer = RentReplayContainer(msg.AttackerId != 0, msg.DamageProcCoefficient, msg.DamageSource);
            damageContainer.damage = msg.Damage / EnemyPatches.EliteDamageMultiplier(enemy);
            damageContainer.damageEffect = (EDamageEffect)msg.DamageEffect;
            damageContainer.damageBlockedByArmor = msg.DamageBlockedByArmor;
            damageContainer.crit = msg.DamageIsCrit;
            damageContainer.element = (EElement)msg.DamageElement;
            damageContainer.flags = (DcFlags)msg.DamageFlags;
            damageContainer.knockback = msg.DamageKnockback;

            // Needed for kill, money and stat credit.
            if (msg.AttackerId != 0)
                Managers.Combat.WeaponOwnerRegistry.RegisterDamageContainer(damageContainer, msg.AttackerId);

            // So we don't send this hit back out.
            Managers.Enemies.EnemyReplayAuthority.BeginDamage(enemy, damageContainer);
            try
            {
                enemy.Damage(damageContainer);
            }
            finally
            {
                if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
                {
                    // The host's HP counts, even if the replay throws.
                    enemy.hp = msg.ResultHp;
                    enemy.controlHp = msg.ResultHp;
                }
                Managers.Enemies.EnemyReplayAuthority.EndDamage();
                ReturnReplayContainer(damageContainer);
            }

            return true;
        }

        [NetworkMessageHandler(MessageType.EnemyDied)]
        private static void HandleEnemyDied(SteamNetworkMessage message)
        {
            var msg = message.Deserialize<EnemyDiedMessage>();
            if (!EnemyMessageStamp.IsCurrent(msg.SessionId, msg.RoundId))
                return;

            if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
            {
                // Clients don't decide deaths.
                ModLogger.Warning(
                    $"[EnemySystem] Ignored client death notice for enemy {msg.EnemyId} from {message.SteamUserId}");
                return;
            }

            ApplyEnemyDied(msg.EnemyId, msg.EnemyType, msg.EnemyFlag, msg.KillerSteamId);
        }

        private static void ApplyEnemyDied(uint enemyId, int enemyType, int enemyFlag, ulong killerSteamId)
        {
            if (Managers.MatchContext.Current?.RemoteEnemies.CancelPendingSpawn(
                enemyId, enemyType, enemyFlag) == true)
            {
                HarmonyPatches.Combat.KillAttributionPatches.RecordClientKill(enemyId, killerSteamId);
                return;
            }

            var enemy = Managers.MatchContext.Current?.RemoteEnemies.GetEnemy(enemyId);
            if (!enemy)
            {
                // Count the kill even if we don't have the enemy. Counting it twice does nothing.
                HarmonyPatches.Combat.KillAttributionPatches.RecordClientKill(enemyId, killerSteamId);
                return;
            }
            if ((int)enemy.enemyData.enemyName != enemyType || (int)enemy.enemyFlag != enemyFlag)
            {
                ModLogger.Warning($"[EnemySystem] Ignored death for enemy {enemyId}: host type/flag {enemyType}/{enemyFlag}, client has {enemy.enemyData.enemyName}/{enemy.enemyFlag}.");
                return;
            }

            HarmonyPatches.Combat.KillAttributionPatches.RecordClientKill(enemyId, killerSteamId);
            Managers.MatchContext.Current?.RemoteEnemies.RemoveEnemy(enemyId, true, killerSteamId);
        }

        [NetworkMessageHandler(MessageType.EnemyDespawned)]
        private static void HandleEnemyDespawned(SteamNetworkMessage message)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
                return;

            var msg = message.Deserialize<EnemyDespawnedMessage>();
            if (!EnemyMessageStamp.IsCurrent(msg.SessionId, msg.RoundId))
                return;
            ApplyEnemyDespawned(msg.EnemyId, msg.EnemyType, msg.EnemyFlag);
        }

        private static void ApplyEnemyDespawned(uint enemyId, int enemyType, int enemyFlag)
        {
            if (Managers.MatchContext.Current?.RemoteEnemies.CancelPendingSpawn(
                enemyId, enemyType, enemyFlag) == true) return;

            var enemy = Managers.MatchContext.Current?.RemoteEnemies.GetEnemy(enemyId);
            if (!enemy)
                return;
            if ((int)enemy.enemyData.enemyName != enemyType || (int)enemy.enemyFlag != enemyFlag)
            {
                ModLogger.Warning($"[EnemySystem] Ignored despawn for enemy {enemyId}: host type/flag {enemyType}/{enemyFlag}, client has {enemy.enemyData.enemyName}/{enemy.enemyFlag}.");
                return;
            }
            Managers.MatchContext.Current?.RemoteEnemies.DespawnEnemy(enemyId);
        }

        // In the order they were sent. One that fails must not stop the rest.
        [NetworkMessageHandler(MessageType.EnemyLifecycleBatch)]
        private static void HandleEnemyLifecycleBatch(SteamNetworkMessage message)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
                return;

            using var meter = Managers.Diagnostics.PerformanceDiagnostics.Measure("enemy.lifecycle-receive");
            var batch = _lifecycleBatchScratch;
            message.Deserialize(batch);
            if (!EnemyMessageStamp.IsCurrent(batch.SessionId, batch.RoundId))
                return;

            foreach (var e in batch.Entries)
            {
                try
                {
                    switch (e.Kind)
                    {
                        case EnemyLifecycleBatchMessage.Kind.Spawned:
                            Managers.MatchContext.Current?.RemoteEnemies.QueueSpawn(new EnemySpawnedMessage
                            {
                                SessionId = batch.SessionId,
                                RoundId = batch.RoundId,
                                EnemyId = e.EnemyId,
                                EnemyType = e.EnemyType,
                                Position = e.Position,
                                EulerAngles = new Vector3(0f, e.Yaw, 0f),
                                VelXZ = e.VelXZ,
                                MaxHp = e.MaxHp,
                                Flags = e.Flags,
                                TargetSteamId = e.TargetSteamId,
                                extraSizeMultiplier = e.ExtraSizeMultiplier
                            });
                            break;
                        case EnemyLifecycleBatchMessage.Kind.MaxHpUpdated:
                            Managers.MatchContext.Current?.RemoteEnemies.ApplyMaxHpUpdate(e.EnemyId, e.MaxHp, e.Hp);
                            break;
                        case EnemyLifecycleBatchMessage.Kind.Died:
                            ApplyEnemyDied(e.EnemyId, e.EnemyType, e.Flags, e.KillerSteamId);
                            break;
                        case EnemyLifecycleBatchMessage.Kind.Despawned:
                            ApplyEnemyDespawned(e.EnemyId, e.EnemyType, e.Flags);
                            break;
                    }
                }
                catch (System.Exception ex)
                {
                    ModLogger.Warning($"[EnemySystem] Lifecycle entry {e.Kind} for enemy {e.EnemyId} failed.", ex);
                }
            }
        }

        [NetworkMessageHandler(MessageType.EnemyStateBatch)]
        private static void HandleEnemyStateBatch(SteamNetworkMessage message)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
                return;

            using var meter = Managers.Diagnostics.PerformanceDiagnostics.Measure("enemy.state-receive");
            var msg = _stateBatchScratch;
            message.Deserialize(msg);
            if (!EnemyMessageStamp.IsCurrent(msg.SessionId, msg.RoundId))
                return;

            // Look this up once per packet, there are hundreds per second.
            var remoteEnemies = Managers.MatchContext.Current?.RemoteEnemies;
            if (remoteEnemies == null)
                return;

            foreach (var state in msg.States)
            {
                // Also handles enemies we haven't spawned yet (keeps the state for later) and
                // unknown ones (ignored).
                remoteEnemies.OnEnemyStateSnapshot(
                    state.EnemyId,
                    state.PosX,
                    state.PosY,
                    state.PosZ,
                    state.YawQuantized,
                    state.VelX,
                    state.VelZ,
                    state.AngVelQuantized,
                    state.HpFraction,
                    state.ServerTime,
                    state.Seq
                );
            }
        }

        [NetworkMessageHandler(MessageType.EnemySpecialAttack)]
        private static void HandleEnemySpecialAttack(SteamNetworkMessage message)
        {
            var msg = message.Deserialize<EnemySpecialAttackMessage>();
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client || !EnemyMessageStamp.IsCurrent(msg.SessionId, msg.RoundId))
                return;

            Managers.MatchContext.Current?.RemoteEnemies.EnsureSpawned(msg.EnemyId);
            var enemy = Managers.MatchContext.Current?.RemoteEnemies.GetEnemy(msg.EnemyId);
            if (enemy == null)
            {
                ModLogger.Warning(
                    $"[EnemySystem] Enemy {msg.EnemyId} not found for special attack '{msg.AttackName}'");
                return;
            }

            if (enemy.specialAttackController == null)
            {
                ModLogger.Warning(
                    $"[EnemySystem] Enemy {msg.EnemyId} has no specialAttackController");
                return;
            }

            EnemySpecialAttack specialAttack = null;
            foreach (var a in enemy.specialAttackController.attacks)
            {
                if (a.attackName == msg.AttackName)
                {
                    specialAttack = a;
                    break;
                }
            }

            if (specialAttack == null)
            {
                ModLogger.Warning(
                    $"[EnemySystem] Special attack '{msg.AttackName}' not found on enemy {msg.EnemyId}");
                return;
            }

            Rigidbody targetRigidbody = null;
            var localSteamId = LocalSteamIdentity.UserId.m_SteamID;
            if (msg.TargetSteamId == localSteamId)
            {
                targetRigidbody = Managers.MatchContext.Current?.LocalPlayer.LocalPlayer?.CachedRigidbody;
            }
            else
            {
                var remotePlayer = Managers.MatchContext.Current?.RemotePlayers.GetPlayer(new CSteamID(msg.TargetSteamId));
                targetRigidbody = remotePlayer?.CachedRigidbody;
            }

            if (targetRigidbody != null)
                enemy.target = targetRigidbody;

            // Set this first, the attack patches read the tracker and not enemy.target.
            EnemyTargetTracker.SetTarget(msg.EnemyId, msg.TargetSteamId);

            EnemySpecialAttackPatches.SetAllowFromNetwork(true);
            try
            {
                enemy.specialAttackController.UseSpecialAttack(specialAttack);
            }
            finally
            {
                EnemySpecialAttackPatches.SetAllowFromNetwork(false);
            }

            ModLogger.Msg(
                $"[EnemySystem] Enemy {msg.EnemyId} executed special attack '{msg.AttackName}'");
        }

        // Client: the host changed enemy targets.
        [NetworkMessageHandler(MessageType.EnemyRetargetBatch)]
        private static void HandleEnemyRetargetBatch(SteamNetworkMessage message)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
                return;
            using var meter = Managers.Diagnostics.PerformanceDiagnostics.Measure("enemy.retarget-receive");
            var msg = _retargetBatchScratch;
            message.Deserialize(msg);
            if (!EnemyMessageStamp.IsCurrent(msg.SessionId, msg.RoundId))
                return;
            foreach (var e in msg.Entries)
                Managers.MatchContext.Current?.RemoteEnemies.ApplyTarget(e.EnemyId, e.TargetSteamId);
        }
    }
}

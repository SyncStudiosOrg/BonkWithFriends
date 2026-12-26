using Megabonk.BonkWithFriends.Steam;
using System;

using Assets.Scripts.Actors;
using Assets.Scripts.Actors.Enemies;
using Megabonk.BonkWithFriends.HarmonyPatches.Enemies;
using Megabonk.BonkWithFriends.Managers.World;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Steam;
using Steamworks;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Managers.Enemies
{
    // Enemy spawns, ids and their broadcasts. Registration and deaths are host only.
    public class EnemySpawnManager : IDisposable
    {
        private uint _nextSpecialEnemyNetworkId = 1u << 31;

        public void Dispose()
        {
            _nextSpecialEnemyNetworkId = 1u << 31;
        }

        // Vanilla ids count up from 0. A boss spawned outside of that needs an id no later enemy
        // can get.
        public uint GenerateNextSpecialEnemyNetworkId() => _nextSpecialEnemyNetworkId++;

        public void BroadcastEnemySpawn(Enemy enemy, float extraSizeMultiplier)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server) return;
            if (enemy == null) return;

            // The final boss is sent after SpawnBoss is done setting up the fight, in a snapshot
            // that can be replayed.
            if (Managers.MatchContext.Current?.FinalBossSync.IsSpawningBoss == true)
                return;

            uint enemyId = enemy.id;
            if (enemyId == 0)
            {
                ModLogger.Warning($"[EnemySpawnManager] Cannot synchronize enemy spawn: native ID is zero; " +
                    $"enemyType={enemy.enemyData?.enemyName}, flags={enemy.enemyFlag}, hp={enemy.hp}. " +
                    "Host spawning must reserve zero before InitEnemy assigns the ID.");
                return;
            }

            var transform = enemy.transform;
            Vector2 velXZ = Vector2.zero;
            if (enemy.enemyMovement)
            {
                var vel3d = enemy.enemyMovement.baseVelocity;
                velXZ = new Vector2(vel3d.x, vel3d.z);
            }

            Networking.Handlers.EnemyLifecycleReplication.Queue(new EnemyLifecycleBatchMessage.Entry
            {
                Kind = EnemyLifecycleBatchMessage.Kind.Spawned,
                EnemyId = enemyId,
                EnemyType = (int)enemy.enemyData.enemyName,
                Flags = (int)enemy.enemyFlag,
                Position = transform.position,
                Yaw = transform.rotation.eulerAngles.y,
                VelXZ = velXZ,
                MaxHp = enemy.maxHp,
                TargetSteamId = Managers.MatchContext.Current?.EnemyRetarget.AssignInitialTarget(enemy) ?? 0,
                ExtraSizeMultiplier = extraSizeMultiplier
            });
        }

        public void BroadcastEnemyMaxHpUpdated(Enemy enemy)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server || !enemy || enemy.id == 0)
                return;
            if (Managers.MatchContext.Current?.FinalBossSync.IsSpawningBoss == true)
                return; // that snapshot has the final HP

            Networking.Handlers.EnemyLifecycleReplication.QueueMaxHpUpdated(enemy.id,
                (int)enemy.enemyData.enemyName, (int)enemy.enemyFlag, enemy.maxHp, enemy.hp);
        }

        public void BroadcastEnemyDamage(Enemy enemy, DamageContainer damageContainer)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None) return;
            if (enemy == null || damageContainer == null) return;

            uint enemyId = SteamNetworkManager.Mode == SteamNetworkMode.Client
                ? (Managers.MatchContext.Current?.RemoteEnemies.TryGetNetworkId(enemy, out uint networkId) == true ? networkId : 0)
                : enemy.id;
            if (enemyId == 0)
            {
                ModLogger.Warning(
                    $"[EnemySpawnManager] Dropped outgoing enemy hit: no synchronized enemy ID; " +
                    $"role={SteamNetworkManager.Mode}, nativeId={enemy.id}, " +
                    $"enemyType={enemy.enemyData?.enemyName}, flags={enemy.enemyFlag}, " +
                    $"hp={enemy.hp}, damageSource={damageContainer.damageSource}. " +
                    "The hit was not sent to peers.");
                return;
            }

            bool isHost = SteamNetworkManager.Mode == SteamNetworkMode.Server;
            float resultHp = 0f;
            if (isHost)
            {
                // Compare pointers, Unity's == is an interop call per hit.
                var tracked = Managers.MatchContext.Current?.HostEnemies.GetTrackedEnemy(enemyId);
                if (tracked is not null && tracked.Pointer == enemy.Pointer)
                    resultHp = enemy.hp;
                // Deaths have their own message, so don't build this one.
                if (resultHp <= 0f)
                    return;
            }

            ulong attackerId = Combat.WeaponOwnerRegistry.TryGetDamageContainerOwner(damageContainer, out ulong ownerId)
                ? ownerId : LocalSteamIdentity.UserId.m_SteamID;

            // Host: if this player's last hit on the enemy hasn't gone out yet, add to it so
            // clients see one combined number. Clients send every hit, since each one is a damage
            // request.
            if (isHost)
            {
                var waiting = Networking.Handlers.EnemyDamageReplication.PendingHostHit(enemyId);
                if (waiting != null && waiting.AttackerId == attackerId
                    && waiting.SessionId == EnemyMessageStamp.SessionId && waiting.RoundId == EnemyMessageStamp.RoundId)
                {
                    waiting.Absorb(damageContainer.damage, damageContainer.damageBlockedByArmor, damageContainer.crit,
                        damageContainer.knockback, (int)damageContainer.damageEffect, damageContainer.damageSource,
                        damageContainer.procCoefficient, (int)damageContainer.element, (int)damageContainer.flags, resultHp);
                    return;
                }
            }

            var message = new EnemyDamagedMessage();
            message.SessionId = EnemyMessageStamp.SessionId;
            message.RoundId = EnemyMessageStamp.RoundId;
            message.EnemyId = enemyId;
            message.EnemyType = (int)enemy.enemyData.enemyName;
            message.EnemyFlag = (int)enemy.enemyFlag;
            message.Damage = damageContainer.damage;
            message.DamageEffect = (int)damageContainer.damageEffect;
            message.DamageBlockedByArmor = damageContainer.damageBlockedByArmor;
            message.DamageSource = damageContainer.damageSource ?? string.Empty;
            message.DamageProcCoefficient = damageContainer.procCoefficient;
            message.DamageElement = (int)damageContainer.element;
            message.DamageFlags = (int)damageContainer.flags;
            message.DamageKnockback = damageContainer.knockback;
            message.DamageIsCrit = damageContainer.crit;
            message.AttackerId = attackerId;
            message.ResultHp = resultHp;

            Networking.Handlers.EnemyDamageReplication.Queue(message);
        }

        public void RegisterHostEnemy(Enemy enemy)
        {
            Managers.MatchContext.Current?.HostEnemies.RegisterHostEnemy(enemy);
        }

        public void ProcessEnemyDeath(Enemy enemy, DamageContainer deathSource = null)
        {
            if (!enemy) return;

            // Host only. The tracked-enemy check makes it safe to run twice, since both EnemyDied
            // overloads are patched.
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return;

            uint id = enemy.id;
            var hostEnemies = Managers.MatchContext.Current?.HostEnemies;
            if (hostEnemies?.GetTrackedEnemy(id) != enemy)
                return;

            hostEnemies.UnregisterHostEnemy(id, false);

            // Weapon and network damage always has an owner, so no owner means the host's own kill.
            if (deathSource == null ||
                !Combat.WeaponOwnerRegistry.TryGetDamageContainerOwner(deathSource, out ulong killerId))
            {
                killerId = LocalSteamIdentity.UserId.m_SteamID;
            }

            HarmonyPatches.Combat.KillAttributionPatches.RememberKillForRelease(enemy, killerId);

            Networking.Handlers.EnemyLifecycleReplication.Queue(new EnemyLifecycleBatchMessage.Entry
            {
                Kind = EnemyLifecycleBatchMessage.Kind.Died,
                EnemyId = id,
                EnemyType = (int)enemy.enemyData.enemyName,
                Flags = (int)enemy.enemyFlag,
                KillerSteamId = killerId
            });
        }

    }
}

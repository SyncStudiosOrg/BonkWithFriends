using Megabonk.BonkWithFriends.Steam;
using System;
using System.Collections.Generic;
using Megabonk.BonkWithFriends.HarmonyPatches.Combat;
using Megabonk.BonkWithFriends.Managers.Player;
using Megabonk.BonkWithFriends.MonoBehaviours.Player;
using Megabonk.BonkWithFriends.Networking.Messages;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Networking.Steam;
using Steamworks;

namespace Megabonk.BonkWithFriends.Networking.Handlers
{
    public static class PlayerAttackSystem
    {
        private const long MissingPlayerLogIntervalMilliseconds = 5000;
        private static readonly Dictionary<ulong, long> NextMissingPlayerLogTick = new();
        // Reused. The values are copied and relays are serialized right away.
        private static readonly WeaponAttackStartedMessage _attackStartedScratch = new();
        private static readonly WeaponProjectileSpawnedMessage _projectileSpawnedScratch = new();

        [NetworkMessageHandler(MessageType.WeaponAttackStarted)]
        private static void HandleWeaponAttackStarted(SteamNetworkMessage message)
        {
            var msg = _attackStartedScratch;
            message.Deserialize(msg);

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
                msg.SteamUserId = message.SteamUserId.m_SteamID;

            ulong playerSteamId = msg.SteamUserId != 0 ? msg.SteamUserId : message.SteamUserId.m_SteamID;

            var player = Managers.MatchContext.Current?.RemotePlayers.GetPlayer(new CSteamID(playerSteamId));
            if (!player)
            {
                LogMissingRemotePlayerThrottled(playerSteamId, message.Type, msg.AttackId);
                return;
            }

            if (player.State.IsDead)
                return;

            var combatState = player.CombatState;
            if (!combatState)
            {
                ModLogger.Error($"[PlayerAttackSystem] Cannot start mirrored attack: remote combat component is missing; player={playerSteamId}, attack={msg.AttackId}, weapon={msg.WeaponType}.");
                return;
            }

            combatState.StartAttack(
                msg.AttackId,
                msg.WeaponType,
                msg.ProjectileCount,
                msg.BurstInterval,
                msg.ProjectileSize,
                msg.SpawnPosition,
                msg.SpawnRotation
            );

            // Use the real sender's id when relaying.
            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                SteamNetworkServer.Instance?.BroadcastMessageExcept(msg, message.SteamUserId);
            }

            if (ModLogger.IsVerboseEnabled)
                ModLogger.Msg($"[PlayerAttackSystem] Remote attack started: ID={msg.AttackId}, Weapon={msg.WeaponType}");
        }

        [NetworkMessageHandler(MessageType.WeaponProjectileSpawned)]
        private static void HandleWeaponProjectileSpawned(SteamNetworkMessage message)
        {
            var msg = _projectileSpawnedScratch;
            message.Deserialize(msg);

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
                msg.OwnerSteamId = message.SteamUserId.m_SteamID;

            ulong ownerSteamId = msg.OwnerSteamId;
            if (ownerSteamId == 0)
            {
                // No owner in the message, so use the sender.
                ownerSteamId = message.SteamUserId.m_SteamID;
            }

            var player = Managers.MatchContext.Current?.RemotePlayers.GetPlayer(new CSteamID(ownerSteamId));
            if (player == null)
            {
                LogMissingRemotePlayerThrottled(ownerSteamId, message.Type, msg.AttackId);
                return;
            }

            if (player.State.IsDead)
                return;

            var combatState = player.CombatState;
            if (combatState == null)
            {
                ModLogger.Error($"[PlayerAttackSystem] Cannot spawn mirrored projectile: remote combat component is missing; player={ownerSteamId}, attack={msg.AttackId}, projectile={msg.ProjectileId}.");
                return;
            }

            var weaponData = AlwaysManager.Instance?.dataManager?.GetWeapon((EWeapon)msg.WeaponType);
            if (weaponData == null)
            {
                ModLogger.Warning($"[PlayerAttackSystem] Dropped projectile: weapon data is unavailable; player={ownerSteamId}, weapon={msg.WeaponType}, attack={msg.AttackId}, projectile={msg.ProjectileId}.");
                return;
            }

            var weapon = combatState.GetOrCreateWeapon(weaponData);
            if (weapon == null)
            {
                ModLogger.Warning($"[PlayerAttackSystem] Failed to get mirrored weapon {msg.WeaponType}");
                return;
            }

            var projectile = combatState.SpawnProjectile(
                msg.AttackId,
                weapon,
                msg.ProjectileIndex,
                msg.Position,
                msg.Rotation,
                msg.Size,
                msg.ProjectileId
            );

            if (projectile != null)
            {
                if (ModLogger.IsVerboseEnabled)
                    ModLogger.Msg($"[PlayerAttackSystem] Spawned remote projectile Id={msg.ProjectileId} for player {ownerSteamId}");
            }

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                SteamNetworkServer.Instance?.BroadcastMessageExcept(msg, message.SteamUserId);
            }
        }

        [NetworkMessageHandler(MessageType.WeaponAdded)]
        private static void HandleWeaponAdded(SteamNetworkMessage message)
        {
            var msg = message.Deserialize<WeaponAddedMessage>();

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
                msg.SteamUserId = message.SteamUserId.m_SteamID;

            // A client sent it, so the host passes it on to the others.
            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                SteamNetworkServer.Instance?.BroadcastMessageExcept(msg, message.SteamUserId);
            }

            ulong playerSteamId = msg.SteamUserId != 0 ? msg.SteamUserId : message.SteamUserId.m_SteamID;
            if (playerSteamId == LocalSteamIdentity.UserId.m_SteamID) return;

            var weaponData = AlwaysManager.Instance?.dataManager?.GetWeapon((EWeapon)msg.WeaponType);
            if (weaponData == null)
            {
                ModLogger.Warning($"[PlayerAttackSystem] WeaponAdded with unknown weapon type: {msg.WeaponType}");
                return;
            }

            // Projectile weapons show up with their first attack. Only auras have to be added here,
            // and remembered for the next floors.
            if (!weaponData.isAura) return;

            if (AuraSyncPatches.RegisterRemoteAura(playerSteamId, msg.WeaponType, msg.AuraScale, msg.ShieldCount))
                ModLogger.Diag($"[AuraSync] Registered remote aura from network; weapon={weaponData.eWeapon}, sender={message.SteamUserId.m_SteamID}, claimedOwner={msg.SteamUserId}, resolvedOwner={playerSteamId}, role={SteamNetworkManager.Mode}.");
            AuraSyncPatches.AttachVisualAura(weaponData, playerSteamId);
        }

        private static void LogMissingRemotePlayerThrottled(ulong steamUserId, MessageType messageType, uint attackId)
        {
            long now = Environment.TickCount64;
            if (NextMissingPlayerLogTick.TryGetValue(steamUserId, out long nextLogTick) &&
                now < nextLogTick)
            {
                return;
            }

            NextMissingPlayerLogTick[steamUserId] = now + MissingPlayerLogIntervalMilliseconds;
            ModLogger.Warning($"[PlayerAttackSystem] Dropped {messageType}: remote avatar is unavailable; player={steamUserId}, attack={attackId}, role={SteamNetworkManager.Mode}. This message was not applied.");
        }

    }
}

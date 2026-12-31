
using Megabonk.BonkWithFriends.Components;
using Assets.Scripts.Camera;
using Assets.Scripts.Managers;
using Megabonk.BonkWithFriends.HarmonyPatches.Player;
using Megabonk.BonkWithFriends.HarmonyPatches.Game;
using Megabonk.BonkWithFriends.Managers.Player;
using Megabonk.BonkWithFriends.Managers.Revive;
using Megabonk.BonkWithFriends.Managers.World;
using Megabonk.BonkWithFriends.MonoBehaviours.Player;
using Megabonk.BonkWithFriends.Networking.Messages;
using Megabonk.BonkWithFriends.Networking.Messages.Client;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Networking.Steam;
using Megabonk.BonkWithFriends.Player;
using Steamworks;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Networking.Handlers
{
    public static class PlayerSystem
    {
        // Reused. Handled and relayed right away on the main thread.
        private static readonly PlayerMovementMessage _movementScratch = new();
        private static readonly AnimationStateMessage _animationScratch = new();
        private static readonly PlayerStateMessage _stateScratch = new();

        [NetworkMessageHandler(MessageType.PlayerJoined)]
        private static void HandlePlayerJoined(SteamNetworkMessage message) {
            var msg = message.Deserialize<PlayerJoinedMessage>();
            ModLogger.Msg($"[Client] Player {message.SteamUserId} joined as {(ECharacter)msg.Character}.");
        }

        [NetworkMessageHandler(MessageType.PlayerLeft)]
        private static void HandlePlayerLeft(SteamNetworkMessage message) {
            var msg = message.Deserialize<PlayerLeftMessage>();
            ModLogger.Msg($"[Client] Player {msg.SteamUserId} left.");
        }

        [NetworkMessageHandler(MessageType.PlayerMovement)]
        private static void HandleMovement(SteamNetworkMessage message)
        {
            var msg = _movementScratch;
            message.Deserialize(msg);

            // SteamUserId is set, so a client sent it. Pass it on to the others.
            if (SteamNetworkManager.Mode == SteamNetworkMode.Server && msg.SteamUserId != 0)
            {
                SteamNetworkServer.Instance?.BroadcastMessageExcept(msg, message.SteamUserId);
            }

            // 0 means it's the host's own, so use the sender.
            ulong playerSteamId = msg.SteamUserId != 0 ? msg.SteamUserId : message.SteamUserId.m_SteamID;

            var player = Managers.MatchContext.Current?.RemotePlayers.GetPlayer(new CSteamID(playerSteamId));
            if (player)
            {
                if (player.TryGetRemotePlayerInterpolation(out var interpolation))
                {
                    interpolation.OnRemoteMovementUpdate(
                        msg.Position, msg.Rotation, msg.Velocity, msg.ServerTime);
                }
            }
            else
            {
                ModLogger.Warning($"[PlayerSystem] Movement for unknown player {playerSteamId} (msg.SteamUserId={msg.SteamUserId}, sender={message.SteamUserId})");
            }
        }

        [NetworkMessageHandler(MessageType.AnimationState)]
        private static void HandleAnimationState(SteamNetworkMessage message)
        {
            var msg = _animationScratch;
            message.Deserialize(msg);

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server && msg.SteamUserId != 0)
            {
                SteamNetworkServer.Instance?.BroadcastMessageExcept(msg, message.SteamUserId);
            }

            ulong playerSteamId = msg.SteamUserId != 0 ? msg.SteamUserId : message.SteamUserId.m_SteamID;

            var player = Managers.MatchContext.Current?.RemotePlayers.GetPlayer(new CSteamID(playerSteamId));
            if (player)
            {
                if (player.TryGetRemoteAnimationController(out var animationController))
                {
                    animationController.OnAnimationStateUpdate(msg.StateFlags);
                }
            }
        }

        [NetworkMessageHandler(MessageType.PlayerState)]
        private static void HandlePlayerState(SteamNetworkMessage message) {
            var msg = _stateScratch;
            message.Deserialize(msg);

            // Use the real sender's id, so a client can't change someone else's state.
            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
                msg.SteamUserId = message.SteamUserId.m_SteamID;

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server && msg.SteamUserId != 0)
            {
                SteamNetworkServer.Instance?.BroadcastMessageExcept(msg, message.SteamUserId);
            }

            ulong playerSteamId = msg.SteamUserId != 0 ? msg.SteamUserId : message.SteamUserId.m_SteamID;

            var state = new PlayerState
            {
                CurrentHp = msg.Hp,
                MaxHp = msg.MaxHp,
                Shield = msg.Shield,
                MaxShield = msg.MaxShield,
                IsDead = msg.IsDead
            };

            Managers.MatchContext.Current?.RemotePlayers.UpdatePlayerState(new CSteamID(playerSteamId), state);

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server && state.IsDead)
                GameStatePatches.TryEndGameIfAllPlayersDead();

            ModLogger.Msg("Updated Player State");
        }

        [NetworkMessageHandler(MessageType.XpGained)]
        private static void HandleXpGained(SteamNetworkMessage message)
        {
            var msg = message.Deserialize<XpGainedMessage>();

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                // Only the host's setting matters.
                if (Preferences.LevelSync?.Value != true)
                    return;

                SteamNetworkServer.Instance?.BroadcastMessageExcept(msg, message.SteamUserId);
            }

            if (msg.Gain < 0 || msg.Xp < 0)
                return;

            var localXp = Managers.MatchContext.Current?.LocalPlayer?._myPlayer?.inventory?.playerXp;
            if (localXp == null)
            {
                // The sender's next message fixes our total.
                ModLogger.Warning($"[XpSync] Cannot apply shared XP gain {msg.Gain} - local player not ready");
                return;
            }

            // Add the gain so pickups at the same moment all count, then raise to the sender's
            // total if we missed something. AddXp(0) updates the level and shows the level-up
            // screen without giving XP.
            long target = System.Math.Max((long)localXp.xp + msg.Gain, msg.Xp);
            if (target <= localXp.xp)
                return;

            PlayerPatches.SetAddingXpFromNetwork(true);
            try
            {
                localXp.xp = (int)System.Math.Min(target, int.MaxValue);
                localXp.AddXp(0);
            }
            catch (System.Exception ex)
            {
                ModLogger.Error($"[XpSync] Exception applying shared XP: {ex}");
            }
            finally
            {
                PlayerPatches.SetAddingXpFromNetwork(false);
            }

            if (ModLogger.IsVerboseEnabled)
                ModLogger.Msg($"[XpSync] Applied shared XP gain {msg.Gain} (sender total {msg.Xp}) from {message.SteamUserId}; now {localXp.xp}");
        }

        #region Revive System

        [NetworkMessageHandler(MessageType.PlayerDied)]
        private static void HandlePlayerDied(SteamNetworkMessage message)
        {
            var msg = message.Deserialize<PlayerDiedMessage>();

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                ulong authenticatedSteamId = message.SteamUserId.m_SteamID;
                if (msg.SteamUserId != authenticatedSteamId)
                {
                    ModLogger.Warning(
                        $"[PlayerSystem] Corrected spoofed death id {msg.SteamUserId} to authenticated sender {authenticatedSteamId}");
                    msg.SteamUserId = authenticatedSteamId;
                }
            }

            ModLogger.Msg(
                $"[PlayerSystem] Player {msg.PlayerName} ({msg.SteamUserId}) died at {msg.DeathPosition}");

            // Only change these fields. UpdatePlayerState replaces the whole struct, and losing
            // MaxHp would revive them with 0 HP.
            var remotePlayer = Managers.MatchContext.Current?.RemotePlayers.GetPlayer(new CSteamID(msg.SteamUserId));
            if (remotePlayer)
            {
                var state = remotePlayer.State;
                state.IsDead = true;
                state.CurrentHp = 0;
                remotePlayer.State = state;
            }
            else
            {
                // No avatar yet (the floor just started). Remember the death, or they'd count as
                // alive and the run could never end.
                Managers.MatchContext.Current?.RemotePlayers.MarkDeathBeforeCreation(new CSteamID(msg.SteamUserId));
            }

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                // That may have been the last one alive. End the run before spawning a shrine
                // nobody can use.
                if (GameStatePatches.TryEndGameIfAllPlayersDead())
                    return;

                Managers.MatchContext.Current?.ReviveShrines.OnPlayerDied(msg.SteamUserId, msg.PlayerName, msg.DeathPosition);
                // Don't wait for the next retarget. IsDead is already set, so they won't be picked
                // again.
                Managers.MatchContext.Current?.EnemyRetarget.RetargetAwayFrom(msg.SteamUserId);
            }
        }

        [NetworkMessageHandler(MessageType.GameOver)]
        private static void HandleGameOver(SteamNetworkMessage message)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
                return;

            message.Deserialize<GameOverMessage>();
            ModLogger.Msg("[PlayerSystem] Received authoritative game-over from host");
            GameStatePatches.HandleAuthoritativeGameOver();
        }

        [NetworkMessageHandler(MessageType.ReviveShrineSpawn)]
        private static void HandleReviveShrineSpawn(SteamNetworkMessage message)
        {
            var msg = message.Deserialize<ReviveShrineSpawnMessage>();

            ModLogger.Msg(
                $"[PlayerSystem] Spawning shrine for {msg.DeadPlayerName} at {msg.SpawnPosition}");

            Managers.MatchContext.Current?.ReviveShrines.SpawnShrine(msg.DeadPlayerSteamId, msg.DeadPlayerName, msg.SpawnPosition);
        }

        [NetworkMessageHandler(MessageType.PlayerReviveRequest)]
        private static void HandlePlayerReviveRequest(SteamNetworkMessage message)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return;

            var msg = message.Deserialize<PlayerReviveRequestMessage>();

            ModLogger.Msg(
                $"[PlayerSystem] Revive request for player {msg.DeadPlayerSteamId}");

            var shrine = Managers.MatchContext.Current?.ReviveShrines.GetShrine(msg.DeadPlayerSteamId);
            if (shrine != null)
            {
                shrine.ProcessRevive(message.SteamUserId.m_SteamID);
                Managers.MatchContext.Current?.ReviveShrines.RemoveShrine(msg.DeadPlayerSteamId, shrine);
            }
            else
            {
                ModLogger.Warning(
                    $"[PlayerSystem] No shrine found for player {msg.DeadPlayerSteamId}");
            }
        }

        [NetworkMessageHandler(MessageType.PlayerRevived)]
        private static void HandlePlayerRevived(SteamNetworkMessage message)
        {
            var msg = message.Deserialize<PlayerRevivedMessage>();

            ModLogger.Msg(
                $"[PlayerSystem] Player {msg.PlayerSteamId} revived at {msg.RevivePosition}");

            if (msg.ReviverSteamId == Megabonk.BonkWithFriends.Steam.LocalSteamIdentity.UserId.m_SteamID)
                Managers.Party.TeamStats.AddLocalRevive();

            var shrine = Managers.MatchContext.Current?.ReviveShrines.GetShrine(msg.PlayerSteamId);
            if (shrine != null)
            {
                shrine.ExecuteRevive();

                // The host does this in ProcessRevive.
                if (shrine.gameObject != null)
                {
                    Object.Destroy(shrine.gameObject);
                }

                Managers.MatchContext.Current?.ReviveShrines.RemoveShrine(msg.PlayerSteamId, shrine);
            }
            else
            {
                // Revive them anyway, or they'd stay dead on this machine.
                ModLogger.Warning(
                    $"[PlayerSystem] No shrine found for revived player {msg.PlayerSteamId}, reviving without it");
                ReviveShrine.RevivePlayer(msg.PlayerSteamId, msg.RevivePosition);
            }
        }

        #endregion

        [NetworkMessageHandler(MessageType.InteractableUsed)]
        private static void HandleInteractableUsed(SteamNetworkMessage steamNetworkMessage) {
            var msg = steamNetworkMessage.Deserialize<InteractableUsedMessage>();

            // Don't trust the id in the message, use the sender's.
            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
                msg.PlayerSteamId = steamNetworkMessage.SteamUserId.m_SteamID;

            ModLogger.Msg($"Player {msg.PlayerSteamId} used interactable: ID={msg.ObjectId}");

            var spawnedObjects = Managers.MatchContext.Current?.SpawnedObjects;
            if (spawnedObjects == null)
                return;

            // Portals first. The final boss teleport and win portal have ids a client may not have
            // registered yet, so the unknown-object check below would reject them.
            if (spawnedObjects.HandlePortalUseMessage(msg))
                return;

            if (!spawnedObjects.GetObject(msg.ObjectId))
            {
                ModLogger.Warning($"[PlayerSystem] Rejected use of unknown object {msg.ObjectId}");
                return;
            }

            var bossSpawner = spawnedObjects.GetObject(msg.ObjectId)?.GetComponentInChildren<InteractableBossSpawner>(true);
            bool bossWasActive = bossSpawner != null && bossSpawner.bossEnemies != null;
            spawnedObjects.HandleObjectUsed(msg);

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                if (bossSpawner != null)
                {
                    if (!bossWasActive && HarmonyPatches.Items.BossPortalAuthorityPatches.HasSpawnedBoss(bossSpawner))
                        SteamNetworkServer.Instance?.BroadcastMessage(msg);
                    else if (Managers.BossRally.BossRallyManager.IsPending(bossSpawner))
                        ModLogger.Msg($"[PlayerSystem] Boss spawner {msg.ObjectId} counting down for the rally; commit follows the spawn");
                    else
                        ModLogger.Warning($"[PlayerSystem] Boss spawner {msg.ObjectId} did not spawn a boss; no commit sent");
                }
                else
                    SteamNetworkServer.Instance?.BroadcastMessageExcept(msg, new CSteamID(msg.PlayerSteamId));
            }
        }

        [NetworkMessageHandler(MessageType.BossRally)]
        private static void HandleBossRally(SteamNetworkMessage message)
        {
            var msg = message.Deserialize<BossRallyMessage>();
            Managers.BossRally.BossRallyManager.HandleRallyMessage(msg);
        }

        [NetworkMessageHandler(MessageType.BossPortalUnlocked)]
        private static void HandleBossPortalUnlocked(SteamNetworkMessage message)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
                return;

            var msg = message.Deserialize<BossPortalUnlockedMessage>();
            var spawnedObjects = Managers.MatchContext.Current?.SpawnedObjects;
            spawnedObjects?.HandleBossPortalUnlocked(msg.PortalObjectId);

            // Only remove this boss's minimap arrow. A_BossDefeated would call every MinimapCamera,
            // and one without a bossSpawner throws.
            var bossSpawner = spawnedObjects?.GetBossSpawnerForPortal(msg.PortalObjectId);
            var minimap = GameManager.Instance?.player?.minimapCamera?.GetComponent<MinimapCamera>();
            if (bossSpawner != null && minimap != null)
                minimap.RemoveArrow(bossSpawner.transform);
        }

        [NetworkMessageHandler(MessageType.ReviveAll)]
        private static void HandleReviveAll(SteamNetworkMessage message)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                // A client used a portal and asked for a revive.
                ReviveAllAndBroadcast();
            }
            else if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
            {
                Managers.MatchContext.Current?.LocalPlayer.ReviveLocalPlayer();
            }
        }

        // Host: revives itself and tells every client to do the same. Does nothing for living
        // players.
        internal static void ReviveAllAndBroadcast()
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return;

            Managers.MatchContext.Current?.LocalPlayer.ReviveLocalPlayer();
            SteamNetworkServer.Instance?.BroadcastMessage(new Networking.Messages.Shared.ReviveAllMessage());
        }
    }
}


using Megabonk.BonkWithFriends.Managers.Enemies;
using Megabonk.BonkWithFriends.Managers.World;
using Megabonk.BonkWithFriends.MonoBehaviours.Enemies;
using Megabonk.BonkWithFriends.Networking.Messages;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Models;
using Megabonk.BonkWithFriends.Networking.Steam;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Systems
{
    public static class FinalBossSystem
    {
        [NetworkMessageHandler(MessageType.FinalBossState)]
        private static void HandleFinalBossState(SteamNetworkMessage message)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
                Managers.MatchContext.Current?.FinalBossSync.Receive(message.Deserialize<FinalBossStateMessage>());
        }

        [NetworkMessageHandler(MessageType.FinalBossStateRequest)]
        private static void HandleFinalBossStateRequest(SteamNetworkMessage message)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server) return;
            var request = message.Deserialize<Networking.Messages.Client.FinalBossStateRequestMessage>();
            Managers.MatchContext.Current?.FinalBossSync.SendState(message.SteamUserId, request.SessionId, request.RoundId);
        }

        [NetworkMessageHandler(MessageType.FinalBossOrbSpawned)]
        private static void HandleOrbSpawned(SteamNetworkMessage message)
        {
            var msg = message.Deserialize<FinalBossOrbSpawnedMessage>();

            // The host spawns its own.
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
                return;

            if (!MusicController.Instance || !MusicController.Instance.finalFightController)
            {
                ModLogger.Warning("[FinalBossSystem] FinalFightController not available");
                return;
            }

            var boss = MusicController.Instance.finalFightController.boss;
            if (!boss)
            {
                ModLogger.Warning("[FinalBossSystem] Boss not found");
                return;
            }

            var bossPosition = boss.transform.position;

            GameObject orbGameObject = null;
            switch (msg.OrbType)
            {
                case OrbType.Bleed:
                    orbGameObject = GameObject.Instantiate(MusicController.Instance.finalFightController.orbBleed);
                    orbGameObject.transform.position = bossPosition;
                    var orbBleed = orbGameObject.GetComponent<BossOrbBleed>();
                    if (orbBleed)
                    {
                        orbBleed.isFired = false;
                        orbBleed.Set(boss, MusicController.Instance.finalFightController.currentPhase,
                            MusicController.Instance.finalFightController.currentPhase + 1, 1);
                    }
                    break;

                case OrbType.Following:
                    orbGameObject = GameObject.Instantiate(MusicController.Instance.finalFightController.orbFollowing);
                    orbGameObject.transform.position = bossPosition;
                    var orbFollowing = orbGameObject.GetComponent<BossOrb>();
                    if (orbFollowing)
                    {
                        orbFollowing.isFired = false;
                        orbFollowing.Set(1, MusicController.Instance.finalFightController.currentPhase, boss, 1, 1);
                    }
                    break;

                case OrbType.Shooty:
                    orbGameObject = GameObject.Instantiate(MusicController.Instance.finalFightController.orbShooty);
                    orbGameObject.transform.position = bossPosition;
                    var orbShooty = orbGameObject.GetComponent<BossOrbShooty>();
                    if (orbShooty)
                    {
                        orbShooty.isFired = false;
                        orbShooty.Set(boss, MusicController.Instance.finalFightController.currentPhase,
                            MusicController.Instance.finalFightController.currentPhase + 1, 1);
                    }
                    break;
            }

            if (orbGameObject)
            {
                var interpolator = orbGameObject.AddComponent<BossOrbInterpolator>();
                interpolator.Initialize(orbGameObject);

                Managers.MatchContext.Current?.FinalBossOrbs.SetOrbTarget(msg.TargetId, orbGameObject, msg.OrbId);

                ModLogger.Msg($"[FinalBossSystem] Spawned {msg.OrbType} orb (ID: {msg.OrbId})");
            }
        }

        [NetworkMessageHandler(MessageType.FinalBossOrbsUpdate)]
        private static void HandleOrbsUpdate(SteamNetworkMessage message)
        {
            var msg = message.Deserialize<FinalBossOrbsUpdateMessage>();

            if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
                return;

            foreach (var orbUpdate in msg.Orbs)
            {
                var orbGameObject = Managers.MatchContext.Current?.FinalBossOrbs.GetOrbById(orbUpdate.Id);
                if (orbGameObject)
                {
                    var interpolator = orbGameObject.GetComponent<BossOrbInterpolator>();
                    if (interpolator)
                    {
                        interpolator.AddSnapshot(new BossOrbSnapshot
                        {
                            Timestamp = Time.timeAsDouble,
                            Position = orbUpdate.Position
                        });
                    }
                }
            }
        }

        [NetworkMessageHandler(MessageType.FinalBossOrbDestroyed)]
        private static void HandleOrbDestroyed(SteamNetworkMessage message)
        {
            var msg = message.Deserialize<FinalBossOrbDestroyedMessage>();

            var orbGameObject = Managers.MatchContext.Current?.FinalBossOrbs.GetOrbById(msg.OrbId);
            if (orbGameObject)
            {
                GameObject.Destroy(orbGameObject);
                Managers.MatchContext.Current?.FinalBossOrbs.RemoveOrb(orbGameObject);
                ModLogger.Msg($"[FinalBossSystem] Destroyed orb (ID: {msg.OrbId})");
            }
        }

        [NetworkMessageHandler(MessageType.BossLampCharge)]
        private static void HandleBossLampCharge(SteamNetworkMessage message)
        {
            var msg = message.Deserialize<BossLampChargeMessage>();

            var lampObj = Managers.MatchContext.Current?.SpawnedObjects.GetObject(msg.LampId);
            if (!lampObj)
            {
                ModLogger.Warning($"[FinalBossSystem] Lamp with ID {msg.LampId} not found");
                return;
            }

            var lamp = lampObj.GetComponent<BossLamp>();
            if (!lamp)
            {
                ModLogger.Warning($"[FinalBossSystem] BossLamp component not found on object {msg.LampId}");
                return;
            }

            var objects = Managers.MatchContext.Current?.SpawnedObjects;
            if (objects == null) return;
            using (objects.SuppressNetworkMessages())
            {
                if (msg.IsStarting)
                    lamp.OnTriggerEnter();
                else
                    lamp.OnTriggerExit();
            }

            // So far only the host knows about this charge. Tell every client so they show it too.
            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
                SteamNetworkServer.Instance?.BroadcastMessage(msg);

            ModLogger.Msg($"[FinalBossSystem] Lamp {msg.LampId} charge {(msg.IsStarting ? "started" : "stopped")}");
        }

        [NetworkMessageHandler(MessageType.BossLampState)]
        private static void HandleBossLampState(SteamNetworkMessage message)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
                return;

            var msg = message.Deserialize<BossLampStateMessage>();
            if (!EnemyMessageStamp.IsCurrent(msg.SessionId, msg.RoundId))
                return;

            var lampObject = Managers.MatchContext.Current?.SpawnedObjects.GetObject(msg.LampId);
            var lamp = lampObject ? lampObject.GetComponent<BossLamp>() : null;
            if (!lamp)
            {
                ModLogger.Warning($"[FinalBossSystem] Lamp {msg.LampId} not found for host state");
                return;
            }

            HarmonyPatches.FinalBoss.BossLampPatches.ApplyHostState(lamp, msg.IsTurnedOn);
        }

        [NetworkMessageHandler(MessageType.BossPylonCharge)]
        private static void HandleBossPylonCharge(SteamNetworkMessage message)
        {
            var msg = message.Deserialize<BossPylonChargeMessage>();

            var pylonObj = Managers.MatchContext.Current?.SpawnedObjects.GetObject(msg.PylonId);
            if (!pylonObj)
            {
                ModLogger.Warning($"[FinalBossSystem] Pylon with ID {msg.PylonId} not found");
                return;
            }

            var pylon = pylonObj.GetComponent<BossPylon>();
            if (!pylon)
            {
                ModLogger.Warning($"[FinalBossSystem] BossPylon component not found on object {msg.PylonId}");
                return;
            }

            var objects = Managers.MatchContext.Current.SpawnedObjects;
            using (objects.SuppressNetworkMessages())
            {
                if (msg.IsStarting)
                    pylon.OnTriggerEnter();
                else
                    pylon.OnTriggerExit();
            }

            // Clients wait for this before they start charging.
            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
                SteamNetworkServer.Instance?.BroadcastMessage(msg);

            ModLogger.Msg($"[FinalBossSystem] Pylon {msg.PylonId} charge {(msg.IsStarting ? "started" : "stopped")}");
        }
    }
}

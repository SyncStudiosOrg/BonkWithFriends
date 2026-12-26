using Megabonk.BonkWithFriends.Networking.Handlers;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Steam;
using System.Collections.Generic;
using HarmonyLib;

using Assets.Scripts.Actors;
using Assets.Scripts.Inventory__Items__Pickups.Pickups;
using Megabonk.BonkWithFriends.Managers;
using Megabonk.BonkWithFriends.Networking.Messages.Client;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Steam;
using Steamworks;
using UnityEngine;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Items
{
    [HarmonyPatch]
    public static class PickupPatches
    {
        private static readonly List<Pickup> XpPickupBuffer = new(256);
        private static readonly List<ulong> AlivePlayerIdsBuffer = new(Preferences.MaxPlayers?.Value ?? 4);
        // Scratch list for GetAlivePlayerIds, which copies the ids out before returning.
        private static readonly List<MonoBehaviours.Player.NetworkedPlayer> AlivePlayersBuffer =
            new(Preferences.MaxPlayers?.Value ?? 4);
        private static readonly Dictionary<int, long> NextUntrackedApplyLogTick = new();

        [HarmonyPrefix]
        [HarmonyPatch(typeof(PickupManager), nameof(PickupManager.SpawnPickup))]
        public static bool OnPickupSpawned_Prefix(ref Pickup __result, int ePickup, Vector3 pos, ref int value, ref bool useRandomOffsetPosition)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return true;

            useRandomOffsetPosition = false;

            var pickupManager = MatchContext.Current?.Pickups;
            if (pickupManager?.IsSpawningFromNetwork == true)
                return true;

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                // LevelSync off and a client got the kill: only their machine gets the orb. Skip
                // the spawn here and send them the value. The id comes from the shared counter so
                // it can't clash with a normal orb.
                ulong killerSteamId = pickupManager?.CurrentKillSpawnKiller ?? 0;

                // Only set with LevelSync off. Scaled here so our own orb and the value we send
                // match.
                if (killerSteamId != 0 && ePickup == (int)EPickup.Xp &&
                    Preferences.LevelSync?.Value != true && Preferences.PlayerCountBalance.Value)
                    value = GameBalance.ScaleKillXp(value);

                if (killerSteamId != 0
                    && ePickup == (int)EPickup.Xp
                    && killerSteamId != LocalSteamIdentity.UserId.m_SteamID)
                {
                    PickupReplication.Queue(new PickupBatchMessage.Entry
                    {
                        Kind = PickupBatchMessage.Kind.Spawned,
                        PickupId = pickupManager.AllocatePickupId(),
                        EPickup = ePickup,
                        Position = pos,
                        Value = value,
                        PlayerId = killerSteamId,
                    }, pickupManager.CurrentSessionId, pickupManager.CurrentRoundId, killerSteamId);

                    __result = null;
                    return false;
                }

                return true;
            }

            return false;
        }

        // Vanilla merges a new orb into a nearby one. Never merge private and shared orbs, or two
        // machines could collect the same value.
        [HarmonyPostfix]
        [HarmonyPatch(typeof(PickupManager), nameof(PickupManager.CheckOverlap))]
        public static void CheckOverlap_Postfix(ref bool __result, ref Pickup __2)
        {
            if (!__result || SteamNetworkManager.Mode == SteamNetworkMode.None)
                return;

            var pickupManager = MatchContext.Current?.Pickups;
            if (pickupManager == null || __2 == null)
                return;

            // Network spawns have fixed ids. Merging two would break later follow/despawn messages.
            if (pickupManager.IsSpawningFromNetwork)
            {
                __result = false;
                __2 = null;
                return;
            }

            int existingId = pickupManager.GetPickupId(__2);
            bool existingIsPrivate = existingId != -1 && pickupManager.IsPrivateToLocal(existingId);

            if (existingIsPrivate == pickupManager.IsSpawningPrivateOrb)
                return;

            __result = false;
            __2 = null;
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(PickupStackableList), nameof(PickupStackableList.AddPickup))]
        public static void OnStackablePickupAdded_Prefix(PickupStackableList __instance)
        {
            // At its list cap vanilla merges two orbs to add a third. The host sends those changes
            // itself, so clients keep each id on its own object until then.
            if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
                __instance.maxObjects = int.MaxValue;
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(PickupManager), nameof(PickupManager.GetNewPickup))]
        private static void GetNewPickup_Prefix(EPickup pickup, out (bool changed, int limit) __state)
        {
            __state = default;
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
                return;

            // Clients can't merge orbs, but the factory has its own CountAll cap and returns null
            // there, which crashes GetNewPickup. Lift that cap for this one call and always restore
            // it.
            if (pickup == EPickup.Xp)
            {
                __state = (true, PickupManager.maxXpObjects);
                PickupManager.maxXpObjects = int.MaxValue;
            }
            else if (pickup == EPickup.Gold)
            {
                __state = (true, MoneyFlying.maxMoneyObjects);
                MoneyFlying.maxMoneyObjects = int.MaxValue;
            }
        }

        [HarmonyFinalizer]
        [HarmonyPatch(typeof(PickupManager), nameof(PickupManager.GetNewPickup))]
        private static void GetNewPickup_Finalizer(EPickup pickup, (bool changed, int limit) __state)
        {
            if (!__state.changed)
                return;

            if (pickup == EPickup.Xp)
                PickupManager.maxXpObjects = __state.limit;
            else if (pickup == EPickup.Gold)
                MoneyFlying.maxMoneyObjects = __state.limit;
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(Pickup), nameof(Pickup.AddValue), new[] { typeof(int) })]
        public static void OnPickupValueAdded_Postfix(Pickup __instance)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
                MatchContext.Current?.Pickups?.BroadcastPickupValueUpdated(__instance);
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(Pickup), nameof(Pickup.AddValue), new[] { typeof(Pickup) })]
        public static void OnPickupValueMerged_Postfix(Pickup __instance)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
                MatchContext.Current?.Pickups?.BroadcastPickupValueUpdated(__instance);
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(PickupManager), nameof(PickupManager.SpawnPickup))]
        public static void OnPickupSpawned_Postfix(Pickup __result, int ePickup, Vector3 pos, int value)
        {
            if (SteamNetworkLobbyManager.State != SteamNetworkLobbyState.Joined || SteamNetworkManager.Mode != SteamNetworkMode.Server || __result == null)
                return;

            MatchContext.Current?.Pickups?.BroadcastPickupSpawned(__result, ePickup);
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(Pickup), nameof(Pickup.StartFollowingPlayer))]
        public static bool OnPickupStartFollow_Prefix(Pickup __instance)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return true;

            var pickupManager = MatchContext.Current?.Pickups;
            if (pickupManager == null)
                return true;

            if (pickupManager.IsProcessingRemoteCollection)
                return true;

            int pickupId = pickupManager.GetPickupId(__instance);
            if (pickupId == -1 || __instance.pickedUp)
                return false;

            // Our own private orb, so plain vanilla pickup. Nobody else knows this id.
            if (pickupManager.IsPrivateToLocal(pickupId))
                return true;

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                ulong collectorSteamId = LocalSteamIdentity.UserId.m_SteamID;
                pickupManager.TryStartFollowingAuthoritatively(pickupId, collectorSteamId, true);
                return false;
            }

            PickupReplication.Queue(new PickupBatchMessage.Entry
            {
                Kind = PickupBatchMessage.Kind.FollowRequested,
                PickupId = pickupId,
            }, pickupManager.CurrentSessionId, pickupManager.CurrentRoundId);
            return false;
        }

        // Host with LevelSync off: remember the killer while vanilla spawns the XP orbs. The host's
        // orbs stay private, a client's are sent to them by the SpawnPickup prefix. With LevelSync
        // on, orbs are shared.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(PickupManager), nameof(PickupManager.OnEnemyDied))]
        public static void PickupManager_OnEnemyDied_Prefix(DamageContainer __1, out bool __state)
        {
            __state = false;
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return;

            if (Preferences.LevelSync?.Value == true)
                return;

            ulong killerSteamId = 0;
            if (__1 != null &&
                Managers.Combat.WeaponOwnerRegistry.TryGetDamageContainerOwner(__1, out ulong ownerId))
            {
                killerSteamId = ownerId;
            }

            MatchContext.Current?.Pickups?.BeginKillSpawnWindow(killerSteamId);
            __state = MatchContext.Current?.Pickups != null;
        }

        [HarmonyFinalizer]
        [HarmonyPatch(typeof(PickupManager), nameof(PickupManager.OnEnemyDied))]
        public static void PickupManager_OnEnemyDied_Finalizer(bool __state)
        {
            if (__state)
                MatchContext.Current?.Pickups?.EndKillSpawnWindow();
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(Pickup), nameof(Pickup.ApplyPickup))]
        public static bool OnApplyPickup_Prefix(Pickup __instance)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return true;

            var pickupManager = MatchContext.Current?.Pickups;
            if (pickupManager == null)
                return true;

            if (__instance.ePickup == EPickup.Time || __instance.ePickup == EPickup.Magnet)
            {
                if (SteamNetworkManager.Mode != SteamNetworkMode.Client || pickupManager.IsApplyingGlobalPickup)
                    return true;

                int globalPickupId = pickupManager.GetPickupId(__instance);
                if (globalPickupId != -1)
                    pickupManager.ParkRemotePickupAtTarget(globalPickupId);
                return false;
            }

            int pickupId = pickupManager.GetPickupId(__instance);
            if (pickupId == -1)
            {
                int instanceId = __instance.GetInstanceID();
                long now = System.Environment.TickCount64;
                if (!NextUntrackedApplyLogTick.TryGetValue(instanceId, out long nextLogTick)
                    || now >= nextLogTick)
                {
                    NextUntrackedApplyLogTick[instanceId] = now + 5000;
                    ModLogger.Warning($"[PickupPatches] Blocking untracked pickup apply: object={instanceId}, type={__instance.ePickup}, pickedUp={__instance.pickedUp}.");
                }
                return false;
            }

            // Already collected. Pooled objects or repeated collisions can call ApplyPickup twice,
            // and counting it again inflates XP.
            if (pickupManager.IsConsumed(pickupId))
                return false;

            if (!pickupManager.IsOwnedByLocal(pickupId))
            {
                // Our copy can reach the collector before it does on their machine. Keep the record
                // until they confirm.
                pickupManager.ParkRemotePickupAtTarget(pickupId);
                return false;
            }

            // The host hasn't given this orb to anyone yet. Don't take it or despawn it, wait for
            // the host's message.
            if (SteamNetworkManager.Mode == SteamNetworkMode.Client && pickupManager.IsUnassigned(pickupId))
                return false;

            pickupManager.MarkPickupApplied(pickupId);
            return true;
        }

        // ApplyPickup releases through PickupTriggered, not DespawnPickup. The collector confirms
        // here and the host tells everyone to remove it.
        [HarmonyPostfix]
        [HarmonyPatch(typeof(PickupManager), nameof(PickupManager.PickupTriggered))]
        public static void OnPickupTriggered_Postfix(Pickup pickup)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None || !pickup)
                return;

            var pickupManager = MatchContext.Current?.Pickups;
            if (pickupManager == null)
                return;

            pickupManager.HandlePickupTriggered(pickup);
        }

        // Parked orbs are frozen by PickupSpawnManager.ParkRemotePickupAtTarget, not by patches on
        // Pickup.Update / FixedUpdate.

        [HarmonyPostfix]
        [HarmonyPatch(typeof(PickupManager), nameof(PickupManager.DespawnPickup))]
        public static void OnPickupDespawned_Postfix(Pickup pickup)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None || !pickup)
                return;

            var pickupManager = MatchContext.Current?.Pickups;
            if (pickupManager == null)
                return;

            bool broadcastToClients = SteamNetworkManager.Mode == SteamNetworkMode.Server && !pickupManager.IsProcessingNetworkDespawn;
            pickupManager.HandleLocalDespawn(pickup, broadcastToClients);
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(PickupManager), nameof(PickupManager.PickupAllXp))]
        public static bool OnPickupAllXp_Prefix()
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return true;

            var pickupManager = MatchContext.Current?.Pickups;
            if (pickupManager == null)
                return SteamNetworkManager.Mode != SteamNetworkMode.Client;

            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
            {
                // The host owns shared orbs, so a client's magnet only pulls its own private ones.
                pickupManager.MagnetLocalPrivateXp();
                return false;
            }

            pickupManager.GetAllXpPickups(XpPickupBuffer);
            if (XpPickupBuffer.Count == 0)
                return false;

            GetAlivePlayerIds(AlivePlayerIdsBuffer);
            if (AlivePlayerIdsBuffer.Count == 0)
            {
                ModLogger.Warning("[PickupPatches] No alive players for XP distribution");
                return false;
            }

            ulong hostSteamId = LocalSteamIdentity.UserId.m_SteamID;
            var random = new System.Random();
            foreach (var pickup in XpPickupBuffer)
            {
                int pickupId = pickupManager.GetPickupId(pickup);
                if (pickupId == -1)
                    continue;

                // The host's private orbs are ours, no broadcast needed. Shared orbs go to random
                // living players.
                if (pickupManager.IsPrivateToLocal(pickupId))
                {
                    pickupManager.TryStartFollowingAuthoritatively(pickupId, hostSteamId, broadcastToClients: false);
                    continue;
                }

                ulong collectorSteamId = AlivePlayerIdsBuffer[random.Next(AlivePlayerIdsBuffer.Count)];
                pickupManager.TryStartFollowingAuthoritatively(pickupId, collectorSteamId, true);
            }

            return false;
        }

        private static void GetAlivePlayerIds(List<ulong> buffer)
        {
            buffer.Clear();

            if (GameManager.Instance?.player != null && !GameManager.Instance.player.IsDead())
            {
                buffer.Add(LocalSteamIdentity.UserId.m_SteamID);
            }

            AlivePlayersBuffer.Clear();
            MatchContext.Current?.RemotePlayers.FillAlivePlayers(AlivePlayersBuffer);

            foreach (var remotePlayer in AlivePlayersBuffer)
            {
                buffer.Add(remotePlayer.SteamId);
            }
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(PickupOrb), nameof(PickupOrb.OnCollisionEnter))]
        public static bool OnPickupOrbCollision_Prefix()
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return true;

            return SteamNetworkManager.Mode == SteamNetworkMode.Server;
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(PickupOrb), nameof(PickupOrb.OnCollisionEnter))]
        public static void OnPickupOrbCollision_Postfix(PickupOrb __instance)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return;

            if (SteamNetworkManager.Mode == SteamNetworkMode.Client && __instance != null)
            {
                Object.Destroy(__instance.gameObject);
            }
        }

        public static void ProcessPendingSpawns()
        {
            MatchContext.Current?.Pickups?.ProcessPendingSpawns();
        }

        public static void ProcessPendingValueUpdates()
        {
            MatchContext.Current?.Pickups?.ProcessPendingValueUpdates();
        }

        public static void ProcessPendingFollows()
        {
            MatchContext.Current?.Pickups?.ProcessPendingFollows();
        }

        public static void ProcessPendingDespawns()
        {
            MatchContext.Current?.Pickups?.ProcessPendingDespawns();
        }
    }
}

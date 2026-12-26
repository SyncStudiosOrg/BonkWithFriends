using System;
using System.Collections.Generic;
using HarmonyLib;
using Assets.Scripts.Actors.Enemies;
using Assets.Scripts.Actors.Player;
using Assets.Scripts.Inventory__Items__Pickups.Interactables;
using Il2CppInterop.Runtime;
using Megabonk.BonkWithFriends.Managers;
using Megabonk.BonkWithFriends.Managers.Enemies;
using Megabonk.BonkWithFriends.Networking.Messages;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Networking.Steam;
using Steamworks;
using UnityEngine;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Items
{
    // Graveyard coffins, keys and crypt. Only the host's coffin spawns ghosts and reveals a key.
    // One pickup ends the fight for everyone and every player gets a key. Opening the crypt brings
    // everyone in without a key check.
    [HarmonyPatch]
    internal static class GraveyardCryptPatches
    {
        // FadeIn pushes the player away and darkens the fog everywhere, so replays only do it
        // inside the zone.
        private const float ZoneFallbackRadius = 30f;

        private static readonly HashSet<int> KeysShown = new();
        private static readonly HashSet<int> KeysTaken = new();
        private static IntPtr _localOpenedCoffin;
        private static bool _applyingRemoteKey;

        private static bool _inCrypt;
        private static Enemy _pendingGhostKing;

        internal static void ClearState()
        {
            KeysShown.Clear();
            KeysTaken.Clear();
            _localOpenedCoffin = IntPtr.Zero;
            _applyingRemoteKey = false;
            _inCrypt = false;
            _pendingGhostKing = null;
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(InteractableCrypt), nameof(InteractableCrypt.Teleport))]
        private static void Crypt_Teleport_Postfix() => _inCrypt = true;

        // Client: link the host's Ghost King to this boss room. SpawnBoss returns null here, and
        // without the link the fight never ends and the exit stays shut.
        internal static void OnClientEnemyInit(Enemy enemy)
        {
            if (!_inCrypt || enemy.enemyFlag != EEnemyFlag.StageBoss)
                return;

            var data = enemy.enemyData;
            if (data == null || data.enemyName != Actors.Enemies.EEnemy.GhostKing)
                return;

            _pendingGhostKing = enemy;
            TryBindGhostKing();
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(GraveyardBossRoom), nameof(GraveyardBossRoom.CheckSpawnBoss))]
        private static void BossRoom_CheckSpawnBoss_Postfix()
        {
            if (_pendingGhostKing is not null && SteamNetworkManager.Mode == SteamNetworkMode.Client)
                TryBindGhostKing();
        }

        private static void TryBindGhostKing()
        {
            var room = RsgController.Instance ? RsgController.Instance.roomBoss : null;
            if (!room)
                return;

            // CheckSpawnBoss sets bossEnemy to null when it fires, so do this after it.
            if (!room.hasSpawnedBoss)
                return;

            var king = _pendingGhostKing;
            _pendingGhostKing = null;
            if (!king || room.isBossDefeated)
                return;

            room.bossEnemy = king;
            room.RefreshBossArmor();
            ModLogger.Diag("[Graveyard] Bound the host's Ghost King to this client's boss room.");
        }

        // Tiles are registered by their root, not by the interactable.
        internal static bool TryGetNetworkRoot(Component component, out GameObject root, out int id)
        {
            root = null;
            id = -1;
            var objects = MatchContext.Current?.SpawnedObjects;
            if (objects == null || component == null)
                return false;

            for (var current = component.transform; current != null; current = current.parent)
            {
                if (objects.TryGetObjectId(current.gameObject, out id))
                {
                    root = current.gameObject;
                    return true;
                }
            }

            return false;
        }

        internal static void NoteLocalCoffinOpen(InteractableCoffin coffin) => _localOpenedCoffin = coffin.Pointer;

        [HarmonyPrefix]
        [HarmonyPatch(typeof(InteractableCoffin), nameof(InteractableCoffin.FadeIn))]
        private static bool Coffin_FadeIn_Prefix(InteractableCoffin __instance)
        {
            if (SteamNetworkLobbyManager.State != SteamNetworkLobbyState.Joined || __instance.Pointer == _localOpenedCoffin)
                return true;

            return IsLocalPlayerInZone(__instance);
        }

        private static bool IsLocalPlayerInZone(InteractableCoffin coffin)
        {
            var player = MyPlayer.Instance;
            if (!player)
                return false;

            var position = player.transform.position;
            var zone = coffin.zoneCollider;
            if (zone)
            {
                var colliders = zone.GetComponentsInChildren<Collider>(true);
                if (colliders.Length > 0)
                {
                    foreach (var collider in colliders)
                    {
                        var bounds = collider.bounds;
                        bounds.Expand(2f);
                        if (bounds.Contains(position))
                            return true;
                    }

                    return false;
                }
            }

            return Vector3.Distance(position, coffin.transform.position) <= ZoneFallbackRadius;
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(InteractableCoffin), nameof(InteractableCoffin.OnEnemyDied))]
        private static void Coffin_OnEnemyDied_Prefix(InteractableCoffin __instance, out bool __state)
        {
            // Runs for every coffin on every release, so check the cheap flag first.
            __state = false;
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server || !__instance.interacted)
                return;

            var key = __instance.keyPickup;
            __state = key && !key.activeSelf;
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(InteractableCoffin), nameof(InteractableCoffin.OnEnemyDied))]
        private static void Coffin_OnEnemyDied_Postfix(InteractableCoffin __instance, bool __state)
        {
            if (!__state)
                return;

            var key = __instance.keyPickup;
            if (!key || !key.activeSelf)
                return;

            if (!TryGetNetworkRoot(__instance, out _, out int id))
            {
                ModLogger.Warning("[Graveyard] Coffin key appeared on the host, but the coffin has no network id; clients cannot see it.");
                return;
            }

            if (!KeysShown.Add(id))
                return;

            SteamNetworkServer.Instance?.BroadcastMessage(new CoffinKeyReadyMessage
            {
                SessionId = EnemyMessageStamp.SessionId,
                RoundId = EnemyMessageStamp.RoundId,
                CoffinId = id
            });
            ModLogger.Diag($"[Graveyard] Host cleared coffin {id}; published its key.");
        }

        [NetworkMessageHandler(MessageType.CoffinKeyReady)]
        private static void ReceiveKeyReady(SteamNetworkMessage message)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
                return;

            var msg = message.Deserialize<CoffinKeyReadyMessage>();
            if (!EnemyMessageStamp.IsCurrent(msg.SessionId, msg.RoundId) || !KeysShown.Add(msg.CoffinId))
                return;

            var coffin = FindCoffin(msg.CoffinId);
            var key = coffin ? coffin.keyPickup : null;
            if (!key)
            {
                ModLogger.Warning($"[Graveyard] Host published coffin {msg.CoffinId}'s key, but this client has no such coffin.");
                return;
            }

            if (!KeysTaken.Contains(msg.CoffinId))
                key.SetActive(true);
            ModLogger.Diag($"[Graveyard] Showing coffin {msg.CoffinId}'s key from the host.");
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(InteractableCoffin), nameof(InteractableCoffin.OnInteracted))]
        private static void Coffin_OnInteracted_Postfix(InteractableCoffin __instance, BaseInteractable interactable, bool succeess)
        {
            if (_applyingRemoteKey || !succeess || interactable == null)
                return;
            if (SteamNetworkLobbyManager.State != SteamNetworkLobbyState.Joined)
                return;

            var key = __instance.keyPickup;
            if (!key || interactable.gameObject.Pointer != key.Pointer)
                return;

            if (!TryGetNetworkRoot(__instance, out _, out int id))
            {
                ModLogger.Warning("[Graveyard] Took a coffin key, but the coffin has no network id; teammates get no key.");
                return;
            }

            if (!KeysTaken.Add(id))
                return;

            var msg = new CoffinKeyTakenMessage
            {
                SessionId = EnemyMessageStamp.SessionId,
                RoundId = EnemyMessageStamp.RoundId,
                CoffinId = id
            };
            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
                SteamNetworkServer.Instance?.BroadcastMessage(msg);
            else if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
                SteamNetworkClient.Instance?.SendMessage(msg);
            ModLogger.Diag($"[Graveyard] Took coffin {id}'s key; sharing it.");
        }

        [NetworkMessageHandler(MessageType.CoffinKeyTaken)]
        private static void ReceiveKeyTaken(SteamNetworkMessage message)
        {
            var msg = message.Deserialize<CoffinKeyTakenMessage>();
            if (!EnemyMessageStamp.IsCurrent(msg.SessionId, msg.RoundId) || !KeysTaken.Add(msg.CoffinId))
                return;

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
                SteamNetworkServer.Instance?.BroadcastMessageExcept(msg, message.SteamUserId);

            var coffin = FindCoffin(msg.CoffinId);
            if (!coffin)
            {
                ModLogger.Warning($"[Graveyard] A teammate took coffin {msg.CoffinId}'s key, but this machine has no such coffin.");
                return;
            }

            TakeKeyForTeammate(coffin, msg.CoffinId);
        }

        private static void TakeKeyForTeammate(InteractableCoffin coffin, int id)
        {
            var key = coffin.keyPickup;
            var pickup = key ? key.GetComponent<BaseInteractable>() : null;

            _applyingRemoteKey = true;
            try
            {
                if (pickup)
                {
                    coffin.OnInteracted(pickup, true);
                    pickup.Interact();
                }
                else
                {
                    if (coffin.zone) coffin.zone.SetActive(false);
                    InteractableCoffin.hasActiveFight = false;
                    if (key) key.SetActive(false);
                    ModLogger.Warning($"[Graveyard] Coffin {id}'s key has no interactable; ended the fight but could not grant the key.");
                }
            }
            catch (Exception ex)
            {
                ModLogger.Error($"[Graveyard] Failed to take coffin {id}'s key for a teammate.", ex);
            }
            finally
            {
                _applyingRemoteKey = false;
            }

            ModLogger.Diag($"[Graveyard] Teammate took coffin {id}'s key; took one for this player too.");
        }

        private static InteractableCoffin FindCoffin(int id)
        {
            var go = MatchContext.Current?.SpawnedObjects.GetObject(id);
            return go ? go.GetComponentInChildren<InteractableCoffin>(true) : null;
        }

        // Vanilla's crypt entry without the key check.
        internal static void EnterCryptForTeammate(InteractableCrypt crypt)
        {
            if (crypt.isDone)
                return;

            crypt.isDone = true;

            var player = MyPlayer.Instance;
            if (player)
                player.isTeleporting = true;

            var transition = TransitionUI.Instance;
            if (transition)
            {
                transition.StartTransition(
                    DelegateSupport.ConvertDelegate<Il2CppSystem.Action>(new Action(crypt.Teleport)), 0.25f, 0f);
            }
            else
            {
                crypt.Teleport();
            }

            AudioManager.Instance?.PlayDungeonDoorEnter();
            ModLogger.Diag("[Graveyard] A teammate opened the crypt; entering with them.");
        }
    }
}

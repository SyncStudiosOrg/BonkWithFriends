using Megabonk.BonkWithFriends.Steam;
using System.Collections.Generic;
using Assets.Scripts.Inventory__Items__Pickups.Chests;
using Assets.Scripts.Inventory__Items__Pickups.Interactables;
using Assets.Scripts.Inventory__Items__Pickups.Items;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Networking.Steam;
using Steamworks;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Megabonk.BonkWithFriends.Managers.World
{
    public partial class SpawnedObjectManager
    {
        internal void HandleObjectUsed(InteractableUsedMessage msg)
        {
            var go = GetObject(msg.ObjectId);
            if (!go)
            {
                ModLogger.Warning($"[SpawnedObjectManager] Object {msg.ObjectId} not found for use event");
                return;
            }

            ModLogger.Msg($"[SpawnedObjectManager] Player {msg.PlayerSteamId} used object {msg.ObjectId} ({go.name})");

            // Read this first. Chests get destroyed, and the name comes from the live object.
            var counter = TakeUseCount(go, msg);

            _sharedChest = null;
            using (SuppressNetworkMessages())
            {
                if (HandleLootOrShrine(go, msg.ObjectId, msg.PlayerSteamId) ||
                    HandleBossOrPortal(go, msg.ObjectId, msg.PlayerSteamId) ||
                    HandleWorldInteractable(go, msg.ObjectId))
                {
                    CountRemoteUseIfMissed(msg.ObjectId, counter);
                }
                else
                {
                    ModLogger.Msg($"[SpawnedObjectManager] Object {msg.ObjectId} used (no special handling)");
                }
            }

            // Do this after the replay scope, because our reward window has to send its own pause.
            OpenSharedChest();
        }

        // A teammate's chest that also rewards us. Opened after the replay.
        private InteractableChest _sharedChest;

        private static bool ShouldShareChest(ulong openerSteamId)
        {
            if (!ChestSharing.Enabled || openerSteamId == LocalSteamIdentity.UserId.m_SteamID)
                return false;
            // Dead players get nothing, the reward window can't open for them.
            return MatchContext.Current?.LocalPlayer?.LocalPlayerState.IsDead != true;
        }

        private void OpenSharedChest()
        {
            var chest = _sharedChest;
            _sharedChest = null;
            // Object.Destroy waits until the end of the frame, so the chest still works.
            if (!chest)
                return;

            try
            {
                // The game's own "open this chest". Shows the reward window, or gives the item
                // right away if chest animations are off. It's free because paying depends on the
                // chest's `opening` flag, which isn't set here.
                chest.OpenChestImplementation();
            }
            catch (System.Exception ex)
            {
                ModLogger.Error("[SharedChest] Could not open a teammate's chest for this player.", ex);
            }
        }

        private readonly HashSet<int> _countedRemoteUseIds = new();

        private readonly struct UseCount
        {
            internal readonly BaseInteractable Interactable;
            internal readonly string Name;
            internal readonly int Used;

            internal UseCount(BaseInteractable interactable, string name, int used)
            {
                Interactable = interactable;
                Name = name;
                Used = used;
            }
        }

        // Run counters only go up through DetectInteractables (IDA), and replays call Interact
        // directly.
        private UseCount TakeUseCount(GameObject go, InteractableUsedMessage msg)
        {
            try
            {
                // Vanilla already counted our own use. The host can send boss spawner uses back to
                // us.
                if (msg.PlayerSteamId == LocalSteamIdentity.UserId.m_SteamID ||
                    _countedRemoteUseIds.Contains(msg.ObjectId))
                    return default;

                var interactable = go.GetComponent<BaseInteractable>();
                if (!interactable)
                    interactable = go.GetComponentInChildren<BaseInteractable>();
                if (!interactable)
                    return default;

                var name = interactable.GetDebugName();
                return TryReadUsed(name, out int used) ? new UseCount(interactable, name, used) : default;
            }
            catch (System.Exception ex)
            {
                ModLogger.Warning("[SpawnedObjectManager] Could not read the run counter before a replayed use.", ex);
                return default;
            }
        }

        private void CountRemoteUseIfMissed(int objectId, UseCount before)
        {
            if (before.Name == null || !TryReadUsed(before.Name, out int after))
                return;

            _countedRemoteUseIds.Add(objectId);
            if (after != before.Used)
                return;

            try
            {
                InteractablesStatus.OnInteractableUse(before.Interactable, true);
            }
            catch (System.Exception ex)
            {
                ModLogger.Warning($"[SpawnedObjectManager] Could not count replayed use of '{before.Name}'.", ex);
            }
        }

        private static bool TryReadUsed(string debugName, out int used)
        {
            used = 0;
            var byName = InteractablesStatus.interactablesByName;
            if (string.IsNullOrEmpty(debugName) || byName == null ||
                !byName.TryGetValue(debugName, out var container) || container == null)
                return false;

            used = container.numUsed;
            return true;
        }

        private bool HandleLootOrShrine(GameObject go, int objectId, ulong playerSteamId)
        {
            var chest = go.GetComponent<InteractableChest>();
            if (chest)
            {
                // We're opening this chest too. Let our own purchase finish, it pays and removes
                // the chest.
                if (chest.opening)
                {
                    ModLogger.Msg($"[SpawnedObjectManager] Chest {objectId} is already being opened here; keeping the local purchase");
                    return true;
                }

                if (ShouldShareChest(playerSteamId))
                    _sharedChest = chest;
                UnregisterObject(objectId);
                Object.Destroy(go);
                ModLogger.Msg($"[SpawnedObjectManager] Destroyed chest {objectId}");
                return true;
            }

            var shrineCursed = go.GetComponent<InteractableShrineCursed>();
            if (shrineCursed != null) { shrineCursed.Interact(); return true; }
            var shrineGreed = go.GetComponent<InteractableShrineGreed>();
            if (shrineGreed != null) { shrineGreed.Interact(); return true; }
            var shrineChallenge = go.GetComponent<InteractableShrineChallenge>();
            if (shrineChallenge != null) { shrineChallenge.Interact(); return true; }
            var shrineMagnet = go.GetComponent<InteractableShrineMagnet>();
            if (shrineMagnet != null) { shrineMagnet.Interact(); return true; }
            return false;
        }

        private bool HandleBossOrPortal(GameObject go, int objectId, ulong playerSteamId)
        {
            if (go.GetComponent<InteractablePortal>() != null)
            {
                ModLogger.Warning($"[SpawnedObjectManager] Ignored portal {objectId} in generic interaction path");
                return true;
            }
            if (go.GetComponent<InteractablePortalFinal>() != null)
            {
                ModLogger.Warning($"[SpawnedObjectManager] Ignored final portal {objectId} in generic interaction path");
                return true;
            }

            var bossSpawner = go.GetComponentInChildren<InteractableBossSpawner>(true);
            if (bossSpawner != null)
            {
                // Interact can run twice and would spawn two bosses.
                if (bossSpawner.bossEnemies != null ||
                    _activatedBossPortalIds.Contains(BossPortalId(objectId)))
                    ModLogger.Msg($"[SpawnedObjectManager] Boss spawner {objectId} already activated — ignoring duplicate use");
                else if (!BossRally.BossRallyManager.TryDeferActivation(bossSpawner, playerSteamId))
                    bossSpawner.Interact();
                return true;
            }

            if (go.GetComponentInChildren<InteractableBossSpawnerFinal>() != null)
            {
                ModLogger.Warning($"[SpawnedObjectManager] Ignored final boss spawner {objectId} in generic interaction path");
                return true;
            }

            var characterFight = go.GetComponentInChildren<InteractableCharacterFight>();
            if (characterFight == null) return false;

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                // The host does the real spawn, clients skip it.
                characterFight.Interact();
            }
            else
            {
                characterFight.chargeFx.SetActive(true);
                go.SetActive(false);
            }
            return true;
        }

        private bool HandleWorldInteractable(GameObject go, int objectId)
        {
            var tumbleWeed = go.GetComponent<InteractableTumbleWeed>();
            if (tumbleWeed != null) { tumbleWeed.Interact(); return true; }
            var pot = go.GetComponent<InteractablePot>();
            if (pot != null) { pot.Interact(); return true; }
            var boombox = go.GetComponentInChildren<InteractableBoombox>();
            if (boombox != null) { boombox.Interact(); return true; }

            var desertGrave = go.GetComponentInChildren<InteractableDesertGrave>();
            if (desertGrave != null)
            {
                desertGrave.Interact();
                go.SetActive(false);
                return true;
            }
            var skeletonStatue = go.GetComponentInChildren<InteractableSkeletonKingStatue>();
            if (skeletonStatue != null)
            {
                skeletonStatue.Interact();
                go.SetActive(false);
                return true;
            }

            var cryptLeave = go.GetComponentInChildren<InteractableCryptLeave>();
            if (cryptLeave != null) { cryptLeave.Interact(); return true; }
            var coffin = go.GetComponentInChildren<InteractableCoffin>();
            if (coffin != null) { coffin.Interact(); return true; }
            var crypt = go.GetComponentInChildren<InteractableCrypt>();
            if (crypt != null)
            {
                // Interact would check our own keys.
                HarmonyPatches.Items.GraveyardCryptPatches.EnterCryptForTeammate(crypt);
                return true;
            }

            if (go.GetComponentInChildren<InteractableGhostBossLeave>() != null)
            {
                ModLogger.Warning($"[SpawnedObjectManager] Ignored ghost boss portal {objectId} in generic interaction path");
                return true;
            }

            var gift = go.GetComponentInChildren<InteractableGift>();
            if (gift != null) { gift.Interact(); return true; }
            var gravestone = go.GetComponentInChildren<InteractableGravestone>();
            if (gravestone != null) { gravestone.Interact(); return true; }

            var egg = go.GetComponentInChildren<InteractableEgg>();
            if (egg == null) return false;

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                // The host spawns the frogs, clients get them through enemy sync.
                egg.Interact();
            }
            else
            {
                egg.done = true;
                if (egg.breakFx != null)
                    egg.breakFx.SetActive(true);
                go.SetActive(false);
            }
            return true;
        }
    }
}

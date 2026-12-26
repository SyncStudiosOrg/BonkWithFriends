using Megabonk.BonkWithFriends.Steam;
using HarmonyLib;

using Assets.Scripts.Inventory__Items__Pickups.Chests;
using Assets.Scripts.Inventory__Items__Pickups.Interactables;
using Assets.Scripts.Inventory__Items__Pickups.Items;
using Megabonk.BonkWithFriends.Managers.World;
using Megabonk.BonkWithFriends.Networking.Steam;
using Steamworks;
using UnityEngine;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Items
{
    [HarmonyPatch(typeof(DetectInteractables))]
    public static class DetectInteractablesPatches
    {
        [HarmonyPrefix]
        [HarmonyPatch(nameof(DetectInteractables.TryInteract))]
        private static bool TryInteract_Prefix(DetectInteractables __instance)
        {
            if (SteamNetworkLobbyManager.State != SteamNetworkLobbyState.Joined)
                return true;

            var interactable = __instance.currentInteractable;
            if (!interactable) return true;

            if (Managers.MatchContext.Current?.SpawnedObjects.CanSendNetworkMessages != true)
            {
                // Clients never spawn the boss themselves.
                return SteamNetworkManager.Mode != SteamNetworkMode.Client
                       || interactable.TryCast<InteractableBossSpawner>() == null;
            }

            var portal = interactable.TryCast<InteractablePortal>();
            if (portal)
            {
                if (!portal.done)
                    RequestPortalUse(portal.gameObject);
                return false;
            }

            var finalPortal = interactable.TryCast<InteractablePortalFinal>();
            if (finalPortal)
            {
                if (!finalPortal.done)
                    RequestPortalUse(finalPortal.gameObject);
                return false;
            }

            var ghostBossLeave = interactable.TryCast<InteractableGhostBossLeave>();
            if (ghostBossLeave)
            {
                if (!ghostBossLeave.hasInteracted)
                    RequestPortalUse(ghostBossLeave.gameObject);
                return false;
            }

            var finalBossSpawner = interactable.TryCast<InteractableBossSpawnerFinal>();
            if (finalBossSpawner)
            {
                if (!finalBossSpawner.done)
                    RequestPortalUse(finalBossSpawner.gameObject);
                return false;
            }

            var bossSpawner = interactable.TryCast<InteractableBossSpawner>();
            if (bossSpawner != null)
            {
                if (bossSpawner.bossEnemies != null)
                {
                    ModLogger.Msg("[DetectInteractables] Boss spawner already activated — suppressing duplicate interact");
                    return false;
                }

                // Send the registered root. Only the host runs SpawnStageBoss.
                var objects = Managers.MatchContext.Current?.SpawnedObjects;
                for (Transform current = bossSpawner.transform; current != null; current = current.parent)
                {
                    if (objects?.TryGetObjectId(current.gameObject, out _) != true)
                        continue;

                    if (!bossSpawner.CanInteract())
                        return false;
                    if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
                    {
                        BroadcastInteraction(current.gameObject);
                        return false;
                    }
                    // Boss rally: if a teammate is far away the spawn waits, and the manager calls
                    // Interact after the countdown. A_Interacted is skipped here, same as when a
                    // client asks for it.
                    if (Managers.BossRally.BossRallyManager.TryDeferActivation(
                            bossSpawner, LocalSteamIdentity.UserId.m_SteamID))
                        return false;
                    // The host only sends this once Interact really spawned a boss.
                    return true;
                }

                ModLogger.Warning("[DetectInteractables] Boss spawner has no network ID; interaction cannot be relayed");
                return SteamNetworkManager.Mode == SteamNetworkMode.Server;
            }

            // Coffins sit below their tile's registered root, so the normal check misses them.
            var coffin = interactable.TryCast<InteractableCoffin>();
            if (coffin)
            {
                if (!coffin.CanInteract())
                    return true;
                if (GraveyardCryptPatches.TryGetNetworkRoot(coffin, out var coffinRoot, out _))
                    BroadcastInteraction(coffinRoot);
                else
                    ModLogger.Warning("[DetectInteractables] Coffin has no network ID; interaction cannot be relayed");
                GraveyardCryptPatches.NoteLocalCoffinOpen(coffin);
                return true;
            }

            // Only send a use that opened it. Receivers skip their own key check.
            var crypt = interactable.TryCast<InteractableCrypt>();
            if (crypt)
            {
                if (crypt.isDone || !crypt.IsOpen())
                    return true;
                if (GraveyardCryptPatches.TryGetNetworkRoot(crypt, out var cryptRoot, out _))
                    BroadcastInteraction(cryptRoot);
                else
                    ModLogger.Warning("[DetectInteractables] Crypt has no network ID; teammates will not follow");
                return true;
            }

            var interactableGO = interactable.gameObject;

            if (!ShouldSynchronizeInteraction(interactable, interactableGO))
                return true;

            BroadcastInteraction(interactableGO);

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
                return true;

            return ShouldClientSimulateLocally(interactable);
        }

        private static void RequestPortalUse(UnityEngine.GameObject portalGo)
        {
            ulong playerSteamId = LocalSteamIdentity.UserId.m_SteamID;
            if (Managers.MatchContext.Current?.SpawnedObjects.RequestPortalUse(portalGo, playerSteamId) != true)
                ModLogger.Warning($"[DetectInteractables] Ignored unregistered portal {portalGo.name}");
        }


        private static bool ShouldClientSimulateLocally(BaseInteractable interactable)
        {
            var challengeShrine = interactable.GetComponentInChildren<InteractableShrineChallenge>();
            if (challengeShrine != null)
            {
                // The host relays to everyone but us, so mark it used here. ShrineChallengePatches
                // handles the missing enemies set.
                challengeShrine.done = true;
                challengeShrine.fx.SetActive(true);
                if (challengeShrine.alertIcon != null)
                    GameObject.Destroy(challengeShrine.alertIcon);
                return false;
            }

            var egg = interactable.GetComponentInChildren<InteractableEgg>();
            if (egg != null)
            {
                egg.done = true;
                if (egg.breakFx != null)
                    egg.breakFx.SetActive(true);
                interactable.gameObject.SetActive(false);
                return false;
            }

            return true;
        }

        private static bool ShouldSynchronizeInteraction(BaseInteractable interactable, UnityEngine.GameObject go)
        {
            if (Managers.MatchContext.Current?.SpawnedObjects.TryGetObjectId(go, out _) != true)
                return false;

            var chest = interactable.TryCast<InteractableChest>();
            if (chest)
            {
                if (!chest.CanAfford())
                {
                    ModLogger.Msg("[DetectInteractables] Player cannot afford chest, not synchronizing");
                    return false;
                }
                return true;
            }

            if (!interactable.CanInteract())
                return false;

            return true;
        }

        private static void BroadcastInteraction(UnityEngine.GameObject interactableGO)
        {
            ulong playerSteamId = LocalSteamIdentity.UserId.m_SteamID;

            Managers.MatchContext.Current?.SpawnedObjects.BroadcastObjectUsed(interactableGO, playerSteamId);

            ModLogger.Msg($"[DetectInteractablesPatches] Broadcasting interaction for {interactableGO.name}");
        }
    }
}

using Megabonk.BonkWithFriends.Steam;
using HarmonyLib;

using Megabonk.BonkWithFriends.Networking.Steam;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Items;

[HarmonyPatch]
internal static class BossPortalAuthorityPatches
{
    private static int _authoritativeApplyDepth;

    internal static bool Execute(InteractablePortal portal)
    {
        _authoritativeApplyDepth++;
        try
        {
            return portal.Interact();
        }
        finally
        {
            _authoritativeApplyDepth--;
        }
    }

    internal static bool Execute(InteractablePortalFinal portal)
    {
        _authoritativeApplyDepth++;
        try
        {
            return portal.Interact();
        }
        finally
        {
            _authoritativeApplyDepth--;
        }
    }

    internal static bool Execute(InteractableGhostBossLeave portal)
    {
        _authoritativeApplyDepth++;
        try
        {
            return portal.Interact();
        }
        finally
        {
            _authoritativeApplyDepth--;
        }
    }

    internal static bool Execute(InteractableBossSpawnerFinal portal)
    {
        _authoritativeApplyDepth++;
        try
        {
            return portal.Interact();
        }
        finally
        {
            _authoritativeApplyDepth--;
        }
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(InteractablePortal), nameof(InteractablePortal.Interact))]
    private static bool InteractablePortal_Interact_Prefix(ref bool __result) =>
        AllowAuthoritativeInteraction(ref __result);

    [HarmonyPrefix]
    [HarmonyPatch(typeof(InteractablePortalFinal), nameof(InteractablePortalFinal.Interact))]
    private static bool InteractablePortalFinal_Interact_Prefix(InteractablePortalFinal __instance, ref bool __result)
    {
        if (!AllowAuthoritativeInteraction(ref __result))
            return false;
        if (!Managers.EndlessRun.Active)
            return true;

        // Vanilla ends the run here. Endless goes on to the next map.
        __result = !__instance.done;
        if (__result)
        {
            __instance.done = true;
            Managers.EndlessRun.LeaveFinalStage();
        }
        return false;
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(InteractableGhostBossLeave), nameof(InteractableGhostBossLeave.Interact))]
    private static bool InteractableGhostBossLeave_Interact_Prefix(ref bool __result) =>
        AllowAuthoritativeInteraction(ref __result);

    [HarmonyPrefix]
    [HarmonyPatch(typeof(InteractableBossSpawnerFinal), nameof(InteractableBossSpawnerFinal.Interact))]
    private static bool InteractableBossSpawnerFinal_Interact_Prefix(ref bool __result) =>
        AllowAuthoritativeInteraction(ref __result);

    private static bool AllowAuthoritativeInteraction(ref bool result)
    {
        if (SteamNetworkManager.Mode == SteamNetworkMode.None || _authoritativeApplyDepth > 0)
            return true;

        result = false;
        return false;
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(InteractableBossSpawner), nameof(InteractableBossSpawner.Interact))]
    private static void InteractableBossSpawner_Interact_Postfix(
        InteractableBossSpawner __instance, bool __result)
    {
        if (SteamNetworkManager.Mode != SteamNetworkMode.Server || !__result)
            return;

        if (!HasSpawnedBoss(__instance))
        {
            ModLogger.Warning("[BossSpawner] Interaction completed without a spawned boss");
            return;
        }

        var objects = Managers.MatchContext.Current?.SpawnedObjects;
        objects?.MarkBossSpawnerActivated(__instance);
        if (objects?.CanSendNetworkMessages != true)
            return;

        for (var current = __instance.transform; current != null; current = current.parent)
        {
            if (objects.TryGetObjectId(current.gameObject, out _))
            {
                objects.BroadcastObjectUsed(current.gameObject, LocalSteamIdentity.UserId.m_SteamID);
                return;
            }
        }
    }

    internal static bool HasSpawnedBoss(InteractableBossSpawner spawner)
    {
        var enemies = spawner?.bossEnemies;
        if (enemies == null)
            return false;
        for (int i = 0; i < enemies.Count; i++)
            if (enemies[i]) return true;
        return false;
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(InteractableBossSpawner), nameof(InteractableBossSpawner.OnEnemyReleasedFromPool))]
    private static void InteractableBossSpawner_OnEnemyReleasedFromPool_Postfix(
        InteractableBossSpawner __instance)
    {
        if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            Managers.MatchContext.Current?.SpawnedObjects.PublishUnlockedBossPortal(__instance);
        else if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
            Managers.MatchContext.Current?.SpawnedObjects.ApplyClientBossPortalVisibility(__instance);
    }
}

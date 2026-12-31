using Assets.Scripts.Managers;
using HarmonyLib;
using Megabonk.BonkWithFriends.Managers;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Game;

[HarmonyPatch]
internal static class EndlessRunPatches
{
    // The game resets the run's timer, stats and difficulty on a first stage.
    [HarmonyPostfix]
    [HarmonyPatch(typeof(MapController), nameof(MapController.IsFirstStage))]
    private static void IsFirstStage_Postfix(ref bool __result)
    {
        if (__result && EndlessRun.IsPastFirstMap)
            __result = false;
    }

    // Normally the picked tier decides how many stages there are. The last stage has the final boss
    // instead of a portal.
    [HarmonyPostfix]
    [HarmonyPatch(typeof(InteractableBossSpawner), nameof(InteractableBossSpawner.CanSpawnPortal))]
    private static void CanSpawnPortal_Postfix(ref bool __result)
    {
        if (!__result && EndlessRun.Active && !MapController.isFinalBossStage && !MapController.IsLastStage())
            __result = true;
    }
}

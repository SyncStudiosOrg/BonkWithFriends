using HarmonyLib;
using Assets.Scripts.Inventory__Items__Pickups.Items.ItemImplementations;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Items
{
    // Skip the original when success is false. It does nothing in that case anyway (IDA, game
    // 1.0.69), and calling it through a Harmony patch crashes the game. It starts with test r8b,
    // r8b; jz ret, and that jump probably breaks when the detour moves it.
    //
    // Solo needs this too. A shady guy's Interact always returns false, and so does a chest you
    // can't afford.
    [HarmonyPatch(typeof(ItemGhost))]
    internal static class ItemGhostPatches
    {
        [HarmonyPrefix]
        [HarmonyPatch(nameof(ItemGhost.OnInteracted))]
        private static bool OnInteracted_Prefix(bool success) => success;
    }
}

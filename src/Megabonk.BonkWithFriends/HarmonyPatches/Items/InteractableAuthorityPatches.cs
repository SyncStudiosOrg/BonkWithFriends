using HarmonyLib;
using Megabonk.BonkWithFriends.Networking.Steam;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Items
{
    [HarmonyPatch]
    internal static class InteractableAuthorityPatches
    {
        // Hide the grave right away on the client. Other machines do it when HandleObjectUsed
        // replays the interaction.
        [HarmonyPostfix]
        [HarmonyPatch(typeof(InteractableDesertGrave), nameof(InteractableDesertGrave.Interact))]
        private static void DesertGrave_Interact_Postfix(InteractableDesertGrave __instance)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
                return;

            __instance.gameObject.SetActive(false);
        }

        // Same as the desert grave.
        [HarmonyPostfix]
        [HarmonyPatch(typeof(InteractableSkeletonKingStatue), nameof(InteractableSkeletonKingStatue.Interact))]
        private static void SkeletonKingStatue_Interact_Postfix(InteractableSkeletonKingStatue __instance)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
                return;

            __instance.gameObject.SetActive(false);
        }

        // Clients skip this. SpawnBoss returns null on a client and SpawnEnemy would crash on it.
        // The host spawns the boss from HandleObjectUsed and it syncs normally.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(InteractableCharacterFight), nameof(InteractableCharacterFight.SpawnEnemy))]
        private static bool CharacterFight_SpawnEnemy_Prefix(InteractableCharacterFight __instance)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
                return true;

            __instance.gameObject.SetActive(false);
            return false;
        }
    }
}

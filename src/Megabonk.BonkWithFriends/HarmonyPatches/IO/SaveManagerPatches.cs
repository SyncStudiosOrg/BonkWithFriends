using HarmonyLib;
using Megabonk.BonkWithFriends.Networking.Steam;

namespace Megabonk.BonkWithFriends.HarmonyPatches.IO
{
    [HarmonyPatch(typeof(SaveManager))]
    internal static class SaveManagerPatches
    {
        private static bool AllowSave()
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return true;

            ModLogger.Msg("[SaveManagerPatches] Blocked save during netplay session");
            return false;
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(SaveManager.SaveStats))]
        private static bool SaveStats_Prefix() => AllowSave();

        [HarmonyPrefix]
        [HarmonyPatch(nameof(SaveManager.SaveProgression))]
        private static bool SaveProgression_Prefix() => AllowSave();

        [HarmonyPrefix]
        [HarmonyPatch(nameof(SaveManager.SaveConfig))]
        private static bool SaveConfig_Prefix() => AllowSave();

        [HarmonyPrefix]
        [HarmonyPatch(nameof(SaveManager.SaveTemp))]
        private static bool SaveTemp_Prefix() => AllowSave();
    }
}

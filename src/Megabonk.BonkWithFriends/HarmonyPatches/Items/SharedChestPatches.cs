using Megabonk.BonkWithFriends.Managers;
using Megabonk.BonkWithFriends.Networking.Steam;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Items
{
    // Makes bought chests more expensive with more players. Installed by ModeGatedPatches in
    // multiplayer.
    //
    // The game inlines InteractableChest.GetPrice (IDA, 1.0.69), so we scale
    // MoneyUtility.GetChestPrice instead. Microwaves, greed shrines and pots use that too, so only
    // while one of the chest methods below is running.
    internal static class SharedChestPatches
    {
        private static int _chestPriceDepth;

        internal static void ChestPriceScope_Prefix() => _chestPriceDepth++;

        internal static void ChestPriceScope_Finalizer()
        {
            if (_chestPriceDepth > 0)
                _chestPriceDepth--;
        }

        internal static void GetChestPrice_Postfix(ref int __result)
        {
            if (_chestPriceDepth <= 0 || SteamNetworkManager.Mode == SteamNetworkMode.None)
                return;

            __result = ChestSharing.ScalePrice(__result, GameBalance.PlayerCount);
        }
    }
}

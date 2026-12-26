using System;

namespace Megabonk.BonkWithFriends.Managers
{
    // Shared chests: when one player opens a chest, every other living player gets its reward for
    // free. Bought chests cost more with more players.
    //
    // The host's settings are locked when the match starts and sent in GameStartedMessage, so
    // everyone uses the same prices. No need to clear them, every match start overwrites both.
    internal static class ChestSharing
    {
        internal const float DefaultPricePerExtraPlayer = 0.25f;
        internal const float MaxPricePerExtraPlayer = 10f;

        internal static bool Enabled { get; private set; }

        internal static float PricePerExtraPlayer { get; private set; }

        internal static void Configure(bool enabled, float pricePerExtraPlayer)
        {
            Enabled = enabled;
            PricePerExtraPlayer = SanitizePrice(pricePerExtraPlayer);
        }

        internal static float SanitizePrice(float pricePerExtraPlayer) =>
            float.IsFinite(pricePerExtraPlayer)
                ? Math.Clamp(pricePerExtraPlayer, 0f, MaxPricePerExtraPlayer)
                : DefaultPricePerExtraPlayer;

        internal static int ScalePrice(int price, int playerCount) =>
            ScalePrice(price, playerCount, Enabled, PricePerExtraPlayer);

        internal static int ScalePrice(int price, int playerCount, bool enabled, float pricePerExtraPlayer)
        {
            if (!enabled || price <= 0 || playerCount <= 1 || !(pricePerExtraPlayer > 0f))
                return price;

            double scaled = Math.Round(price * (1.0 + (double)pricePerExtraPlayer * (playerCount - 1)));
            return scaled >= int.MaxValue ? int.MaxValue : (int)scaled;
        }
    }
}

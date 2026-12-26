using System;
using Steamworks;

namespace Megabonk.BonkWithFriends.Networking.Steam;

// Steam sends at most 256 KB/s per connection and buffers 512 KB by default. A late swarm goes over
// that, and then the connection stalls.
internal static class SteamNetworkTuning
{
    internal const double ReceiveBudgetMs = 2d;
    internal const double CatchUpReceiveBudgetMs = 6d;

    private const int SendRate = 1024 * 1024;
    private const int SendBuffer = 4 * 1024 * 1024;
    // If the receiver's buffer is full, Steam drops messages and the sender has to repeat them.
    private const int ReceiveBuffer = 8 * 1024 * 1024;
    private const int ReceiveMessages = 16384;

    // Only affects connections opened afterwards.
    internal static void Apply()
    {
        // Max first, so min is never above it.
        Set(ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_SendRateMax, SendRate);
        Set(ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_SendRateMin, SendRate);
        Set(ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_SendBufferSize, SendBuffer);
        Set(ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_RecvBufferSize, ReceiveBuffer);
        Set(ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_RecvBufferMessages, ReceiveMessages);
    }

    private static unsafe void Set(ESteamNetworkingConfigValue option, int value)
    {
        try
        {
            if (!SteamNetworkingUtils.SetConfigValue(option,
                    ESteamNetworkingConfigScope.k_ESteamNetworkingConfig_Global, IntPtr.Zero,
                    ESteamNetworkingConfigDataType.k_ESteamNetworkingConfig_Int32, (IntPtr)(&value)))
                ModLogger.Warning($"[SteamNetworkTuning] Steam rejected {option}={value}, keeping its default");
        }
        catch (Exception ex)
        {
            ModLogger.Error($"[SteamNetworkTuning] Could not set {option}", ex);
        }
    }
}

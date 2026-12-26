using Steamworks;

namespace Megabonk.BonkWithFriends.Networking.Steam;

internal static class SteamNetworkPing {
    private static SteamNetConnectionRealTimeLaneStatus_t _unusedLane;

    internal static bool TryGet(HSteamNetConnection connection, out int ping) {
        ping = 0;
        try {
            var status = default(SteamNetConnectionRealTimeStatus_t);
            if (SteamNetworkingSockets.GetConnectionRealTimeStatus(connection, ref status, 0, ref _unusedLane) != EResult.k_EResultOK)
                return false;
            ping = status.m_nPing;
            return ping >= 0;
        } catch {
            return false;
        }
    }
}

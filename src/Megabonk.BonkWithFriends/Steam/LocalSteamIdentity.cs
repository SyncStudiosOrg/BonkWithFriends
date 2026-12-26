using Steamworks;

namespace Megabonk.BonkWithFriends.Steam;

internal static class LocalSteamIdentity
{
    private static CSteamID _userId;

    internal static CSteamID UserId
    {
        get
        {
            // Don't cache it if Steam wasn't ready yet.
            if (_userId.m_SteamID == 0)
                _userId = SteamUser.GetSteamID();
            return _userId;
        }
    }
}

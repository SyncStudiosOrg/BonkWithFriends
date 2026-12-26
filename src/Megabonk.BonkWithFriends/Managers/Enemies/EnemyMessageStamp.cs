using Megabonk.BonkWithFriends.Networking.Steam;

namespace Megabonk.BonkWithFriends.Managers.Enemies;

internal static class EnemyMessageStamp
{
    internal static ulong SessionId => SteamNetworkManager.Mode == SteamNetworkMode.Server
        ? MatchContext.Current?.SpawnSync?.CurrentSessionId ?? 0
        : MatchContext.Current?.SpawnSync?.ServerSessionId ?? 0;

    internal static int RoundId => SteamNetworkManager.Mode == SteamNetworkMode.Server
        ? MatchContext.Current?.SpawnSync?.CurrentRoundId ?? 0
        : MatchContext.Current?.SpawnSync?.ServerRoundId ?? 0;

    internal static bool IsCurrent(ulong sessionId, int roundId) =>
        sessionId != 0 && roundId > 0 && sessionId == SessionId && roundId == RoundId;
}

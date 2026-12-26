using Megabonk.BonkWithFriends.Steam;
using Steamworks;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Megabonk.BonkWithFriends.Steam;

internal static class SteamPersonaNameCache {
    private const int DefaultPersonaNameCacheSize = 16;

    private static ConcurrentDictionary<CSteamID, string> _steamPersonaNames = new ConcurrentDictionary<CSteamID, string>();
    private static CSteamID _currentSteamId;

    internal static void Setup() {
        _currentSteamId = LocalSteamIdentity.UserId;

        SubscribeToCallbacksAndCallResults();
    }

    private static void SubscribeToCallbacksAndCallResults() {
        SteamFriendsImpl.OnPersonaStateChangeName += OnChangeName;
        SteamFriendsImpl.OnPersonaStateChangeNameFirstSet += OnChangeName;
        SteamFriendsImpl.OnPersonaStateChangeNickname += OnChangeName;
    }

    private static void OnChangeName(CSteamID steamUserId) {
        if (steamUserId == CSteamID.Nil)
            return;

        string personaName = null;
        if (_currentSteamId == steamUserId)
            personaName = SteamFriends.GetPersonaName();
        else
            personaName = SteamFriends.GetFriendPersonaName(steamUserId);

        if (string.IsNullOrEmpty(personaName))
            return;

        CachePersonaName(steamUserId, personaName);
    }

    // Returns the cached name, or null and asks Steam for it.
    internal static string GetOrRequestName(CSteamID steamUserId) {
        string personaName = null;
        if (!_steamPersonaNames.TryGetValue(steamUserId, out personaName)) {
            if (steamUserId == _currentSteamId)
                personaName = SteamFriends.GetPersonaName();
            else
                personaName = SteamFriends.GetFriendPersonaName(steamUserId);

            if (!string.IsNullOrEmpty(personaName))
                CachePersonaName(steamUserId, personaName);
            else
                RequestPersonaName(steamUserId);
        }
        return personaName;
    }

    private static void CachePersonaName(CSteamID steamUserId, string personaName) {
        _steamPersonaNames[steamUserId] = personaName;
    }

    private static void RequestPersonaName(CSteamID steamUserId) {
        if (steamUserId == _currentSteamId)
            return;

        if (!SteamFriends.RequestUserInformation(steamUserId, true))
            ModLogger.Error("Failed to get to get friend persona name, but user information is already available..");
    }

    internal static void Reset() {
        UnsubscribeFromCallbacksAndCallResults();

        _currentSteamId = CSteamID.Nil;
        _steamPersonaNames.Clear();
    }

    private static void UnsubscribeFromCallbacksAndCallResults() {
        SteamFriendsImpl.OnPersonaStateChangeName -= OnChangeName;
        SteamFriendsImpl.OnPersonaStateChangeNameFirstSet -= OnChangeName;
        SteamFriendsImpl.OnPersonaStateChangeNickname -= OnChangeName;
    }
}

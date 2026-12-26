using Steamworks;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Megabonk.BonkWithFriends.Steam;

internal static class SteamFriendsImpl {
    private static Callback<GameLobbyJoinRequested_t> _gameLobbyJoinRequestedCallback;

    private static Callback<GameRichPresenceJoinRequested_t> _gameRichPresenceJoinRequestedCallback;

    private static Callback<PersonaStateChange_t> _personaStateChangeCallback;

    private static Callback<AvatarImageLoaded_t> _avatarImageLoadedCallback;

    internal static bool IsSetup { get; private set; }

    internal static void Setup() {
        SetupCallbacksAndCallResults();
    }

    private static void SetupCallbacksAndCallResults() {
        _gameLobbyJoinRequestedCallback = Callback<GameLobbyJoinRequested_t>.Create(OnGameLobbyJoinRequestedCallback);
        _gameRichPresenceJoinRequestedCallback = Callback<GameRichPresenceJoinRequested_t>.Create(OnGameRichPresenceJoinRequestedCallback);
        _personaStateChangeCallback = Callback<PersonaStateChange_t>.Create(OnPersonaStateChangeCallback);
        _avatarImageLoadedCallback = Callback<AvatarImageLoaded_t>.Create(OnAvatarImageLoadedCallback);

        IsSetup = true;
    }

    internal static void Reset() {
        DisposeCallbacksAndCallResults();
    }

    private static void DisposeCallbacksAndCallResults() {
        _gameLobbyJoinRequestedCallback?.Dispose();
        _gameRichPresenceJoinRequestedCallback?.Dispose();
        _personaStateChangeCallback?.Dispose();
        _avatarImageLoadedCallback?.Dispose();

        IsSetup = false;
    }

    internal delegate void GameLobbyJoinRequestedCallbackDelegate(CSteamID steamLobbyId, CSteamID steamUserId);
    internal static GameLobbyJoinRequestedCallbackDelegate OnGameLobbyJoinRequested;

    private static void OnGameLobbyJoinRequestedCallback(GameLobbyJoinRequested_t gameLobbyJoinRequested_t) {
        var steamLobbyId = gameLobbyJoinRequested_t.m_steamIDLobby;
        var steamUserId = gameLobbyJoinRequested_t.m_steamIDFriend;

        OnGameLobbyJoinRequested?.Invoke(steamLobbyId, steamUserId);
    }

    internal delegate void GameRichPresenceJoinRequestedCallbackDelegate(CSteamID steamUserId, string connect);
    internal static GameRichPresenceJoinRequestedCallbackDelegate OnGameRichPresenceJoinRequested;

    private static void OnGameRichPresenceJoinRequestedCallback(GameRichPresenceJoinRequested_t gameRichPresenceJoinRequested_t) {
        var steamUserId = gameRichPresenceJoinRequested_t.m_steamIDFriend;
        var connect = gameRichPresenceJoinRequested_t.m_rgchConnect;

        OnGameRichPresenceJoinRequested?.Invoke(steamUserId, connect);
    }

    internal delegate void AvatarImageLoadedCallbackDelegate(CSteamID steamUserId, int imageHandle, int width, int height);
    internal static AvatarImageLoadedCallbackDelegate OnAvatarImageLoaded;

    private static void OnAvatarImageLoadedCallback(AvatarImageLoaded_t avatarImageLoaded_t) {
        var steamUserId = avatarImageLoaded_t.m_steamID;
        var imageHandle = avatarImageLoaded_t.m_iImage;
        var width = avatarImageLoaded_t.m_iWide;
        var height = avatarImageLoaded_t.m_iTall;

        if (steamUserId == CSteamID.Nil || width <= 0 || height <= 0) {
            throw new ArgumentException(nameof(avatarImageLoaded_t));
        }

        OnAvatarImageLoaded?.Invoke(steamUserId, imageHandle, width, height);
    }

    internal delegate void PersonaStateChangeCallbackDelegate(CSteamID steamUserId, EPersonaChange flags);
    internal delegate void PersonaStateChangeNameCallbackDelegate(CSteamID steamUserId);
    internal delegate void PersonaStateChangeStatusCallbackDelegate(CSteamID steamUserId);
    internal delegate void PersonaStateChangeComeOnlineCallbackDelegate(CSteamID steamUserId);
    internal delegate void PersonaStateChangeGoneOfflineCallbackDelegate(CSteamID steamUserId);
    internal delegate void PersonaStateChangeGamePlayedCallbackDelegate(CSteamID steamUserId);
    internal delegate void PersonaStateChangeGameServerCallbackDelegate(CSteamID steamUserId);
    internal delegate void PersonaStateChangeAvatarCallbackDelegate(CSteamID steamUserId);
    internal delegate void PersonaStateChangeJoinedSourceCallbackDelegate(CSteamID steamUserId);
    internal delegate void PersonaStateChangeLeftSourceCallbackDelegate(CSteamID steamUserId);
    internal delegate void PersonaStateChangeRelationshipChangedCallbackDelegate(CSteamID steamUserId);
    internal delegate void PersonaStateChangeNameFirstSetCallbackDelegate(CSteamID steamUserId);
    internal delegate void PersonaStateChangeBroadcastCallbackDelegate(CSteamID steamUserId);
    internal delegate void PersonaStateChangeNicknameCallbackDelegate(CSteamID steamUserId);
    internal delegate void PersonaStateChangeSteamLevelCallbackDelegate(CSteamID steamUserId);
    internal delegate void PersonaStateChangeRichPresenceCallbackDelegate(CSteamID steamUserId);

    internal static PersonaStateChangeCallbackDelegate OnPersonaStateChange;
    internal static PersonaStateChangeNameCallbackDelegate OnPersonaStateChangeName;
    internal static PersonaStateChangeStatusCallbackDelegate OnPersonaStateChangeStatus;
    internal static PersonaStateChangeComeOnlineCallbackDelegate OnPersonaStateChangeComeOnline;
    internal static PersonaStateChangeGoneOfflineCallbackDelegate OnPersonaStateChangeGoneOffline;
    internal static PersonaStateChangeGamePlayedCallbackDelegate OnPersonaStateChangeGamePlayed;
    internal static PersonaStateChangeGameServerCallbackDelegate OnPersonaStateChangeGameServer;
    internal static PersonaStateChangeAvatarCallbackDelegate OnPersonaStateChangeAvatar;
    internal static PersonaStateChangeJoinedSourceCallbackDelegate OnPersonaStateChangeJoinedSource;
    internal static PersonaStateChangeLeftSourceCallbackDelegate OnPersonaStateChangeLeftSource;
    internal static PersonaStateChangeRelationshipChangedCallbackDelegate OnPersonaStateChangeRelationshipChanged;
    internal static PersonaStateChangeNameFirstSetCallbackDelegate OnPersonaStateChangeNameFirstSet;
    internal static PersonaStateChangeBroadcastCallbackDelegate OnPersonaStateChangeBroadcast;
    internal static PersonaStateChangeNicknameCallbackDelegate OnPersonaStateChangeNickname;
    internal static PersonaStateChangeSteamLevelCallbackDelegate OnPersonaStateChangeSteamLevel;
    internal static PersonaStateChangeRichPresenceCallbackDelegate OnPersonaStateChangeRichPresence;

    private static void OnPersonaStateChangeCallback(PersonaStateChange_t personaStateChange_t) {
        var steamUserIdAsUlong = personaStateChange_t.m_ulSteamID;
        var steamUserId = new CSteamID(steamUserIdAsUlong);
        var personaChange = personaStateChange_t.m_nChangeFlags;

        OnPersonaStateChange?.Invoke(steamUserId, personaChange);

        if ((personaChange & EPersonaChange.k_EPersonaChangeName) != 0)
            OnPersonaStateChangeName?.Invoke(steamUserId);

        if ((personaChange & EPersonaChange.k_EPersonaChangeStatus) != 0)
            OnPersonaStateChangeStatus?.Invoke(steamUserId);

        if ((personaChange & EPersonaChange.k_EPersonaChangeComeOnline) != 0)
            OnPersonaStateChangeComeOnline?.Invoke(steamUserId);

        if ((personaChange & EPersonaChange.k_EPersonaChangeGoneOffline) != 0)
            OnPersonaStateChangeGoneOffline?.Invoke(steamUserId);

        if ((personaChange & EPersonaChange.k_EPersonaChangeGamePlayed) != 0)
            OnPersonaStateChangeGamePlayed?.Invoke(steamUserId);

        if ((personaChange & EPersonaChange.k_EPersonaChangeGameServer) != 0)
            OnPersonaStateChangeGameServer?.Invoke(steamUserId);

        if ((personaChange & EPersonaChange.k_EPersonaChangeAvatar) != 0)
            OnPersonaStateChangeAvatar?.Invoke(steamUserId);

        if ((personaChange & EPersonaChange.k_EPersonaChangeJoinedSource) != 0)
            OnPersonaStateChangeJoinedSource?.Invoke(steamUserId);

        if ((personaChange & EPersonaChange.k_EPersonaChangeLeftSource) != 0)
            OnPersonaStateChangeLeftSource?.Invoke(steamUserId);

        if ((personaChange & EPersonaChange.k_EPersonaChangeRelationshipChanged) != 0)
            OnPersonaStateChangeRelationshipChanged?.Invoke(steamUserId);

        if ((personaChange & EPersonaChange.k_EPersonaChangeNameFirstSet) != 0)
            OnPersonaStateChangeNameFirstSet?.Invoke(steamUserId);

        if ((personaChange & EPersonaChange.k_EPersonaChangeBroadcast) != 0)
            OnPersonaStateChangeBroadcast?.Invoke(steamUserId);

        if ((personaChange & EPersonaChange.k_EPersonaChangeNickname) != 0)
            OnPersonaStateChangeNickname?.Invoke(steamUserId);

        if ((personaChange & EPersonaChange.k_EPersonaChangeSteamLevel) != 0)
            OnPersonaStateChangeSteamLevel?.Invoke(steamUserId);

        if ((personaChange & EPersonaChange.k_EPersonaChangeRichPresence) != 0)
            OnPersonaStateChangeRichPresence?.Invoke(steamUserId);
    }
}

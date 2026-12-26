using Megabonk.BonkWithFriends.Steam;


using Steamworks;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Megabonk.BonkWithFriends.UI.Networking;
using Megabonk.BonkWithFriends.Managers;

namespace Megabonk.BonkWithFriends.Networking.Steam;

internal static class SteamNetworkLobbyManager {
    private const float LOBBY_SEARCH_TIMEOUT = 10f;
    private const float LOBBY_JOIN_TIMEOUT   = 15f;
    private const float QUICKPLAY_LOBBY_LIFETIME = 300f;
    private const long RECENTLY_LEFT_LOBBY_LIFETIME_SECONDS = 300;


    // The player limit, used by CreateLobby and SteamNetworkServer. 4 until Preferences.Init has
    // run.
    internal static int MaxPlayers =>
        (Preferences.MaxPlayers != null && Preferences.MaxPlayers.Value >= 1)
            ? Preferences.MaxPlayers.Value : 4;

    internal static SteamNetworkLobbyState State { get; private set; }

    internal static event OnLobbyEnteredDelegate OnLobbyEntered;
    internal static event OnLobbyLeftDelegate OnLobbyLeft;

    private static object _searchTimeoutCoroutine = null;
    private static object _joinTimeoutCoroutine = null;
    private static object _quickplayExpiryCoroutine = null;
    private static SteamNetworkLobbyType? _pendingLobbyType;
    private static bool _pendingQuickplayCreate;
    private static bool _createInProgress;
    private static bool _createCancelled;
    private static CSteamID _activeJoinLobbyId = CSteamID.Nil;
    private static CSteamID _deferredInvitationLobbyId = CSteamID.Nil;
    private static readonly Dictionary<ulong, long> _recentlyLeftLobbyIds = new();


    static SteamNetworkLobbyManager() {
        SubscribeToCallbacksAndCallResults();
    }

    private static void SubscribeToCallbacksAndCallResults() {
        SteamMatchmakingImpl.OnLobbyCreatedOK += OnLobbyCreatedOK;
        SteamMatchmakingImpl.OnLobbyCreatedFail += OnLobbyCreatedFail;
        SteamMatchmakingImpl.OnLobbyCreatedAccessDenied += OnLobbyCreatedFail;
        SteamMatchmakingImpl.OnLobbyCreatedLimitExceeded += OnLobbyCreatedFail;
        SteamMatchmakingImpl.OnLobbyCreatedNoConnection += OnLobbyCreatedFail;
        SteamMatchmakingImpl.OnLobbyCreatedTimeout += OnLobbyCreatedFail;

        SteamMatchmakingImpl.OnLobbyEnterInitiatedSuccess += OnLobbyEnterInitiatedSuccess;
        SteamMatchmakingImpl.OnLobbyEnterInitiatedError += OnLobbyEnterInitiatedError;

        SteamMatchmakingImpl.OnLobbyEnterReceivedSuccess += OnLobbyEnterReceivedSuccess;
        SteamMatchmakingImpl.OnLobbyEnterReceivedError += OnLobbyEnterReceivedError;

        SteamMatchmakingImpl.OnLobbyInvite += OnLobbyInvite;

        SteamFriendsImpl.OnGameLobbyJoinRequested += OnGameLobbyJoinRequested;
        SteamFriendsImpl.OnGameRichPresenceJoinRequested += OnGameRichPresenceJoinRequested;

        SteamMatchmakingImpl.OnLobbyLeave += OnLobbyLeave;
        SteamMatchmakingImpl.OnLobbyMatchList += OnLobbyMatchList;
    }

    private static void OnLobbyCreatedOK(CSteamID steamLobbyId) {
        if (!_createInProgress || _createCancelled) {
            CompleteCreateOperation();
            if (steamLobbyId != CSteamID.Nil) {
                ModLogger.Warning($"[{nameof(OnLobbyCreatedOK)}] Leaving lobby {steamLobbyId} created after cancellation.");
                SteamMatchmaking.LeaveLobby(steamLobbyId);
            }
            return;
        }

        var lobbyType = _pendingLobbyType ?? SteamNetworkLobbyType.Public;
        bool quickplayCreated = _pendingQuickplayCreate;
        CompleteCreateOperation();

        if (_deferredInvitationLobbyId != CSteamID.Nil) {
            if (steamLobbyId != CSteamID.Nil)
                SteamMatchmaking.LeaveLobby(steamLobbyId);

            SetState(SteamNetworkLobbyState.None);
            ProcessDeferredInvitation();
            return;
        }

        if (steamLobbyId == CSteamID.Nil) {
            ModLogger.Error($"[{nameof(OnLobbyCreatedOK)}] Steam returned an invalid lobby ID.");
            SetState(SteamNetworkLobbyState.None);
            return;
        }

        if (BWFSteamManager.Instance.Lobby != null) {
            ModLogger.Warning($"[{nameof(OnLobbyCreatedOK)}] Leaving unexpected created lobby {steamLobbyId} because another lobby is already active.");
            SteamMatchmaking.LeaveLobby(steamLobbyId);
            SetState(SteamNetworkLobbyState.Joined);
            return;
        }

        BWFSteamManager.Instance.Lobby = new SteamNetworkLobby(steamLobbyId, true, quickplayCreated) {
            LobbyType = lobbyType
        };

        ModLogger.Msg($"[{nameof(OnLobbyCreatedOK)}] Created lobby: {steamLobbyId}");

        SetState(SteamNetworkLobbyState.Joined);

        Managers.MatchContext.StartNewMatch();
        Managers.MatchContext.Current?.GameState.TransitionTo(Managers.GameLifecycleState.InLobby);


        if (quickplayCreated)
            StartQuickplayExpiryWatchdog(BWFSteamManager.Instance.Lobby);
        OnLobbyEntered?.Invoke(BWFSteamManager.Instance.Lobby);
    }

    private static void OnLobbyCreatedFail() {
        if (!_createInProgress)
            return;

        bool wasCancelled = _createCancelled;
        CompleteCreateOperation();

        if (wasCancelled)
            return;

        ModLogger.Error($"[{nameof(OnLobbyCreatedFail)}] Failed to create lobby!");

        SetState(SteamNetworkLobbyState.None);
        ProcessDeferredInvitation();
    }

    private static void OnLobbyEnterInitiatedSuccess(CSteamID steamLobbyId, bool lobbyLocked) {
        if (_activeJoinLobbyId == CSteamID.Nil || steamLobbyId != _activeJoinLobbyId) {
            if (steamLobbyId != CSteamID.Nil) {
                ModLogger.Warning($"[{nameof(OnLobbyEnterInitiatedSuccess)}] Leaving stale join result for lobby {steamLobbyId}.");
                SteamMatchmaking.LeaveLobby(steamLobbyId);
            }
            return;
        }

        CompleteJoinOperation();

        if (_deferredInvitationLobbyId != CSteamID.Nil) {
            SteamMatchmaking.LeaveLobby(steamLobbyId);
            SetState(SteamNetworkLobbyState.None);
            ProcessDeferredInvitation();
            return;
        }

        if (BWFSteamManager.Instance.Lobby != null) {
            LeaveLobby();
        }
        
        BWFSteamManager.Instance.Lobby = new SteamNetworkLobby(steamLobbyId, false);

        ModLogger.Msg($"[{nameof(OnLobbyEnterInitiatedSuccess)}] Joined lobby: {steamLobbyId}");

        SetState(SteamNetworkLobbyState.Joined);

        Managers.MatchContext.StartNewMatch();
        Managers.MatchContext.Current?.GameState.TransitionTo(Managers.GameLifecycleState.InLobby);

        OnLobbyEntered?.Invoke(BWFSteamManager.Instance.Lobby);
    }

    private static void OnLobbyEnterInitiatedError(CSteamID steamLobbyId, bool lobbyLocked) {
        if (_activeJoinLobbyId == CSteamID.Nil)
            return;

        // Steam can return Nil when it fails. Any other id that doesn't match is from an old
        // request.
        if (steamLobbyId != CSteamID.Nil && steamLobbyId != _activeJoinLobbyId)
            return;

        ModLogger.Error($"[{nameof(OnLobbyEnterInitiatedError)}] Failed to join lobby!");

        CompleteJoinOperation();
        SetState(SteamNetworkLobbyState.None);
        ProcessDeferredInvitation();
    }

    private static void OnLobbyEnterReceivedSuccess(CSteamID steamLobbyId, bool lobbyLocked) {
        ModLogger.Msg($"[{nameof(OnLobbyEnterReceivedSuccess)}] Lobby enter notification received for: {steamLobbyId}");

        var currentLobby = BWFSteamManager.Instance?.Lobby;
        bool expectedLobby = (!_createCancelled && _createInProgress)
                             || _activeJoinLobbyId == steamLobbyId
                             || currentLobby?.LobbyId == steamLobbyId;
        if (!expectedLobby && steamLobbyId != CSteamID.Nil) {
            ModLogger.Warning($"[{nameof(OnLobbyEnterReceivedSuccess)}] Leaving lobby {steamLobbyId} entered after its operation ended.");
            SteamMatchmaking.LeaveLobby(steamLobbyId);
        }
    }

    private static void OnLobbyEnterReceivedError(CSteamID steamLobbyId, bool lobbyLocked) {
        ModLogger.Warning($"[{nameof(OnLobbyEnterReceivedError)}] Lobby enter error notification received for: {steamLobbyId}");
    }

    private static void OnLobbyInvite(CSteamID steamUserIdInviter, CSteamID steamLobbyId, CSteamID steamGameId) {
        if (steamUserIdInviter == CSteamID.Nil || steamLobbyId == CSteamID.Nil)
            return;

        ModLogger.Msg($"{new string('=', 20)}");
        ModLogger.Msg($"[{nameof(OnLobbyInvite)}] Invite received from: {SteamPersonaNameCache.GetOrRequestName(steamUserIdInviter)} ({steamUserIdInviter})");
        ModLogger.Msg($"{new string('=', 20)}");

        if (State == SteamNetworkLobbyState.None)
            SetState(SteamNetworkLobbyState.InvitePending);
    }

    private static void OnGameLobbyJoinRequested(CSteamID steamLobbyId, CSteamID steamUserId) {
        if (steamLobbyId == CSteamID.Nil || steamUserId == CSteamID.Nil)
            return;

        ModLogger.Msg($"[{nameof(OnGameLobbyJoinRequested)}] Joining lobby \"{steamLobbyId}\" from {SteamPersonaNameCache.GetOrRequestName(steamUserId)} ({steamUserId})");

        AcceptLobbyInvitation(steamLobbyId);
    }

    private static void OnGameRichPresenceJoinRequested(CSteamID steamUserId, string connect) {
        if (steamUserId == CSteamID.Nil || string.IsNullOrWhiteSpace(connect))
            return;

        var splitConnect = connect.Split(' ');
        if (splitConnect is not { Length: 2 })
            return;

        var connectPrefix = splitConnect[0];
        var steamLobbyIdAsString = splitConnect[1];

        if (!ulong.TryParse(steamLobbyIdAsString, out var steamLobbyIdAsUlong))
            return;

        var steamLobbyId = new CSteamID(steamLobbyIdAsUlong);
        if (steamLobbyId == CSteamID.Nil)
            return;

        ModLogger.Msg($"[{nameof(OnGameRichPresenceJoinRequested)}] Joining connect string \"{connect}\" from {SteamPersonaNameCache.GetOrRequestName(steamUserId)} ({steamUserId})");

        AcceptLobbyInvitation(steamLobbyId);
    }

    private static void OnLobbyLeave(CSteamID steamLobbyId) {
        if (steamLobbyId != CSteamID.Nil)
            RememberRecentlyLeftLobby(steamLobbyId);
        StopQuickplayExpiryWatchdog();

        var currentLobby = BWFSteamManager.Instance.Lobby;
        if (currentLobby != null) {

            if (MatchContext.Current != null)
                Managers.MatchContext.EndMatch();
            OnLobbyLeft?.Invoke(currentLobby);
            currentLobby.Reset();
        } else {
            CleanupLocalSessionState("lobby leave without current lobby");
        }

        ModLogger.Msg($"[{nameof(OnLobbyLeave)}] Leaving lobby \"{steamLobbyId}\"");
        if (BWFSteamManager.Instance != null)
            BWFSteamManager.Instance.Lobby = null;

        CancelPendingOperations(true);
        SetState(SteamNetworkLobbyState.None);
    }

    internal static void CreateLobby(SteamNetworkLobbyType lobbyType = SteamNetworkLobbyType.Public, int maxPlayers = 0, bool quickplay = false) {
        if (maxPlayers <= 0) maxPlayers = MaxPlayers;

        if (_createInProgress || State != SteamNetworkLobbyState.None || BWFSteamManager.Instance?.Lobby != null) {
            ModLogger.Warning($"[{nameof(CreateLobby)}] Ignoring lobby creation request while another lobby operation is active.");
            return;
        }

        _pendingLobbyType = lobbyType;
        _pendingQuickplayCreate = quickplay;
        _createCancelled = false;
        _createInProgress = true;
        SetState(SteamNetworkLobbyState.Joining);

        ModLogger.Msg($"[{nameof(CreateLobby)}] Creating lobby.. (T:{lobbyType}, MM:{maxPlayers}, QP:{quickplay})");

        var steamApiCallHandle = SteamMatchmaking.CreateLobby((ELobbyType)lobbyType, maxPlayers);
        SteamMatchmakingImpl.SetCallResult<LobbyCreated_t>(steamApiCallHandle);
    }
    
    internal static void FindLobby() {
        if (State == SteamNetworkLobbyState.Searching) {
            ModLogger.Warning($"[{nameof(FindLobby)}] Ignoring duplicate lobby search request.");
            return;
        }

        if (State != SteamNetworkLobbyState.None || BWFSteamManager.Instance?.Lobby != null
            || _createInProgress || _activeJoinLobbyId != CSteamID.Nil) {
            ModLogger.Warning($"[{nameof(FindLobby)}] Ignoring lobby search request while another lobby operation is active.");
            return;
        }

        SetState(SteamNetworkLobbyState.Searching);
        SteamMatchmaking.AddRequestLobbyListStringFilter(SteamNetworkLobby.LobbyDataModKey, SteamNetworkLobby.LobbyDataModValue, ELobbyComparison.k_ELobbyComparisonEqual);
        // Same version only, others couldn't connect.
        SteamMatchmaking.AddRequestLobbyListStringFilter(SteamNetworkLobby.LobbyDataVersionKey, Handlers.HandshakeSystem.LocalVersionKey, ELobbyComparison.k_ELobbyComparisonEqual);
        SteamMatchmaking.AddRequestLobbyListFilterSlotsAvailable(1);
        SteamMatchmaking.AddRequestLobbyListStringFilter(SteamNetworkLobby.LobbyDataQuickplayKey, SteamNetworkLobby.LobbyDataQuickplayValue, ELobbyComparison.k_ELobbyComparisonEqual);
        SteamMatchmaking.AddRequestLobbyListStringFilter(SteamNetworkLobby.LobbyDataQuickplayStateKey, SteamNetworkLobby.QuickplayStateWaiting, ELobbyComparison.k_ELobbyComparisonEqual);
        SteamMatchmaking.AddRequestLobbyListDistanceFilter(ELobbyDistanceFilter.k_ELobbyDistanceFilterWorldwide);

        var handle = SteamMatchmaking.RequestLobbyList();

        SteamMatchmakingImpl.SetCallResult<LobbyMatchList_t>(handle);

        if (_searchTimeoutCoroutine != null) {
            CoroutineRunner.Stop(_searchTimeoutCoroutine);
        }
        _searchTimeoutCoroutine = CoroutineRunner.Start(LobbySearchTimeout());
    }
    
    private static void OnLobbyMatchList(int count, bool ioFailure) {
        if (State != SteamNetworkLobbyState.Searching) return;

        if (_searchTimeoutCoroutine != null) {
            CoroutineRunner.Stop(_searchTimeoutCoroutine);
            _searchTimeoutCoroutine = null;
        }

        if (ioFailure) {
            ModLogger.Error($"[{nameof(OnLobbyMatchList)}] IO Failure while searching.");
            SetState(SteamNetworkLobbyState.None);
            return;
        }
        
        ModLogger.Msg($"[{nameof(OnLobbyMatchList)}] Found {count} lobbies. Searching for one to join...");

        CSteamID currentUserId = LocalSteamIdentity.UserId;
        PruneRecentlyLeftLobbies();


        for (int i = 0; i < count; i++) {
            CSteamID lobbyId = SteamMatchmaking.GetLobbyByIndex(i);
            CSteamID lobbyOwner = SteamMatchmaking.GetLobbyOwner(lobbyId);

            if (lobbyOwner != currentUserId && IsEligibleQuickplayLobby(lobbyId)) {
                ModLogger.Msg($"[{nameof(OnLobbyMatchList)}] Joining lobby {lobbyId} (owner: {lobbyOwner})");
                JoinLobby(lobbyId);
                return;
            }
        }

        // Nothing to join, so create a public lobby.
        ModLogger.Msg($"[{nameof(OnLobbyMatchList)}] No joinable lobbies found. Creating new lobby.");
        SetState(SteamNetworkLobbyState.None);
        CreateLobby(quickplay: true);
    }

    private static System.Collections.IEnumerator LobbySearchTimeout() {
        float elapsed = 0f;
        while (elapsed < LOBBY_SEARCH_TIMEOUT) {
            yield return null;
            elapsed += UnityEngine.Time.unscaledDeltaTime;
        }

        if (State == SteamNetworkLobbyState.Searching) {
            ModLogger.Warning($"[{nameof(LobbySearchTimeout)}] Lobby search timed out after {LOBBY_SEARCH_TIMEOUT}s. Creating new lobby instead.");
            SetState(SteamNetworkLobbyState.None);
            _searchTimeoutCoroutine = null;
            CreateLobby(quickplay: true);
            yield break;
        }

        _searchTimeoutCoroutine = null;
    }

    internal static void JoinLobby(CSteamID steamLobbyId) {
        if (steamLobbyId == CSteamID.Nil)
            throw new ArgumentNullException(nameof(steamLobbyId));

        if (_activeJoinLobbyId == steamLobbyId) {
            ModLogger.Warning($"[{nameof(JoinLobby)}] Ignoring duplicate join request for lobby {steamLobbyId}.");
            return;
        }

        if (_activeJoinLobbyId != CSteamID.Nil || (_createInProgress && !_createCancelled)) {
            ModLogger.Warning($"[{nameof(JoinLobby)}] Ignoring join request while another lobby operation is active.");
            return;
        }

        if (BWFSteamManager.Instance.Lobby?.LobbyId == steamLobbyId) {
            ModLogger.Warning($"[{nameof(JoinLobby)}] Already in lobby {steamLobbyId}.");
            return;
        }

        CancelLobbySearch();

        _activeJoinLobbyId = steamLobbyId;
        SetState(SteamNetworkLobbyState.Joining);

        ModLogger.Msg($"[{nameof(JoinLobby)}] Joining lobby \"{steamLobbyId}\"..");

        var steamApiCallHandle = SteamMatchmaking.JoinLobby(steamLobbyId);
        SteamMatchmakingImpl.SetCallResult<LobbyEnter_t>(steamApiCallHandle);
        
        if (_joinTimeoutCoroutine != null) {
            CoroutineRunner.Stop(_joinTimeoutCoroutine);
        }
        _joinTimeoutCoroutine = CoroutineRunner.Start(LobbyJoinTimeout(steamLobbyId));
    }
    
    private static System.Collections.IEnumerator LobbyJoinTimeout(CSteamID attemptedLobbyId) {
        float elapsed = 0f;
        while (elapsed < LOBBY_JOIN_TIMEOUT) {
            yield return null;
            elapsed += UnityEngine.Time.unscaledDeltaTime;
        }

        if (_activeJoinLobbyId == attemptedLobbyId) {
            ModLogger.Warning(
                $"[{nameof(LobbyJoinTimeout)}] Join timed out after {LOBBY_JOIN_TIMEOUT}s for lobby {attemptedLobbyId}");

            _activeJoinLobbyId = CSteamID.Nil;
            SetState(SteamNetworkLobbyState.None);
            _joinTimeoutCoroutine = null;
            ProcessDeferredInvitation();
            yield break;
        }

        _joinTimeoutCoroutine = null;
    }

    internal static void LeaveLobby() {
        var currentLobby = BWFSteamManager.Instance.Lobby;
        if (currentLobby == null) {
            CleanupLocalSessionState("leave requested without current lobby");
            return;
        }

        var currentLobbyId = currentLobby.LobbyId;
        if (currentLobbyId == CSteamID.Nil)
            throw new NullReferenceException(nameof(currentLobbyId));

        ModLogger.Msg($"[{nameof(CreateLobby)}] Leaving lobby..");

        // Close it before Steam makes a guest the owner.
        if (currentLobby.OwnedByUs())
            currentLobby.ExpireQuickplayListing();

        SteamMatchmaking.LeaveLobby(currentLobbyId);

        SetState(SteamNetworkLobbyState.Leaving);

        SteamMatchmakingImpl.OnLobbyLeaveManual(currentLobbyId); // Steam has no callback for leaving, so call it ourselves
    }

    private static bool IsEligibleQuickplayLobby(CSteamID lobbyId) {
        if (lobbyId == CSteamID.Nil || WasRecentlyLeftLobby(lobbyId)) {
            ModLogger.Msg($"[{nameof(OnLobbyMatchList)}] Skipping recently-left lobby {lobbyId}");
            return false;
        }

        if (SteamMatchmaking.GetLobbyData(lobbyId, SteamNetworkLobby.LobbyDataQuickplayKey) != SteamNetworkLobby.LobbyDataQuickplayValue
            || SteamMatchmaking.GetLobbyData(lobbyId, SteamNetworkLobby.LobbyDataQuickplayStateKey) != SteamNetworkLobby.QuickplayStateWaiting) {
            return false;
        }

        var lobbyVersion = SteamMatchmaking.GetLobbyData(lobbyId, SteamNetworkLobby.LobbyDataVersionKey);
        if (lobbyVersion != Handlers.HandshakeSystem.LocalVersionKey) {
            ModLogger.Msg($"[{nameof(OnLobbyMatchList)}] Skipping lobby {lobbyId} with mod version '{lobbyVersion}' (local {Handlers.HandshakeSystem.LocalVersionKey})");
            return false;
        }

        var createdAt = SteamMatchmaking.GetLobbyData(lobbyId, SteamNetworkLobby.LobbyDataQuickplayCreatedAtKey);
        if (!long.TryParse(createdAt, out long createdAtUnixSeconds)) {
            ModLogger.Warning($"[{nameof(OnLobbyMatchList)}] Skipping lobby {lobbyId} with invalid Quickplay creation time");
            return false;
        }

        long ageSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - createdAtUnixSeconds;
        if (ageSeconds < -30 || ageSeconds >= (long)QUICKPLAY_LOBBY_LIFETIME) {
            ModLogger.Msg($"[{nameof(OnLobbyMatchList)}] Skipping stale Quickplay lobby {lobbyId} (age={ageSeconds}s)");
            return false;
        }

        return true;
    }

    private static void RememberRecentlyLeftLobby(CSteamID lobbyId) {
        if (lobbyId == CSteamID.Nil)
            return;

        long expiresAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + RECENTLY_LEFT_LOBBY_LIFETIME_SECONDS;
        _recentlyLeftLobbyIds[lobbyId.m_SteamID] = expiresAt;
    }

    private static bool WasRecentlyLeftLobby(CSteamID lobbyId) {
        if (!_recentlyLeftLobbyIds.TryGetValue(lobbyId.m_SteamID, out long expiresAt))
            return false;

        if (expiresAt > DateTimeOffset.UtcNow.ToUnixTimeSeconds())
            return true;

        _recentlyLeftLobbyIds.Remove(lobbyId.m_SteamID);
        return false;
    }

    private static void PruneRecentlyLeftLobbies() {
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var expiredLobbyIds = _recentlyLeftLobbyIds
            .Where(pair => pair.Value <= now)
            .Select(pair => pair.Key)
            .ToArray();

        foreach (ulong lobbyId in expiredLobbyIds)
            _recentlyLeftLobbyIds.Remove(lobbyId);
    }

    private static void StartQuickplayExpiryWatchdog(SteamNetworkLobby lobby) {
        StopQuickplayExpiryWatchdog();

        if (lobby == null || !lobby.IsQuickplay || !lobby.OwnedByUs())
            return;

        _quickplayExpiryCoroutine = CoroutineRunner.Start(QuickplayLobbyExpiry(lobby.LobbyId));
    }

    private static System.Collections.IEnumerator QuickplayLobbyExpiry(CSteamID lobbyId) {
        float elapsed = 0f;
        while (elapsed < QUICKPLAY_LOBBY_LIFETIME) {
            var lobby = BWFSteamManager.Instance?.Lobby;
            if (lobby == null || lobby.LobbyId != lobbyId || !lobby.OwnedByUs()
                || !lobby.IsQuickplay || lobby.QuickplayState != SteamNetworkLobby.QuickplayStateWaiting) {
                _quickplayExpiryCoroutine = null;
                yield break;
            }

            if (MatchContext.Current?.GameState.HasGameStarted == true) {
                lobby.MarkQuickplayStarted();
                _quickplayExpiryCoroutine = null;
                yield break;
            }

            yield return null;
            elapsed += UnityEngine.Time.unscaledDeltaTime;
        }

        var expiredLobby = BWFSteamManager.Instance?.Lobby;
        if (expiredLobby == null || expiredLobby.LobbyId != lobbyId || !expiredLobby.OwnedByUs()
            || !expiredLobby.IsQuickplay || MatchContext.Current?.GameState.HasGameStarted == true) {
            _quickplayExpiryCoroutine = null;
            yield break;
        }

        expiredLobby.ExpireQuickplayListing();
        _quickplayExpiryCoroutine = null;

        if (expiredLobby.MemberCount <= 1) {
            ModLogger.Msg($"[Quickplay] Closing idle lobby {lobbyId} after {QUICKPLAY_LOBBY_LIFETIME}s");
            LeaveLobby();
            yield break;
        }

        ModLogger.Msg($"[Quickplay] Lobby {lobbyId} expired after {QUICKPLAY_LOBBY_LIFETIME}s and is now unlisted ({expiredLobby.MemberCount} members remain)");
    }

    private static void StopQuickplayExpiryWatchdog() {
        if (_quickplayExpiryCoroutine == null)
            return;

        CoroutineRunner.Stop(_quickplayExpiryCoroutine);
        _quickplayExpiryCoroutine = null;
    }

    internal static void OpenInviteDialog() {
        var currentLobby = BWFSteamManager.Instance.Lobby;
        if (currentLobby == null) {
            return;
        }

        var currentLobbyId = currentLobby.LobbyId;
        if (currentLobbyId == CSteamID.Nil)
            throw new NullReferenceException(nameof(currentLobbyId));

        SteamFriends.ActivateGameOverlayInviteDialog(currentLobbyId);
    }

    private static void SetState(SteamNetworkLobbyState steamNetworkLobbyState) => State = steamNetworkLobbyState;

    private static void AcceptLobbyInvitation(CSteamID steamLobbyId) {
        if (_createInProgress && !_createCancelled) {
            _deferredInvitationLobbyId = steamLobbyId;
            ModLogger.Msg($"[{nameof(AcceptLobbyInvitation)}] Deferring invitation to lobby {steamLobbyId} until lobby creation completes.");
            return;
        }

        if (_activeJoinLobbyId != CSteamID.Nil) {
            if (_activeJoinLobbyId == steamLobbyId) {
                ModLogger.Warning($"[{nameof(AcceptLobbyInvitation)}] Ignoring duplicate invitation for active join {steamLobbyId}.");
                return;
            }

            _deferredInvitationLobbyId = steamLobbyId;
            ModLogger.Msg($"[{nameof(AcceptLobbyInvitation)}] Deferring invitation to lobby {steamLobbyId} until the active join completes.");
            return;
        }

        if (BWFSteamManager.Instance.Lobby?.LobbyId == steamLobbyId) {
            ModLogger.Warning($"[{nameof(AcceptLobbyInvitation)}] Already in invited lobby {steamLobbyId}.");
            return;
        }

        if (BWFSteamManager.Instance.Lobby != null)
            LeaveLobby();

        JoinLobby(steamLobbyId);
    }

    private static void ProcessDeferredInvitation() {
        if (_deferredInvitationLobbyId == CSteamID.Nil)
            return;

        var steamLobbyId = _deferredInvitationLobbyId;
        _deferredInvitationLobbyId = CSteamID.Nil;

        if (BWFSteamManager.Instance.Lobby?.LobbyId == steamLobbyId)
            return;

        if (BWFSteamManager.Instance.Lobby != null)
            LeaveLobby();

        JoinLobby(steamLobbyId);
    }

    private static void CompleteCreateOperation() {
        _pendingLobbyType = null;
        _pendingQuickplayCreate = false;
        _createCancelled = false;
        _createInProgress = false;
    }

    private static void CompleteJoinOperation() {
        _activeJoinLobbyId = CSteamID.Nil;
        if (_joinTimeoutCoroutine != null) {
            CoroutineRunner.Stop(_joinTimeoutCoroutine);
            _joinTimeoutCoroutine = null;
        }
    }

    private static void CancelLobbySearch() {
        if (_searchTimeoutCoroutine != null) {
            CoroutineRunner.Stop(_searchTimeoutCoroutine);
            _searchTimeoutCoroutine = null;
        }

        if (State == SteamNetworkLobbyState.Searching)
            SetState(SteamNetworkLobbyState.None);
    }

    private static void CancelPendingOperations(bool clearDeferredInvitation) {
        CancelLobbySearch();

        if (_createInProgress) {
            _pendingLobbyType = null;
            _createCancelled = true;
        }

        CompleteJoinOperation();

        if (clearDeferredInvitation)
            _deferredInvitationLobbyId = CSteamID.Nil;
    }

    private static void CleanupLocalSessionState(string reason) {
        bool hasStateToClean = State != SteamNetworkLobbyState.None
                               || _createInProgress
                               || _activeJoinLobbyId != CSteamID.Nil
                               || _deferredInvitationLobbyId != CSteamID.Nil
                               || _quickplayExpiryCoroutine != null
                               || SteamNetworkManager.Mode != SteamNetworkMode.None
                               || MatchContext.Current != null;

        if (!hasStateToClean)
            return;

        ModLogger.Warning($"[{nameof(SteamNetworkLobbyManager)}] Forcing local multiplayer cleanup: {reason}");

        MatchContext.EndMatch();
        SteamNetworkManager.ResetTransport();
        StopQuickplayExpiryWatchdog();

        CancelPendingOperations(true);

        if (BWFSteamManager.Instance != null)
            BWFSteamManager.Instance.Lobby = null;

        SetState(SteamNetworkLobbyState.None);
    }

    internal static void Reset() {
        StopQuickplayExpiryWatchdog();
        _recentlyLeftLobbyIds.Clear();
        CancelPendingOperations(true);
        UnsubscribeFromCallbacksAndCallResults();
        CompleteCreateOperation();
        SetState(SteamNetworkLobbyState.None);
    }

    private static void UnsubscribeFromCallbacksAndCallResults() {
        SteamMatchmakingImpl.OnLobbyCreatedOK -= OnLobbyCreatedOK;
        SteamMatchmakingImpl.OnLobbyCreatedFail -= OnLobbyCreatedFail;
        SteamMatchmakingImpl.OnLobbyCreatedAccessDenied -= OnLobbyCreatedFail;
        SteamMatchmakingImpl.OnLobbyCreatedLimitExceeded -= OnLobbyCreatedFail;
        SteamMatchmakingImpl.OnLobbyCreatedNoConnection -= OnLobbyCreatedFail;
        SteamMatchmakingImpl.OnLobbyCreatedTimeout -= OnLobbyCreatedFail;

        SteamMatchmakingImpl.OnLobbyEnterInitiatedSuccess -= OnLobbyEnterInitiatedSuccess;
        SteamMatchmakingImpl.OnLobbyEnterInitiatedError -= OnLobbyEnterInitiatedError;

        SteamMatchmakingImpl.OnLobbyEnterReceivedSuccess -= OnLobbyEnterReceivedSuccess;
        SteamMatchmakingImpl.OnLobbyEnterReceivedError -= OnLobbyEnterReceivedError;

        SteamFriendsImpl.OnGameLobbyJoinRequested -= OnGameLobbyJoinRequested;
        SteamFriendsImpl.OnGameRichPresenceJoinRequested -= OnGameRichPresenceJoinRequested;

        SteamMatchmakingImpl.OnLobbyLeave -= OnLobbyLeave;
        SteamMatchmakingImpl.OnLobbyMatchList -= OnLobbyMatchList;
    }
}

internal delegate void OnLobbyEnteredDelegate(SteamNetworkLobby steamNetworkLobby);
internal delegate void OnLobbyLeftDelegate(SteamNetworkLobby steamNetworkLobby);

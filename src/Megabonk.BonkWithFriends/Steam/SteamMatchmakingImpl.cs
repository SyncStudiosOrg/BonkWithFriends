using Il2CppInterop.Runtime.Attributes;

using Megabonk.BonkWithFriends.Networking.Steam;


using Steamworks;

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Megabonk.BonkWithFriends.Steam;

internal static class SteamMatchmakingImpl {
    private static CallResult<LobbyCreated_t> _lobbyCreatedCallResult;

    private static CallResult<LobbyMatchList_t> _lobbyMatchListCallResult;
    
    private static CallResult<LobbyEnter_t> _lobbyEnterCallResult;
    private static Callback<LobbyEnter_t> _lobbyEnterCallback;

    private static Callback<LobbyDataUpdate_t> _lobbyDataUpdateCallback;

    private static Callback<LobbyChatUpdate_t> _lobbyChatUpdateCallback;

    private static Callback<LobbyInvite_t> _lobbyInviteCallback;

    private static Callback<LobbyChatMsg_t> _lobbyChatMsgCallback;

    internal static bool IsSetup { get; private set; }

    internal static void Setup() {
        SetupCallbacksAndCallResults();
    }

    private static void SetupCallbacksAndCallResults() {
        _lobbyCreatedCallResult = CallResult<LobbyCreated_t>.Create(OnLobbyCreatedCallResult);
        _lobbyEnterCallResult = CallResult<LobbyEnter_t>.Create(OnLobbyEnterCallResult);
        _lobbyEnterCallback = Callback<LobbyEnter_t>.Create(OnLobbyEnterCallback);
        _lobbyDataUpdateCallback = Callback<LobbyDataUpdate_t>.Create(OnLobbyDataUpdateCallback);
        _lobbyChatUpdateCallback = Callback<LobbyChatUpdate_t>.Create(OnLobbyChatUpdateCallback);
        _lobbyInviteCallback = Callback<LobbyInvite_t>.Create(OnLobbyInviteCallback);
        _lobbyMatchListCallResult = CallResult<LobbyMatchList_t>.Create(OnLobbyMatchListCallResult);
        _lobbyChatMsgCallback = Callback<LobbyChatMsg_t>.Create(OnLobbyChatMsgCallback);
    }

    internal static void Reset() {
        DisposeCallbacksAndCallResults();
    }

    private static void DisposeCallbacksAndCallResults() {
        _lobbyCreatedCallResult?.Dispose();
        _lobbyEnterCallResult?.Dispose();
        _lobbyEnterCallback?.Dispose();
        _lobbyDataUpdateCallback?.Dispose();
        _lobbyChatUpdateCallback?.Dispose();
        _lobbyInviteCallback?.Dispose();
        _lobbyMatchListCallResult?.Dispose();
        _lobbyChatMsgCallback?.Dispose();

        IsSetup = false;
    }

    internal static void SetCallResult<T>(SteamAPICall_t steamApiCallHandle) where T : struct {
        var typeOfT = typeof(T);
        if (typeOfT == typeof(LobbyCreated_t))
            _lobbyCreatedCallResult.Set(steamApiCallHandle);
        else if (typeOfT == typeof(LobbyEnter_t))
            _lobbyEnterCallResult.Set(steamApiCallHandle);
        else if (typeOfT == typeof(LobbyMatchList_t))
            _lobbyMatchListCallResult.Set(steamApiCallHandle);
    }

    internal delegate void LobbyCreatedCallResultDelegate(EResult flags, CSteamID steamLobbyId, bool ioFailure);
    internal delegate void LobbyCreatedOKCallResultDelegate(CSteamID steamLobbyId);
    internal delegate void LobbyCreatedFailCallResultDelegate();
    internal delegate void LobbyCreatedTimeoutCallResultDelegate();
    internal delegate void LobbyCreatedLimitExceededCallResultDelegate();
    internal delegate void LobbyCreatedAccessDeniedCallResultDelegate();
    internal delegate void LobbyCreatedNoConnectionCallResultDelegate();

    internal static LobbyCreatedCallResultDelegate OnLobbyCreated;
    internal static LobbyCreatedOKCallResultDelegate OnLobbyCreatedOK;
    internal static LobbyCreatedFailCallResultDelegate OnLobbyCreatedFail;
    internal static LobbyCreatedTimeoutCallResultDelegate OnLobbyCreatedTimeout;
    internal static LobbyCreatedLimitExceededCallResultDelegate OnLobbyCreatedLimitExceeded;
    internal static LobbyCreatedAccessDeniedCallResultDelegate OnLobbyCreatedAccessDenied;
    internal static LobbyCreatedNoConnectionCallResultDelegate OnLobbyCreatedNoConnection;

    private static void OnLobbyCreatedCallResult(LobbyCreated_t lobbyCreated_t, bool ioFailure) {
        var resultFlags = lobbyCreated_t.m_eResult;
        var steamLobbyIdAsUlong = lobbyCreated_t.m_ulSteamIDLobby;
        var steamLobbyId = new CSteamID(steamLobbyIdAsUlong);

        OnLobbyCreated?.Invoke(resultFlags, steamLobbyId, ioFailure);

        if (ioFailure) {
            OnLobbyCreatedFail?.Invoke();
            return;
        }

        switch (resultFlags) {
            case EResult.k_EResultOK:
                OnLobbyCreatedOK?.Invoke(steamLobbyId);
                break;
            case EResult.k_EResultFail:
                OnLobbyCreatedFail?.Invoke();
                break;
            case EResult.k_EResultTimeout:
                OnLobbyCreatedTimeout?.Invoke();
                break;
            case EResult.k_EResultLimitExceeded:
                OnLobbyCreatedLimitExceeded?.Invoke();
                break;
            case EResult.k_EResultAccessDenied:
                OnLobbyCreatedAccessDenied?.Invoke();
                break;
            case EResult.k_EResultNoConnection:
                OnLobbyCreatedNoConnection?.Invoke();
                break;
            default:
                OnLobbyCreatedFail?.Invoke();
                break;
        }
    }

    internal delegate void LobbyEnterCallResultDelegate(CSteamID steamLobbyId, bool lobbyLocked, EChatRoomEnterResponse flags, bool ioFailure);
    internal delegate void LobbyEnterSuccessCallResultDelegate(CSteamID steamLobbyId, bool lobbyLocked);
    internal delegate void LobbyEnterErrorCallResultDelegate(CSteamID steamLobbyId, bool lobbyLocked);

    // from SteamMatchmaking.JoinLobby, for example
    internal static LobbyEnterCallResultDelegate OnLobbyEnterInitiated;
    internal static LobbyEnterSuccessCallResultDelegate OnLobbyEnterInitiatedSuccess;
    internal static LobbyEnterErrorCallResultDelegate OnLobbyEnterInitiatedError;

    private static void OnLobbyEnterCallResult(LobbyEnter_t lobbyEnter_t, bool ioFailure) {
        var steamLobbyIdAsUlong = lobbyEnter_t.m_ulSteamIDLobby;
        var steamLobbyId = new CSteamID(steamLobbyIdAsUlong);
        var chatPermissionsAsUint = lobbyEnter_t.m_rgfChatPermissions;
        var locked = lobbyEnter_t.m_bLocked;
        var chatRoomEnterResponseAsUint = lobbyEnter_t.m_EChatRoomEnterResponse;
        var chatRoomEnterResponse = (EChatRoomEnterResponse)chatRoomEnterResponseAsUint;

        OnLobbyEnterInitiated?.Invoke(steamLobbyId, locked, chatRoomEnterResponse, ioFailure);

        if (ioFailure) {
            OnLobbyEnterInitiatedError?.Invoke(steamLobbyId, locked);
            return;
        }

        switch (chatRoomEnterResponse) {
            case EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess:
                OnLobbyEnterInitiatedSuccess?.Invoke(steamLobbyId, locked);
                break;
            case EChatRoomEnterResponse.k_EChatRoomEnterResponseError:
                OnLobbyEnterInitiatedError?.Invoke(steamLobbyId, locked);
                break;
            default:
                OnLobbyEnterInitiatedError?.Invoke(steamLobbyId, locked);
                break;
        }
    }

    internal delegate void LobbyEnterCallbackDelegate(CSteamID steamLobbyId, bool lobbyLocked, EChatRoomEnterResponse flags);
    internal delegate void LobbyEnterSuccessCallbackDelegate(CSteamID steamLobbyId, bool lobbyLocked);
    internal delegate void LobbyEnterErrorCallbackDelegate(CSteamID steamLobbyId, bool lobbyLocked);

    // from SteamMatchmaking.CreateLobby, for example
    internal static LobbyEnterCallbackDelegate OnLobbyEnterReceived;
    internal static LobbyEnterSuccessCallbackDelegate OnLobbyEnterReceivedSuccess;
    internal static LobbyEnterErrorCallbackDelegate OnLobbyEnterReceivedError;

    private static void OnLobbyEnterCallback(LobbyEnter_t lobbyEnter_t) {
        var steamLobbyIdAsUlong = lobbyEnter_t.m_ulSteamIDLobby;
        var steamLobbyId = new CSteamID(steamLobbyIdAsUlong);
        var chatPermissionsAsUint = lobbyEnter_t.m_rgfChatPermissions;
        var locked = lobbyEnter_t.m_bLocked;
        var chatRoomEnterResponseAsUint = lobbyEnter_t.m_EChatRoomEnterResponse;
        var chatRoomEnterResponse = (EChatRoomEnterResponse)chatRoomEnterResponseAsUint;

        OnLobbyEnterReceived?.Invoke(steamLobbyId, locked, chatRoomEnterResponse);

        switch (chatRoomEnterResponse) {
            case EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess:
                OnLobbyEnterReceivedSuccess?.Invoke(steamLobbyId, locked);
                break;
            case EChatRoomEnterResponse.k_EChatRoomEnterResponseError:
                OnLobbyEnterReceivedError?.Invoke(steamLobbyId, locked);
                break;
            default:
                break;
        }
    }

    internal delegate void LobbyDataUpdateCallbackDelegate(CSteamID steamLobbyId, CSteamID steamMemberId, bool success);
    internal delegate void LobbyDataUpdateLobbyCallbackDelegate(CSteamID steamLobbyId);
    internal delegate void LobbyDataUpdateMemberCallbackDelegate(CSteamID steamLobbyId, CSteamID steamMemberId);

    internal static LobbyDataUpdateCallbackDelegate OnLobbyDataUpdate;
    internal static LobbyDataUpdateLobbyCallbackDelegate OnLobbyDataUpdateLobby;
    internal static LobbyDataUpdateMemberCallbackDelegate OnLobbyDataUpdateMember;

    private static void OnLobbyDataUpdateCallback(LobbyDataUpdate_t lobbyDataUpdate_t) {
        var steamLobbyIdAsUlong = lobbyDataUpdate_t.m_ulSteamIDLobby;
        var steamLobbyId = new CSteamID(steamLobbyIdAsUlong);
        var steamUserIdAsUlong = lobbyDataUpdate_t.m_ulSteamIDMember;
        var steamUserId = new CSteamID(steamUserIdAsUlong);
        var successAsByte = lobbyDataUpdate_t.m_bSuccess;
        var success = successAsByte >= 1;

        OnLobbyDataUpdate?.Invoke(steamLobbyId, steamUserId, success);

        if (!success)
            return;

        if (steamLobbyIdAsUlong == steamUserIdAsUlong)
            OnLobbyDataUpdateLobby?.Invoke(steamLobbyId);
        else
            OnLobbyDataUpdateMember?.Invoke(steamLobbyId, steamUserId);
    }

    internal delegate void LobbyChatUpdateCallbackDelegate(CSteamID steamLobbyId, CSteamID steamUserIdRecipient, CSteamID steamUserIdInitiator, EChatMemberStateChange flags);
    internal delegate void LobbyChatUpdateMemberEnteredCallbackDelegate(CSteamID steamLobbyId, CSteamID steamUserIdRecipient, CSteamID steamUserIdInitiator);
    internal delegate void LobbyChatUpdateMemberLeftCallbackDelegate(CSteamID steamLobbyId, CSteamID steamUserIdRecipient, CSteamID steamUserIdInitiator);
    internal delegate void LobbyChatUpdateMemberDisconnectedCallbackDelegate(CSteamID steamLobbyId, CSteamID steamUserIdRecipient, CSteamID steamUserIdInitiator);
    internal delegate void LobbyChatUpdateMemberKickedCallbackDelegate(CSteamID steamLobbyId, CSteamID steamUserIdRecipient, CSteamID steamUserIdInitiator);
    internal delegate void LobbyChatUpdateMemberBannedCallbackDelegate(CSteamID steamLobbyId, CSteamID steamUserIdRecipient, CSteamID steamUserIdInitiator);

    internal static LobbyChatUpdateCallbackDelegate OnLobbyChatUpdate;
    internal static LobbyChatUpdateMemberEnteredCallbackDelegate OnLobbyChatUpdateMemberEntered;
    internal static LobbyChatUpdateMemberLeftCallbackDelegate OnLobbyChatUpdateMemberLeft;
    internal static LobbyChatUpdateMemberDisconnectedCallbackDelegate OnLobbyChatUpdateMemberDisconnected;
    internal static LobbyChatUpdateMemberKickedCallbackDelegate OnLobbyChatUpdateMemberKicked;
    internal static LobbyChatUpdateMemberBannedCallbackDelegate OnLobbyChatUpdateMemberBanned;

    private static void OnLobbyChatUpdateCallback(LobbyChatUpdate_t lobbyChatUpdate_t) {
        var steamLobbyIdAsUlong = lobbyChatUpdate_t.m_ulSteamIDLobby;
        var steamLobbyId = new CSteamID(steamLobbyIdAsUlong);
        var steamUserIdUserChangedAsUlong = lobbyChatUpdate_t.m_ulSteamIDUserChanged;
        var steamUserIdUserChanged = new CSteamID(steamUserIdUserChangedAsUlong);
        var steamUserIdMakingChangeAsUlong = lobbyChatUpdate_t.m_ulSteamIDMakingChange;
        var steamUserIdMakingChange = new CSteamID(steamUserIdMakingChangeAsUlong);
        var chatMemberStateChangeAsUint = lobbyChatUpdate_t.m_rgfChatMemberStateChange;
        var chatMemberStateChanged = (EChatMemberStateChange)chatMemberStateChangeAsUint;

        OnLobbyChatUpdate?.Invoke(steamLobbyId, steamUserIdUserChanged, steamUserIdMakingChange, chatMemberStateChanged);

        if ((chatMemberStateChanged & EChatMemberStateChange.k_EChatMemberStateChangeEntered) != 0)
            OnLobbyChatUpdateMemberEntered?.Invoke(steamLobbyId, steamUserIdUserChanged, steamUserIdMakingChange);

        if ((chatMemberStateChanged & EChatMemberStateChange.k_EChatMemberStateChangeLeft) != 0)
            OnLobbyChatUpdateMemberLeft?.Invoke(steamLobbyId, steamUserIdUserChanged, steamUserIdMakingChange);

        if ((chatMemberStateChanged & EChatMemberStateChange.k_EChatMemberStateChangeDisconnected) != 0)
            OnLobbyChatUpdateMemberDisconnected?.Invoke(steamLobbyId, steamUserIdUserChanged, steamUserIdMakingChange);

        if ((chatMemberStateChanged & EChatMemberStateChange.k_EChatMemberStateChangeKicked) != 0)
            OnLobbyChatUpdateMemberKicked?.Invoke(steamLobbyId, steamUserIdUserChanged, steamUserIdMakingChange);

        if ((chatMemberStateChanged & EChatMemberStateChange.k_EChatMemberStateChangeBanned) != 0)
            OnLobbyChatUpdateMemberBanned?.Invoke(steamLobbyId, steamUserIdUserChanged, steamUserIdMakingChange);
    }

    internal delegate void LobbyInviteCallbackDelegate(CSteamID steamUserIdInviter, CSteamID steamLobbyId, CSteamID steamGameId);
    internal static LobbyInviteCallbackDelegate OnLobbyInvite;

    private static void OnLobbyInviteCallback(LobbyInvite_t lobbyInvite_t) {
        var steamUserIdAsUlong = lobbyInvite_t.m_ulSteamIDUser;
        var steamUserId = new CSteamID(steamUserIdAsUlong);
        var steamLobbyIdAsUlong = lobbyInvite_t.m_ulSteamIDLobby;
        var steamLobbyId = new CSteamID(steamLobbyIdAsUlong);
        var steamGameIdAsUlong = lobbyInvite_t.m_ulGameID;
        var steamGameId = new CSteamID(steamGameIdAsUlong);

        OnLobbyInvite?.Invoke(steamUserId, steamLobbyId, steamGameId);
    }

    internal delegate void LobbyLeaveDelegate(CSteamID steamLobbyId);
    internal static LobbyLeaveDelegate OnLobbyLeave;

    internal static void OnLobbyLeaveManual(CSteamID steamLobbyId) {
        if (steamLobbyId == CSteamID.Nil)
            return;

        OnLobbyLeave?.Invoke(steamLobbyId);
    }
    
    internal delegate void LobbyMatchListCallResultDelegate(int lobbiesMatching, bool ioFailure);
    internal static LobbyMatchListCallResultDelegate OnLobbyMatchList;

    private static void OnLobbyMatchListCallResult(LobbyMatchList_t pCallback, bool bIOFailure) {
        int count = bIOFailure ? 0 : (int)pCallback.m_nLobbiesMatching;
        OnLobbyMatchList?.Invoke(count, bIOFailure);
    }

    internal delegate void LobbyChatMsgCallbackDelegate(CSteamID steamLobbyId, CSteamID steamUserId, string message);
    internal static LobbyChatMsgCallbackDelegate OnLobbyChatMsg;

    private static void OnLobbyChatMsgCallback(LobbyChatMsg_t lobbyChatMsg_t) {
        var steamLobbyIdAsUlong = lobbyChatMsg_t.m_ulSteamIDLobby;
        var steamLobbyId = new CSteamID(steamLobbyIdAsUlong);
        var steamUserIdAsUlong = lobbyChatMsg_t.m_ulSteamIDUser;
        var steamUserId = new CSteamID(steamUserIdAsUlong);
        var chatEntryTypeAsUint = lobbyChatMsg_t.m_eChatEntryType;
        var chatEntryType = (EChatEntryType)chatEntryTypeAsUint;
        var chatId = lobbyChatMsg_t.m_iChatID;

        var buffer = ArrayPool<byte>.Shared.Rent(4096); //may need to be pinned
        try {
            switch (chatEntryType) {
                case EChatEntryType.k_EChatEntryTypeChatMsg: {
                    var chatMessageSize = SteamMatchmaking.GetLobbyChatEntry(steamLobbyId, (int)chatId, out CSteamID tempSteamUserId, buffer, buffer.Length, out EChatEntryType tempChatEntryType);

                    var chatMessage = Encoding.UTF8.GetString(buffer, 0, chatMessageSize);

                    OnLobbyChatMsg?.Invoke(steamLobbyId, steamUserId, chatMessage);
                    break;
                }
                default:
                    break;
            }
        } finally {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}

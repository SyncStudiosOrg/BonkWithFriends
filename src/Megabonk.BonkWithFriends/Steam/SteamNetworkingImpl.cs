using Il2CppInterop.Runtime.Attributes;


using Steamworks;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Megabonk.BonkWithFriends.Steam;

internal static class SteamNetworkingImpl {
    private static Callback<SteamNetConnectionStatusChangedCallback_t> _steamNetConnectionStatusChangedCallback;

    private static Callback<SteamNetAuthenticationStatus_t> _steamNetAuthenticationStatusCallback;

    private static Callback<SteamRelayNetworkStatus_t> _steamRelayNetworkStatusCallback;

    internal static bool IsSetup { get; private set; }

    internal static void Setup() {
        SetupCallbacksAndCallResults();
        SetupSteamRelayNetworkAccess();
        SetupSteamAuthentication();
    }

    private static void SetupCallbacksAndCallResults() {
        _steamNetConnectionStatusChangedCallback = Callback<SteamNetConnectionStatusChangedCallback_t>.Create(OnSteamNetConnectionStatusChangedCallback);
        _steamNetAuthenticationStatusCallback = Callback<SteamNetAuthenticationStatus_t>.Create(OnSteamNetAuthenticationStatusCallback);
        _steamRelayNetworkStatusCallback = Callback<SteamRelayNetworkStatus_t>.Create(OnSteamRelayNetworkStatusCallback);

        IsSetup = true;
    }

    private static void SetupSteamRelayNetworkAccess() {
        SteamNetworkingUtils.InitRelayNetworkAccess();
    }

    private static void SetupSteamAuthentication() {
        _ = SteamNetworkingSockets.InitAuthentication();
    }

    internal static void Reset() {
        DisposeCallbacksAndCallResults();
    }

    private static void DisposeCallbacksAndCallResults() {
        _steamNetConnectionStatusChangedCallback?.Dispose();
        _steamNetAuthenticationStatusCallback?.Dispose();
        _steamRelayNetworkStatusCallback?.Dispose();

        IsSetup = false;
    }

    internal delegate void SteamNetConnectionStatusChangedCallbackDelegate(HSteamNetConnection connection, SteamNetConnectionInfo_t connectionInfo, ESteamNetworkingConnectionState oldState);
    internal delegate void SteamNetConnectionStatusChangedConnectionRequestCallbackDelegate(HSteamNetConnection connection, SteamNetConnectionInfo_t connectionInfo, ESteamNetworkingConnectionState oldState);
    internal delegate void SteamNetConnectionStatusChangedConnectionAcceptedCallbackDelegate(HSteamNetConnection connection, SteamNetConnectionInfo_t connectionInfo, ESteamNetworkingConnectionState oldState);
    internal delegate void SteamNetConnectionStatusChangedConnectionClosedOrRejectedCallbackDelegate(HSteamNetConnection connection, SteamNetConnectionInfo_t connectionInfo, ESteamNetworkingConnectionState oldState);
    internal delegate void SteamNetConnectionStatusChangedConnectionProblemCallbackDelegate(HSteamNetConnection connection, SteamNetConnectionInfo_t connectionInfo, ESteamNetworkingConnectionState oldState);

    internal static SteamNetConnectionStatusChangedCallbackDelegate OnSteamNetConnectionStatusChanged;
    internal static SteamNetConnectionStatusChangedConnectionRequestCallbackDelegate OnSteamNetConnectionStatusChangedConnectionRequest;
    internal static SteamNetConnectionStatusChangedConnectionAcceptedCallbackDelegate OnSteamNetConnectionStatusChangedConnectionAccepted;
    internal static SteamNetConnectionStatusChangedConnectionClosedOrRejectedCallbackDelegate OnSteamNetConnectionStatusChangedConnectionClosedOrRejected;
    internal static SteamNetConnectionStatusChangedConnectionProblemCallbackDelegate OnSteamNetConnectionStatusChangedConnectionProblem;

    private static void OnSteamNetConnectionStatusChangedCallback(SteamNetConnectionStatusChangedCallback_t steamNetConnectionStatusChangedCallback_t) {
        var steamNetConnectionHandle = steamNetConnectionStatusChangedCallback_t.m_hConn;
        var steamNetConnectionInfo = steamNetConnectionStatusChangedCallback_t.m_info;
        var oldSteamNetworkingConnectionState = steamNetConnectionStatusChangedCallback_t.m_eOldState;

        var steamNetworkingIdentity = steamNetConnectionInfo.m_identityRemote;
        var steamListenSocketHandle = steamNetConnectionInfo.m_hListenSocket;
        var newSteamNetworkingConnectionState = steamNetConnectionInfo.m_eState;

        ModLogger.Msg($"{nameof(OnSteamNetConnectionStatusChangedCallback)} | Old: {oldSteamNetworkingConnectionState}, New: {newSteamNetworkingConnectionState}, CH: {steamNetConnectionHandle}, LSH: {steamListenSocketHandle}, Id: {steamNetworkingIdentity}");
        OnSteamNetConnectionStatusChanged?.Invoke(steamNetConnectionHandle, steamNetConnectionInfo, oldSteamNetworkingConnectionState);

        if (oldSteamNetworkingConnectionState == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_None
            && newSteamNetworkingConnectionState == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connecting
            && steamListenSocketHandle != HSteamListenSocket.Invalid) {
            ModLogger.Msg($"{nameof(OnSteamNetConnectionStatusChangedConnectionRequest)}");
            OnSteamNetConnectionStatusChangedConnectionRequest?.Invoke(steamNetConnectionHandle, steamNetConnectionInfo, oldSteamNetworkingConnectionState);
        } else if (oldSteamNetworkingConnectionState == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connecting
            && (newSteamNetworkingConnectionState == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connected
            || newSteamNetworkingConnectionState == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_FindingRoute)
            && steamListenSocketHandle == HSteamListenSocket.Invalid) {
            ModLogger.Msg($"{nameof(OnSteamNetConnectionStatusChangedConnectionAccepted)}");
            OnSteamNetConnectionStatusChangedConnectionAccepted?.Invoke(steamNetConnectionHandle, steamNetConnectionInfo, oldSteamNetworkingConnectionState);
        } else if ((oldSteamNetworkingConnectionState == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connecting
            || oldSteamNetworkingConnectionState == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connected)
            && newSteamNetworkingConnectionState == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ClosedByPeer) {
            ModLogger.Msg($"{nameof(OnSteamNetConnectionStatusChangedConnectionClosedOrRejected)}");
            OnSteamNetConnectionStatusChangedConnectionClosedOrRejected?.Invoke(steamNetConnectionHandle, steamNetConnectionInfo, oldSteamNetworkingConnectionState);
        } else if ((oldSteamNetworkingConnectionState == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connecting
            || oldSteamNetworkingConnectionState == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connected)
            && newSteamNetworkingConnectionState == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ProblemDetectedLocally) {
            ModLogger.Msg($"{nameof(OnSteamNetConnectionStatusChangedConnectionProblem)}");
            OnSteamNetConnectionStatusChangedConnectionProblem?.Invoke(steamNetConnectionHandle, steamNetConnectionInfo, oldSteamNetworkingConnectionState);
        }
    }

    internal delegate void SteamNetAuthenticationStatusCallbackDelegate(ESteamNetworkingAvailability flags, string debugMessage);
    internal delegate void SteamNetAuthenticationStatusCurrentCallbackDelegate();

    internal static SteamNetAuthenticationStatusCallbackDelegate OnSteamNetAuthenticationStatus;
    internal static SteamNetAuthenticationStatusCurrentCallbackDelegate OnSteamNetAuthenticationStatusCurrent;

    private static void OnSteamNetAuthenticationStatusCallback(SteamNetAuthenticationStatus_t steamNetAuthenticationStatus_t) {
        var steamNetworkingAvailability = steamNetAuthenticationStatus_t.m_eAvail;
        var debugMessage = steamNetAuthenticationStatus_t.m_debugMsg;

        OnSteamNetAuthenticationStatus?.Invoke(steamNetworkingAvailability, debugMessage);

        switch (steamNetworkingAvailability) {
            case ESteamNetworkingAvailability.k_ESteamNetworkingAvailability_Current:
                OnSteamNetAuthenticationStatusCurrent?.Invoke();
                break;
            default:
                break;
        }
    }

    internal delegate void SteamRelayNetworkStatusCallbackDelegate(ESteamNetworkingAvailability availability, bool pingMeasurementInProgress, ESteamNetworkingAvailability networkConfigAvailability, ESteamNetworkingAvailability anyRelayAvailability, string debugMessage);
    internal delegate void SteamRelayNetworkStatusCurrentCallbackDelegate();

    internal static SteamRelayNetworkStatusCallbackDelegate OnSteamRelayNetworkStatus;
    internal static SteamRelayNetworkStatusCurrentCallbackDelegate OnSteamRelayNetworkStatusCurrent;

    private static void OnSteamRelayNetworkStatusCallback(SteamRelayNetworkStatus_t steamRelayNetworkStatus_t) {
        var availability = steamRelayNetworkStatus_t.m_eAvail;
        var pingMeasurementInProgressAsInt = steamRelayNetworkStatus_t.m_bPingMeasurementInProgress;
        var pingMeasurementInProgress = pingMeasurementInProgressAsInt != 0;
        var networkConfigAvailability = steamRelayNetworkStatus_t.m_eAvailNetworkConfig;
        var anyRelayAvailability = steamRelayNetworkStatus_t.m_eAvailAnyRelay;
        var debugMessage = steamRelayNetworkStatus_t.m_debugMsg;

        OnSteamRelayNetworkStatus?.Invoke(availability, pingMeasurementInProgress, networkConfigAvailability, anyRelayAvailability, debugMessage);

        if (availability == ESteamNetworkingAvailability.k_ESteamNetworkingAvailability_Current
            && networkConfigAvailability == ESteamNetworkingAvailability.k_ESteamNetworkingAvailability_Current
            && anyRelayAvailability == ESteamNetworkingAvailability.k_ESteamNetworkingAvailability_Current)
            OnSteamRelayNetworkStatusCurrent?.Invoke();
    }
}

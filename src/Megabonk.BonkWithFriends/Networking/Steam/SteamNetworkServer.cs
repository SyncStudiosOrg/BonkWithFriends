using Megabonk.BonkWithFriends.Debug.UI;
using Megabonk.BonkWithFriends.IO;
using Megabonk.BonkWithFriends.Networking.Messages;
using Megabonk.BonkWithFriends.Networking.Messages.Client;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Managers.World;
using Megabonk.BonkWithFriends.Steam;
using Steamworks;
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Networking.Steam;

internal sealed partial class SteamNetworkServer : IDisposable, IAsyncDisposable {
    internal const int VirtualPort = 0;

    private const int SteamNetworkMessageBufferSize = 512;
    private const int MaxNetworkReadsPerFrame = 4;
    private const int MaxNetworkWritesPerFrame = 4;

    private const double SendRate = 1d / 60d;

    private const float KeepAliveInterval = 5f;

    internal static SteamNetworkServer Instance;

    private object _syncRoot = new object();
    private bool _disposedValue;

    private bool _netAuthenticationStatusCurrent;
    private bool _relayNetworkAccessStatusCurrent;

    private HSteamListenSocket _steamListenSocketHandle;
    private HSteamNetPollGroup _steamNetPollGroupHandle;

    private Dictionary<CSteamID, HSteamNetConnection> _connections;
    private Dictionary<HSteamNetConnection, HSteamNetPollGroup> _connectionPollGroup;

    private IntPtr[] _steamNetworkMessageReceiveBuffer;
    private IntPtr[] _steamNetworkMessageSendBuffer;
    private long[] _steamNetworkMessageSendResults;

    private NetworkSendQueue _steamNetworkMessageSendQueue;
    private int _pendingReceiveCount;
    private int _receiveCursor;
    private long _receiveStarted;
    private double _receiveBudgetMs = SteamNetworkTuning.ReceiveBudgetMs;

    // Work from background threads that has to run on the main thread. Update() runs it.
    private readonly ConcurrentQueue<Action> _mainThreadActions = new();

    private NetworkMessageDispatcher _networkMessageDispatcher;

    private double _lastSendTime;

    private long _nextSendFailureLogTick;
    private int _suppressedSendFailures;

    private float _keepAliveTimer = KeepAliveInterval;

    internal ServerReadyToListenDelegate OnReadyToListen;

    internal bool IsListening { get; private set; }

    internal bool SafeRW { get; private set; }

    internal SteamNetworkServerState State { get; private set; }

    // Ping to a client in ms, for the party HUD.
    internal bool TryGetPing(CSteamID steamUserId, out int ping) {
        ping = 0;
        if (_connections == null || !_connections.TryGetValue(steamUserId, out var connection) ||
            connection == HSteamNetConnection.Invalid)
            return false;
        return SteamNetworkPing.TryGet(connection, out ping);
    }

    internal SteamNetworkServer(bool safeReadingAndWriting = true) {
        if (Instance != null) {
            throw new InvalidOperationException();
        }

        Instance = this;

        _connections = new Dictionary<CSteamID, HSteamNetConnection>(SteamNetworkLobbyManager.MaxPlayers);
        _connectionPollGroup = new Dictionary<HSteamNetConnection, HSteamNetPollGroup>(SteamNetworkLobbyManager.MaxPlayers);

        _steamNetworkMessageReceiveBuffer = new IntPtr[SteamNetworkMessageBufferSize];
        _steamNetworkMessageSendBuffer = new IntPtr[SteamNetworkMessageBufferSize];
        _steamNetworkMessageSendResults = new long[SteamNetworkMessageBufferSize];

        _steamNetworkMessageSendQueue = new NetworkSendQueue();

        _networkMessageDispatcher = new NetworkMessageDispatcher(true);

        SafeRW = safeReadingAndWriting;

        Setup();

        CheckSteamNetworkStatus();
    }

    private void Setup() {
        SubscribeToCallbacksAndCallResults();
    }

    private void SubscribeToCallbacksAndCallResults() {
        SteamNetworkingImpl.OnSteamNetAuthenticationStatusCurrent += OnSteamNetAuthenticationStatusCurrent;
        SteamNetworkingImpl.OnSteamRelayNetworkStatusCurrent += OnSteamRelayNetworkStatusCurrent;
        SteamNetworkingImpl.OnSteamNetConnectionStatusChangedConnectionRequest += OnSteamNetConnectionStatusChangedConnectionRequest;
        SteamNetworkingImpl.OnSteamNetConnectionStatusChangedConnectionClosedOrRejected += OnSteamNetConnectionStatusChangedConnectionClosedOrRejected;
        SteamNetworkingImpl.OnSteamNetConnectionStatusChangedConnectionProblem += OnSteamNetConnectionStatusChangedConnectionProblem;
    }

    private void CheckSteamNetworkStatus() {
        var eSteamNetworkingAvailabilityRelay = SteamNetworkingUtils.GetRelayNetworkStatus(out var steamRelayNetworkStatus);
        if (eSteamNetworkingAvailabilityRelay == ESteamNetworkingAvailability.k_ESteamNetworkingAvailability_Current)
            OnSteamRelayNetworkStatusCurrent();

        var eSteamNetworkingAvailabilityAuthentication = SteamNetworkingSockets.GetAuthenticationStatus(out var steamNetAuthenticationStatus);
        if (eSteamNetworkingAvailabilityAuthentication == ESteamNetworkingAvailability.k_ESteamNetworkingAvailability_Current)
            OnSteamNetAuthenticationStatusCurrent();

        if (!_relayNetworkAccessStatusCurrent || !_netAuthenticationStatusCurrent)
            Task.Run(CheckSteamNetworkStatusAsync);
    }

    private async ValueTask CheckSteamNetworkStatusAsync() {
        ESteamNetworkingAvailability eSteamNetworkingAvailabilityRelay = ESteamNetworkingAvailability.k_ESteamNetworkingAvailability_Unknown;
        ESteamNetworkingAvailability eSteamNetworkingAvailabilityAuthentication = ESteamNetworkingAvailability.k_ESteamNetworkingAvailability_Unknown;

        while ((eSteamNetworkingAvailabilityRelay = SteamNetworkingUtils.GetRelayNetworkStatus(out _)) != ESteamNetworkingAvailability.k_ESteamNetworkingAvailability_Current
            || (eSteamNetworkingAvailabilityAuthentication = SteamNetworkingSockets.GetAuthenticationStatus(out _)) != ESteamNetworkingAvailability.k_ESteamNetworkingAvailability_Current) {
            await Task.Delay(TimeSpan.FromMilliseconds(100)).ConfigureAwait(false);
        }

        // We're on a worker thread here and the OnReadyToListen handlers touch Unity, so let
        // Update() run it. Setting a SynchronizationContext on this thread wouldn't help.
        _mainThreadActions.Enqueue(() => {
            OnSteamRelayNetworkStatusCurrent();
            OnSteamNetAuthenticationStatusCurrent();

            OnReadyToListen?.Invoke();
        });
    }

    private bool IsReadyToListen() => _netAuthenticationStatusCurrent && _relayNetworkAccessStatusCurrent;

    internal void StartListening() {
        if (!IsReadyToListen()) {
            ModLogger.Error($"[{nameof(StartListening)}] Not ready to listen!");
            return;
        }

        lock (_syncRoot) {
            SteamNetworkTuning.Apply();
            var steamNetworkingConfigValues = Array.Empty<SteamNetworkingConfigValue_t>();
            _steamListenSocketHandle = SteamNetworkingSockets.CreateListenSocketP2P(VirtualPort, steamNetworkingConfigValues.Length, steamNetworkingConfigValues);
            if (_steamListenSocketHandle == HSteamListenSocket.Invalid) {
                ModLogger.Error($"[{nameof(StartListening)}] Steam listen socket handle invalid!");
                return;
            }

            _steamNetPollGroupHandle = SteamNetworkingSockets.CreatePollGroup();
            if (_steamNetPollGroupHandle == HSteamNetPollGroup.Invalid) {
                ModLogger.Error($"[{nameof(StartListening)}] Steam poll group handle invalid!");
                return;
            }
        }

        IsListening = true;

        ModLogger.Diag($"[Connection] Host is listening for peers; virtualPort={VirtualPort}, listenSocket={_steamListenSocketHandle}, pollGroup={_steamNetPollGroupHandle}.");
    }

    private void OnSteamNetAuthenticationStatusCurrent() {
        if (_netAuthenticationStatusCurrent)
            return;

        ModLogger.Msg($"{nameof(OnSteamNetAuthenticationStatusCurrent)}");

        _netAuthenticationStatusCurrent = true;
    }

    private void OnSteamRelayNetworkStatusCurrent() {
        if (_relayNetworkAccessStatusCurrent)
            return;

        ModLogger.Msg($"{nameof(OnSteamRelayNetworkStatusCurrent)}");

        _relayNetworkAccessStatusCurrent = true;
    }

    private void OnSteamNetConnectionStatusChangedConnectionRequest(HSteamNetConnection connection, SteamNetConnectionInfo_t connectionInfo, ESteamNetworkingConnectionState oldState) {
        if (!IsListening || connection == HSteamNetConnection.Invalid) {
            SteamNetworkingSockets.CloseConnection(connection, 0, string.Empty, true);
            return;
        }

        var steamUserId = CSteamID.Nil;
        var steamNetworkingIdentity = connectionInfo.m_identityRemote;
        var eSteamNetworkingIdentityType = steamNetworkingIdentity.m_eType;
        switch (eSteamNetworkingIdentityType) {
            case ESteamNetworkingIdentityType.k_ESteamNetworkingIdentityType_SteamID:
                steamUserId = steamNetworkingIdentity.GetSteamID();
                break;
            default:
                SteamNetworkingSockets.CloseConnection(connection, 0, string.Empty, true);
                throw new ArgumentException(nameof(steamNetworkingIdentity));
        }

        if (steamUserId == CSteamID.Nil) {
            SteamNetworkingSockets.CloseConnection(connection, 0, string.Empty, true);
            ModLogger.Error($"[{nameof(OnSteamNetConnectionStatusChangedConnectionRequest)}] Steam user id null!");
            return;
        }

        var steamManager = BWFSteamManager.Instance;
        var lobby = steamManager.Lobby;
        if (!lobby.HasMember(steamUserId)) {
            SteamNetworkingSockets.CloseConnection(connection, 0, string.Empty, true);
            ModLogger.Error($"[{nameof(OnSteamNetConnectionStatusChangedConnectionRequest)}] Attempted connection is not from a member in our lobby!");
            return;
        }

        var eResult = SteamNetworkingSockets.AcceptConnection(connection);
        switch (eResult) {
            case EResult.k_EResultInvalidParam:
            case EResult.k_EResultInvalidState:
                SteamNetworkingSockets.CloseConnection(connection, 0, string.Empty, true);
                ModLogger.Error($"[{nameof(OnSteamNetConnectionStatusChangedConnectionRequest)}] Steam connection handle invalid!");
                return;
            default:
                break;
        }

        lock (_syncRoot) {
            _connections[steamUserId] = connection;

            if (!SteamNetworkingSockets.SetConnectionPollGroup(connection, _steamNetPollGroupHandle)) {
                ModLogger.Error($"[{nameof(OnSteamNetConnectionStatusChangedConnectionRequest)}] Steam connection or poll group handle invalid!");
                return;
            }

            _connectionPollGroup[connection] = _steamNetPollGroupHandle;
        }

        ModLogger.Diag($"[Connection] Host accepted peer; player={steamUserId}, connection={connection}, connectedPeers={_connections.Count}.");
    }

    private void OnSteamNetConnectionStatusChangedConnectionClosedOrRejected(HSteamNetConnection connection, SteamNetConnectionInfo_t connectionInfo, ESteamNetworkingConnectionState oldState) {
        if (!IsListening || connection == HSteamNetConnection.Invalid) {
            SteamNetworkingSockets.CloseConnection(connection, 0, string.Empty, true);
            return;
        }

        ModLogger.Diag($"[Connection] host received peer closure/rejection; connection={connection}, previousState={oldState}, currentState={connectionInfo.m_eState}, reasonCode={connectionInfo.m_eEndReason}, reason={connectionInfo.m_szEndDebug}.");

        var steamUserId = CSteamID.Nil;
        var steamNetworkingIdentity = connectionInfo.m_identityRemote;
        var eSteamNetworkingIdentityType = steamNetworkingIdentity.m_eType;
        switch (eSteamNetworkingIdentityType) {
            case ESteamNetworkingIdentityType.k_ESteamNetworkingIdentityType_SteamID:
                steamUserId = steamNetworkingIdentity.GetSteamID();
                break;
            default:
                SteamNetworkingSockets.CloseConnection(connection, 0, string.Empty, true);
                throw new ArgumentException(nameof(steamNetworkingIdentity));
        }

        if (steamUserId == CSteamID.Nil) {
            SteamNetworkingSockets.CloseConnection(connection, 0, string.Empty, true);
            ModLogger.Error($"[{nameof(OnSteamNetConnectionStatusChangedConnectionClosedOrRejected)}] Steam user id null!");
            return;
        }

        lock (_syncRoot) {
            if (_connectionPollGroup.TryGetValue(connection, out var steamNetPollGroupHandle)) {
                if (SteamNetworkingSockets.SetConnectionPollGroup(connection, HSteamNetPollGroup.Invalid)) {
                    if (!_connectionPollGroup.Remove(connection))
                        ModLogger.Error($"[{nameof(OnSteamNetConnectionStatusChangedConnectionClosedOrRejected)}] Unable to unassign connection from poll group!");
                }
            }

            if (TryFindConnectionOwner(connection, out CSteamID ownerId)) {
                _steamNetworkMessageSendQueue.RemoveConnection(connection);
                if (!_connections.Remove(ownerId))
                    ModLogger.Error($"[{nameof(OnSteamNetConnectionStatusChangedConnectionClosedOrRejected)}] Unable to remove connection!");

                SteamNetworkingSockets.CloseConnection(connection, 0, string.Empty, true);

                ModLogger.Msg($"[{nameof(OnSteamNetConnectionStatusChangedConnectionClosedOrRejected)}] Closed p2p connection with {steamUserId}");
            }
        }
    }

    private void OnSteamNetConnectionStatusChangedConnectionProblem(HSteamNetConnection connection, SteamNetConnectionInfo_t connectionInfo, ESteamNetworkingConnectionState oldState) {
        if (!IsListening || connection == HSteamNetConnection.Invalid) {
            SteamNetworkingSockets.CloseConnection(connection, 0, string.Empty, true);
            return;
        }

        ModLogger.Diag($"[Connection] host received transport failure; connection={connection}, previousState={oldState}, currentState={connectionInfo.m_eState}, reasonCode={connectionInfo.m_eEndReason}, reason={connectionInfo.m_szEndDebug}.");

        var steamUserId = CSteamID.Nil;
        var steamNetworkingIdentity = connectionInfo.m_identityRemote;
        var eSteamNetworkingIdentityType = steamNetworkingIdentity.m_eType;
        switch (eSteamNetworkingIdentityType) {
            case ESteamNetworkingIdentityType.k_ESteamNetworkingIdentityType_SteamID:
                steamUserId = steamNetworkingIdentity.GetSteamID();
                break;
            default:
                SteamNetworkingSockets.CloseConnection(connection, 0, string.Empty, true);
                throw new ArgumentException(nameof(steamNetworkingIdentity));
        }

        if (steamUserId == CSteamID.Nil) {
            SteamNetworkingSockets.CloseConnection(connection, 0, string.Empty, true);
            ModLogger.Error($"[{nameof(OnSteamNetConnectionStatusChangedConnectionProblem)}] Steam user id null!");
            return;
        }

        lock (_syncRoot) {
            if (_connectionPollGroup.TryGetValue(connection, out var steamNetPollGroupHandle)) {
                if (SteamNetworkingSockets.SetConnectionPollGroup(connection, HSteamNetPollGroup.Invalid)) {
                    if (!_connectionPollGroup.Remove(connection))
                        ModLogger.Error($"[{nameof(OnSteamNetConnectionStatusChangedConnectionProblem)}] Unable to unassign connection from poll group!");
                }
            }

            if (TryFindConnectionOwner(connection, out CSteamID ownerId)) {
                _steamNetworkMessageSendQueue.RemoveConnection(connection);
                if (!_connections.Remove(ownerId))
                    ModLogger.Error($"[{nameof(OnSteamNetConnectionStatusChangedConnectionProblem)}] Unable to remove connection!");

                SteamNetworkingSockets.CloseConnection(connection, 0, string.Empty, true);

                ModLogger.Msg($"[{nameof(OnSteamNetConnectionStatusChangedConnectionProblem)}] Closed p2p connection with {steamUserId}");
            }
        }
    }

    internal void FixedUpdate(float fixedDeltaTime, double fixedTimeAsDouble) {

    }

    internal void Update(float deltaTime, double timeAsDouble) {
        // Do this before checking if we're listening, since this is what starts it.
        while (_mainThreadActions.TryDequeue(out var mainThreadAction))
            mainThreadAction();

        if (_steamListenSocketHandle == HSteamListenSocket.Invalid || _steamNetPollGroupHandle == HSteamNetPollGroup.Invalid || !IsListening)
            return;

        // Messages left over from last frame mean we're behind, so take more time to catch up.
        _receiveBudgetMs = _receiveCursor < _pendingReceiveCount
            ? SteamNetworkTuning.CatchUpReceiveBudgetMs : SteamNetworkTuning.ReceiveBudgetMs;
        _receiveStarted = Stopwatch.GetTimestamp();
        for (int reads = 0; reads < MaxNetworkReadsPerFrame; reads++) {
            if (_receiveCursor >= _pendingReceiveCount) {
                _receiveCursor = 0;
                _pendingReceiveCount = SteamNetworkingSockets.ReceiveMessagesOnPollGroup(_steamNetPollGroupHandle, _steamNetworkMessageReceiveBuffer, _steamNetworkMessageReceiveBuffer.Length);
                if (_pendingReceiveCount <= 0) break;
            }
            if (SafeRW) SafeUpdate(_pendingReceiveCount);
            else UnsafeUpdate(_pendingReceiveCount);
            if ((Stopwatch.GetTimestamp() - _receiveStarted) * 1000d / Stopwatch.Frequency >= _receiveBudgetMs) break;
        }

        // Real time, so a paused game doesn't stop the network.
        double sendNow = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        if (sendNow - _lastSendTime > SendRate) {
            long sendStarted = Stopwatch.GetTimestamp();
            int sent = 0;
            while (sent < _steamNetworkMessageSendBuffer.Length
                && (Stopwatch.GetTimestamp() - sendStarted) * 1000d / Stopwatch.Frequency < 2d
                && _steamNetworkMessageSendQueue.TryDequeue(out var outgoing)) {
                bool retry = false;
                try {
                    retry = SafeSend(outgoing, sent);
                } catch (Exception ex) {
                    ModLogger.Error($"[NetworkSend] Failed to send {outgoing.Type} to {outgoing.SteamUserId}.", ex);
                    if ((outgoing.SendFlags & MessageSendFlags.Reliable) != 0)
                        _steamNetworkMessageSendQueue.FailConnection(outgoing, "reliable send exception");
                } finally {
                    if (retry) _steamNetworkMessageSendQueue.Retry(outgoing);
                    else outgoing.Dispose();
                }
                sent++;
            }
            if (sent > 0) FlushSentConnections();
            _lastSendTime = sendNow;
        }

        // The client leaves the lobby when it sees this, and that cleans up the rest.
        while (_steamNetworkMessageSendQueue.TryTakeFailed(out var failedUser, out var failedConnection)) {
            if (_connections.TryGetValue(failedUser, out var current) && current == failedConnection)
                DisconnectClient(failedUser, "Network failure");
        }

        _keepAliveTimer -= deltaTime;
        if (_keepAliveTimer <= 0) {
            BroadcastMessage(new KeepAliveMessage());
            _keepAliveTimer = KeepAliveInterval;
        }
    }

    private void FlushSentConnections() {
        lock (_syncRoot) {
            foreach (var connection in _connections.Values)
                SteamNetworkingSockets.FlushMessagesOnConnection(connection);
        }
    }

    private unsafe bool SafeSend(SteamNetworkMessage steamNetworkMessage, int sentMessages) {
        // The player may have reconnected since this was queued.
        lock (_syncRoot) {
            if (!_connections.TryGetValue(steamNetworkMessage.SteamUserId, out var currentConnection)
                || currentConnection != steamNetworkMessage.SteamNetConnectionHandle)
                return false;
        }

        var buffer = steamNetworkMessage.GetBuffer();
        var bufferLength = steamNetworkMessage.GetLength();
        if (bufferLength >= int.MaxValue)
            throw new InvalidOperationException();

        var steamNetConnectionHandle = steamNetworkMessage.SteamNetConnectionHandle;
        // Let Steam collect the messages. FlushSentConnections sends them all at the end of the
        // tick.
        var sendFlags = (int)(steamNetworkMessage.SendFlags & ~MessageSendFlags.NoNagle);

        EResult sendResult;
        fixed (byte* data = buffer) {
            sendResult = SteamNetworkingSockets.SendMessageToConnection(steamNetConnectionHandle, (IntPtr)data, (uint)bufferLength, sendFlags, out _);
        }

        if (sendResult != EResult.k_EResultOK) {
            // With NoDelay, Steam may drop it if it can't be sent right now.
            if (sendResult == EResult.k_EResultIgnored
                && (steamNetworkMessage.SendFlags & MessageSendFlags.NoDelay) != 0)
                return false;
            LogSendFailureThrottled(sendResult, steamNetworkMessage);
            if (sendResult == EResult.k_EResultLimitExceeded) return true;
            if ((steamNetworkMessage.SendFlags & MessageSendFlags.Reliable) != 0)
                _steamNetworkMessageSendQueue.FailConnection(steamNetworkMessage, "reliable send failed: " + sendResult);
            return false;
        }

        NetProfiler.TrackMessageSent((ushort)steamNetworkMessage.Type, (int)bufferLength);
        _steamNetworkMessageSendQueue.Accepted(steamNetworkMessage);

        return false;
    }

    private void ReleasePendingReceives() {
        for (int i = 0; i < _steamNetworkMessageReceiveBuffer.Length; i++) {
            if (_steamNetworkMessageReceiveBuffer[i] == IntPtr.Zero) continue;
            SteamNetworkingMessage_t.Release(_steamNetworkMessageReceiveBuffer[i]);
            _steamNetworkMessageReceiveBuffer[i] = IntPtr.Zero;
        }
        _pendingReceiveCount = _receiveCursor = 0;
    }

    // A dead connection would log 60 times a second, so log once per second with a count.
    private void LogSendFailureThrottled(EResult sendResult, SteamNetworkMessage steamNetworkMessage) {
        var now = Environment.TickCount64;
        if (now < _nextSendFailureLogTick) {
            _suppressedSendFailures++;
            return;
        }

        _nextSendFailureLogTick = now + 1000;
        var suppressed = _suppressedSendFailures;
        _suppressedSendFailures = 0;

        ModLogger.Error(
            $"[{nameof(SafeSend)}] Send failed: {sendResult} " +
            $"(Type: {steamNetworkMessage.Type}, To: {steamNetworkMessage.SteamUserId}, Size: {steamNetworkMessage.GetLength()})" +
            (suppressed > 0 ? $" (+{suppressed} more in the last second)" : string.Empty)
        );
    }

    private bool TryFindConnectionOwner(HSteamNetConnection connection, out CSteamID ownerId) {
        ownerId = CSteamID.Nil;
        foreach (var pair in _connections) {
            if (pair.Value != connection) continue;
            ownerId = pair.Key;
            return true;
        }
        return false;
    }

    // Copies the ids of connected players to dst. Don't use the lobby members for this: they can
    // include someone who left or never connected.
    internal void FillConnectedUserIds(List<CSteamID> dst) {
        if (dst == null) throw new ArgumentNullException(nameof(dst));
        lock (_syncRoot) {
            dst.Clear();
            foreach (var userId in _connections.Keys)
                dst.Add(userId);
        }
    }

    internal int ConnectedPeerCount {
        get {
            lock (_syncRoot) {
                return _connections.Count;
            }
        }
    }

    internal void LateUpdate(float deltaTime, double timeAsDouble) {

    }

    private unsafe void SafeUpdate(int receivedMessages) {
        for (int i = _receiveCursor; i < receivedMessages; i++) {
            if (_disposedValue || (Stopwatch.GetTimestamp() - _receiveStarted) * 1000d / Stopwatch.Frequency >= _receiveBudgetMs) break;
            var steamNetworkBufferedMessage = _steamNetworkMessageReceiveBuffer[i];
            if (steamNetworkBufferedMessage == IntPtr.Zero) { _receiveCursor = i + 1; continue; }

            var message = Unsafe.ReadUnaligned<SteamNetworkingMessage_t>(steamNetworkBufferedMessage.ToPointer());
            _steamNetworkMessageReceiveBuffer[i] = IntPtr.Zero;
            _receiveCursor = i + 1;
            try {
                using var steamNetworkMessage = SteamNetworkMessage.Rent(message, SafeRW);
                NetProfiler.TrackMessageReceived((ushort)steamNetworkMessage.Type, message.m_cbSize);
                _networkMessageDispatcher.Dispatch(steamNetworkMessage);
            } finally {
                SteamNetworkingMessage_t.Release(steamNetworkBufferedMessage);

            }
        }
    }

    private unsafe void UnsafeUpdate(int receivedMessages) {
        for (int i = _receiveCursor; i < receivedMessages; i++) {
            if (_disposedValue || (Stopwatch.GetTimestamp() - _receiveStarted) * 1000d / Stopwatch.Frequency >= _receiveBudgetMs) break;
            var steamNetworkBufferedMessage = _steamNetworkMessageReceiveBuffer[i];
            if (steamNetworkBufferedMessage == IntPtr.Zero) { _receiveCursor = i + 1; continue; }

            var message = Unsafe.ReadUnaligned<SteamNetworkingMessage_t>(steamNetworkBufferedMessage.ToPointer());
            _steamNetworkMessageReceiveBuffer[i] = IntPtr.Zero;
            _receiveCursor = i + 1;
            try {
                using var steamNetworkMessage = SteamNetworkMessage.Rent(message, SafeRW);
                NetProfiler.TrackMessageReceived((ushort)steamNetworkMessage.Type, message.m_cbSize);
                _networkMessageDispatcher.Dispatch(steamNetworkMessage);
            } finally {
                SteamNetworkingMessage_t.Release(steamNetworkBufferedMessage);

            }
        }
    }

    [NetworkMessageHandler(MessageType.KeepAlive)]
    private void HandleKeepAlive(SteamNetworkMessage steamNetworkMessage) {
        ModLogger.Msg($"{nameof(SteamNetworkServer)}.{nameof(HandleKeepAlive)}");
    }

    [NetworkMessageHandler(MessageType.ClientIntroduce)]
    private void HandleClientIntroduce(SteamNetworkMessage steamNetworkMessage) {
        var msg = steamNetworkMessage.Deserialize<ClientIntroduceMessage>();
        var newPlayerId = steamNetworkMessage.SteamUserId;

        ModLogger.Msg($"[Server] Client {newPlayerId} introduced with character {msg.Character}.");

        var joinedMessage = new PlayerJoinedMessage {
            Character = msg.Character
        };
        BroadcastMessageExcept(joinedMessage, newPlayerId);

        var welcomeMessage = new HostWelcomeMessage();
        var lobby = BWFSteamManager.Instance.Lobby;
        if (lobby != null) {
            foreach (var member in lobby.Members) {
                if (member.UserId == newPlayerId) continue; // not in their own welcome list
                welcomeMessage.ExistingPlayers.Add(new HostWelcomeMessage.PlayerInfo {
                    SteamUserId = member.UserId.m_SteamID,
                    Character = (int)member.Character
                });
            }
        }
        SendMessage(welcomeMessage, newPlayerId);
    }

    [NetworkMessageHandler(MessageType.PrefabReady)]
    private void HandleClientPrefabsReady(SteamNetworkMessage steamNetworkMessage) {
        var clientId = steamNetworkMessage.SteamUserId;
        var ctx = Managers.MatchContext.Current;
        if (ctx == null)
            return;

        // Send this client the full world for the current round. It waits for this before it
        // reports ready, so send it even if it's empty.
        int round = ctx.SpawnSync.CurrentSyncId;
        ModLogger.Msg($"[Server] Client {clientId} prefabs ready — queuing world snapshot (round {round}).");
        // Waits if our floor isn't done, so they get everything.
        ctx.SpawnedObjects.RequestWorldSnapshot(clientId, round);
    }

    [NetworkMessageHandler(MessageType.Chat)]
    private void HandleChatMessage(SteamNetworkMessage steamNetworkMessage) {
        var msg = steamNetworkMessage.Deserialize<Networking.Messages.Shared.ChatMessage>();
        var senderSteamId = steamNetworkMessage.SteamUserId;

        ModLogger.Msg($"[Server] Chat from {senderSteamId.m_SteamID}: {msg.Text}");

        // Not to the sender, they already show it.
        msg.SenderSteamId = senderSteamId.m_SteamID;
        BroadcastMessageExcept(msg, senderSteamId);

        UI.Chat.ChatWindowUi.Instance?.AddMessage(senderSteamId.m_SteamID, msg.Text);
    }

    internal void DisconnectClient(CSteamID steamUserId, string reason = "Disconnected by server") {
        lock (_syncRoot) {
            if (!_connections.TryGetValue(steamUserId, out var connection)) {
                ModLogger.Warning($"[DisconnectClient] Client {steamUserId} not found in connections");
                return;
            }

            if (connection == HSteamNetConnection.Invalid) {
                ModLogger.Warning($"[DisconnectClient] Invalid connection handle for {steamUserId}");
                return;
            }

            if (_connectionPollGroup.TryGetValue(connection, out _)) {
                SteamNetworkingSockets.SetConnectionPollGroup(connection, HSteamNetPollGroup.Invalid);
                _connectionPollGroup.Remove(connection);
            }

            _steamNetworkMessageSendQueue.RemoveConnection(connection);
            _connections.Remove(steamUserId);

            SteamNetworkingSockets.CloseConnection(connection, 0, reason, false);

            ModLogger.Msg($"[DisconnectClient] Disconnected {steamUserId}: {reason}");
        }
    }

    private void SetState(SteamNetworkServerState steamNetworkServerState) {
        State = steamNetworkServerState;
    }

    internal void Reset() {
        ClearPendingMessages();

        CloseAllConnectionsAndDestroy();

        UnsubscribeFromCallbacksAndCallResults();

        OnReadyToListen = null;

        ResetNetworkMessageDispatcher();

        Array.Clear(_steamNetworkMessageReceiveBuffer);
        Array.Clear(_steamNetworkMessageSendBuffer);
        Array.Clear(_steamNetworkMessageSendResults);

        Instance = null;
    }

    private void CloseAllConnectionsAndDestroy() {
        if (_steamListenSocketHandle == HSteamListenSocket.Invalid)
            return;

        if (_steamNetPollGroupHandle != HSteamNetPollGroup.Invalid) {
            if (_connectionPollGroup is { Count: > 0 }) {
                foreach (var kvp in _connectionPollGroup) {
                    if (kvp.Key == HSteamNetConnection.Invalid)
                        continue;

                    SteamNetworkingSockets.SetConnectionPollGroup(kvp.Key, HSteamNetPollGroup.Invalid);
                }

                _connectionPollGroup.Clear();
            }

            SteamNetworkingSockets.DestroyPollGroup(_steamNetPollGroupHandle);
        }

        if (_connections is { Count: > 0 }) {
            foreach (var kvp in _connections) {
                if (kvp.Value == HSteamNetConnection.Invalid)
                    continue;

                // linger=false: don't wait for unsent messages.
                SteamNetworkingSockets.CloseConnection(kvp.Value, 0, string.Empty, false);
            }

            _connections.Clear();
        }

        SteamNetworkingSockets.CloseListenSocket(_steamListenSocketHandle);
    }

    private void UnsubscribeFromCallbacksAndCallResults() {
        SteamNetworkingImpl.OnSteamNetAuthenticationStatusCurrent -= OnSteamNetAuthenticationStatusCurrent;
        SteamNetworkingImpl.OnSteamRelayNetworkStatusCurrent -= OnSteamRelayNetworkStatusCurrent;
        SteamNetworkingImpl.OnSteamNetConnectionStatusChangedConnectionRequest -= OnSteamNetConnectionStatusChangedConnectionRequest;
        SteamNetworkingImpl.OnSteamNetConnectionStatusChangedConnectionClosedOrRejected -= OnSteamNetConnectionStatusChangedConnectionClosedOrRejected;
        SteamNetworkingImpl.OnSteamNetConnectionStatusChangedConnectionProblem -= OnSteamNetConnectionStatusChangedConnectionProblem;
    }

    private void ResetNetworkMessageDispatcher() {
        _networkMessageDispatcher?.Reset();
    }

    private void Dispose(bool disposing) {
        if (!_disposedValue) {
            if (disposing) {
                Reset();
            }

            _disposedValue = true;
        }
    }

    public void Dispose() {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    public async ValueTask DisposeAsync() {
        Dispose();
    }
}

internal delegate void ServerReadyToListenDelegate();

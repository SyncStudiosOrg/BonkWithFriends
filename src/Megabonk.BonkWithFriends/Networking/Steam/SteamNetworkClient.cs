
using Megabonk.BonkWithFriends.Debug.UI;

using Megabonk.BonkWithFriends.HarmonyPatches.Combat;
using Megabonk.BonkWithFriends.HarmonyPatches.Items;
using Megabonk.BonkWithFriends.Managers.Items;
using Megabonk.BonkWithFriends.Networking.Messages;
using Megabonk.BonkWithFriends.Networking.Messages.Client;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Player;
using Megabonk.BonkWithFriends.Steam;


using Steamworks;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Megabonk.BonkWithFriends.Managers.World;
using Utility;

namespace Megabonk.BonkWithFriends.Networking.Steam;

internal sealed class SteamNetworkClient : IDisposable, IAsyncDisposable {
    private const int SteamNetworkMessageBufferSize = 128;
    private const int MaxNetworkReadsPerFrame = 4;

    private const double SendRate = 1d / 60d;

    private const float KeepAliveInterval = 5f;

    internal static SteamNetworkClient Instance;

    private readonly object _syncRoot = new object();
    private bool _disposedValue;

    private bool _netAuthenticationStatusCurrent;
    private bool _relayNetworkAccessStatusCurrent;

    private HSteamNetConnection _steamNetConnectionHandle;
    private SteamNetworkingIdentity _remoteSteamNetworkingIdentity;
    private CSteamID _remoteSteamUserId;

    private IntPtr[] _steamNetworkMessageReceiveBuffer;
    private IntPtr[] _steamNetworkMessageSendBuffer;
    private long[] _steamNetworkMessageSendResults;

    private NetworkSendQueue _steamNetworkMessageSendQueue;
    private int _pendingReceiveCount;
    private int _receiveCursor;
    private long _receiveStarted;
    private double _receiveBudgetMs = SteamNetworkTuning.ReceiveBudgetMs;

    private NetworkMessageDispatcher _networkMessageDispatcher;

    private double _lastSendTime;

    private long _nextSendFailureLogTick;
    private int _suppressedSendFailures;

    private float _keepAliveTimer = KeepAliveInterval;

    internal ClientConnectedDelegate OnConnected;

    internal bool IsConnected { get; private set; }

    // Ping to the host in ms, for the party HUD.
    internal bool TryGetPing(out int ping) {
        ping = 0;
        return IsConnected && _steamNetConnectionHandle != HSteamNetConnection.Invalid &&
            SteamNetworkPing.TryGet(_steamNetConnectionHandle, out ping);
    }

    internal bool SafeRW { get; private set; }

    internal SteamNetworkClientState State { get; private set; }

    internal SteamNetworkClient(bool safeReadingAndWriting = true) {
        if (Instance != null) {
            throw new InvalidOperationException();
        }

        Instance = this;

        _networkMessageDispatcher = new NetworkMessageDispatcher(false);
        _steamNetworkMessageReceiveBuffer = new IntPtr[SteamNetworkMessageBufferSize];
        _steamNetworkMessageSendBuffer = new IntPtr[SteamNetworkMessageBufferSize];
        _steamNetworkMessageSendResults = new long[SteamNetworkMessageBufferSize];

        _steamNetworkMessageSendQueue = new NetworkSendQueue();

        SafeRW = safeReadingAndWriting;

        Setup();
    }

    private void Setup() {
        SubscribeToCallbacksAndCallResults();
    }

    private void SubscribeToCallbacksAndCallResults() {
        SteamNetworkingImpl.OnSteamNetAuthenticationStatusCurrent += OnSteamNetAuthenticationStatusCurrent;
        SteamNetworkingImpl.OnSteamRelayNetworkStatusCurrent += OnSteamRelayNetworkStatusCurrent;
        SteamNetworkingImpl.OnSteamNetConnectionStatusChangedConnectionAccepted += OnSteamNetConnectionStatusChangedConnectionAccepted;
        SteamNetworkingImpl.OnSteamNetConnectionStatusChangedConnectionClosedOrRejected += OnSteamNetConnectionStatusChangedConnectionClosedOrRejected;
        SteamNetworkingImpl.OnSteamNetConnectionStatusChangedConnectionProblem += OnSteamNetConnectionStatusChangedConnectionProblem;
    }

    private bool IsReadyToConnect() => _netAuthenticationStatusCurrent && _relayNetworkAccessStatusCurrent;

    internal void Connect(CSteamID steamUserId) {
        var steamNetworkingIdentity = new SteamNetworkingIdentity();
        steamNetworkingIdentity.SetSteamID(steamUserId);

        SteamNetworkTuning.Apply();
        var steamNetworkingConfigValues = Array.Empty<SteamNetworkingConfigValue_t>();
        _steamNetConnectionHandle = SteamNetworkingSockets.ConnectP2P(ref steamNetworkingIdentity, SteamNetworkServer.VirtualPort, steamNetworkingConfigValues.Length, steamNetworkingConfigValues);
    }

    private void OnSteamNetAuthenticationStatusCurrent() {
        _netAuthenticationStatusCurrent = true;
    }

    private void OnSteamRelayNetworkStatusCurrent() {
        _relayNetworkAccessStatusCurrent = true;
    }

    private void OnSteamNetConnectionStatusChangedConnectionAccepted(HSteamNetConnection connection, SteamNetConnectionInfo_t connectionInfo, ESteamNetworkingConnectionState oldState) {
        if (IsConnected || connection == HSteamNetConnection.Invalid) {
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
            ModLogger.Error($"[{nameof(OnSteamNetConnectionStatusChangedConnectionAccepted)}] Steam user id null!");
            return;
        }

        if (_steamNetConnectionHandle != connection) {
            SteamNetworkingSockets.CloseConnection(connection, 0, string.Empty, true);
            throw new InvalidOperationException(nameof(connection));
        }

        _remoteSteamNetworkingIdentity = steamNetworkingIdentity;
        _remoteSteamUserId = steamUserId;

        IsConnected = true;

        ModLogger.Diag($"[Connection] Client connected to host; host={steamUserId}, connection={connection}. Starting version handshake.");

        Networking.Handlers.HandshakeSystem.SendClientHello();

        OnConnected?.Invoke();
    }

    private void OnSteamNetConnectionStatusChangedConnectionClosedOrRejected(HSteamNetConnection connection, SteamNetConnectionInfo_t connectionInfo, ESteamNetworkingConnectionState oldState) {
        if (!IsConnected || connection == HSteamNetConnection.Invalid) {
            SteamNetworkingSockets.CloseConnection(connection, 0, string.Empty, true);
            return;
        }
        
        ModLogger.Diag($"[Connection] client received peer closure/rejection; connection={connection}, previousState={oldState}, currentState={connectionInfo.m_eState}, reasonCode={connectionInfo.m_eEndReason}, reason={connectionInfo.m_szEndDebug}.");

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

        SteamNetworkLobbyManager.LeaveLobby();
        SteamNetworkManager.DestroyClient();
        
        IsConnected = false;
    }

    private void OnSteamNetConnectionStatusChangedConnectionProblem(HSteamNetConnection connection, SteamNetConnectionInfo_t connectionInfo, ESteamNetworkingConnectionState oldState) {
        if (!IsConnected || connection == HSteamNetConnection.Invalid) {
            SteamNetworkingSockets.CloseConnection(connection, 0, string.Empty, true);
            return;
        }

        ModLogger.Diag($"[Connection] client received transport failure; connection={connection}, previousState={oldState}, currentState={connectionInfo.m_eState}, reasonCode={connectionInfo.m_eEndReason}, reason={connectionInfo.m_szEndDebug}.");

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

        SteamNetworkLobbyManager.LeaveLobby();
        SteamNetworkManager.DestroyClient();

        IsConnected = false;
    }

    internal void FixedUpdate(float fixedDeltaTime, double fixedTimeAsDouble) {

    }

    internal void Update(float deltaTime, double timeAsDouble) {
        if (_steamNetConnectionHandle == HSteamNetConnection.Invalid || !IsConnected)
            return;

        // Messages left over from last frame mean we're behind, so take more time to catch up.
        _receiveBudgetMs = _receiveCursor < _pendingReceiveCount
            ? SteamNetworkTuning.CatchUpReceiveBudgetMs : SteamNetworkTuning.ReceiveBudgetMs;
        _receiveStarted = Stopwatch.GetTimestamp();
        for (int reads = 0; reads < MaxNetworkReadsPerFrame; reads++) {
            if (_receiveCursor >= _pendingReceiveCount) {
                _receiveCursor = 0;
                _pendingReceiveCount = SteamNetworkingSockets.ReceiveMessagesOnConnection(_steamNetConnectionHandle, _steamNetworkMessageReceiveBuffer, _steamNetworkMessageReceiveBuffer.Length);
                if (_pendingReceiveCount <= 0) break;
            }
            if (SafeRW) SafeReceiveAndDispatch(_pendingReceiveCount);
            else UnsafeReceiveAndDispatch(_pendingReceiveCount);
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
            if (sent > 0) SteamNetworkingSockets.FlushMessagesOnConnection(_steamNetConnectionHandle);
            _lastSendTime = sendNow;
        }

        if (_steamNetworkMessageSendQueue.TryTakeFailed(out _, out var failedConnection) && failedConnection == _steamNetConnectionHandle) {
            ModLogger.Diag($"[Connection] Client closed its own connection to the host; connection={failedConnection}. Leaving the lobby.");
            SteamNetworkLobbyManager.LeaveLobby();
            SteamNetworkManager.DestroyClient();
            IsConnected = false;
            return;
        }

        _keepAliveTimer -= deltaTime;
        if (_keepAliveTimer <= 0) {
            SendMessage(new KeepAliveMessage());
            _keepAliveTimer = KeepAliveInterval;
        }
    }

    internal void LateUpdate(float deltaTime, double timeAsDouble) {

    }

    private unsafe void SafeReceiveAndDispatch(int receivedMessages) {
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
    
    private unsafe void UnsafeReceiveAndDispatch(int receivedMessages) {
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

    private unsafe bool SafeSend(SteamNetworkMessage steamNetworkMessage, int sentMessages) {
        if (!IsConnected || _steamNetConnectionHandle == HSteamNetConnection.Invalid
            || steamNetworkMessage.SteamNetConnectionHandle != _steamNetConnectionHandle)
            return false;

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

    internal void SendMessage<TMsg>(TMsg tMsg) where TMsg : MessageBase {
        Handlers.PickupReplication.FlushBefore(tMsg);
        if (!IsConnected || _steamNetConnectionHandle == HSteamNetConnection.Invalid)
            return;

        SteamNetworkMessage queued = null;
        try {
            (var messageType, var messageSendFlags) = _networkMessageDispatcher.GetMessageTypeAndSendFlags(tMsg.GetType());
            
            queued = SteamNetworkMessage.Rent(_remoteSteamUserId, _steamNetConnectionHandle, messageType, messageSendFlags);
            queued.Serialize(tMsg);
            _steamNetworkMessageSendQueue.Enqueue(queued);
            queued = null;
        }   catch (Exception ex) {
            ModLogger.Error($"[SendMessage] Failed to send {typeof(TMsg).Name}.", ex);
        } finally {
            queued?.Dispose();
        }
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
            $"[{nameof(SafeSend)}] Send to server failed: {sendResult} " +
            $"(Type: {steamNetworkMessage.Type}, Size: {steamNetworkMessage.GetLength()})" +
            (suppressed > 0 ? $" (+{suppressed} more in the last second)" : string.Empty)
        );
    }

    private void SetState(SteamNetworkClientState steamNetworkClientState) {
        State = steamNetworkClientState;
    }

    [NetworkMessageHandler(MessageType.KeepAlive)]
    private void HandleKeepAlive(SteamNetworkMessage steamNetworkMessage) {
        ModLogger.Msg($"{nameof(SteamNetworkClient)}.{nameof(HandleKeepAlive)}");
    }

    [NetworkMessageHandler(MessageType.HostWelcome)]
    private void HandleHostWelcome(SteamNetworkMessage steamNetworkMessage) {
        var msg = steamNetworkMessage.Deserialize<HostWelcomeMessage>();
        ModLogger.Msg($"[Client] Welcome received. Spawning {msg.ExistingPlayers.Count} existing players.");
        foreach (var playerInfo in msg.ExistingPlayers) {
        }
    }
    
    [NetworkMessageHandler(MessageType.SeedSync)]
    private void HandleSeedSync(SteamNetworkMessage steamNetworkMessage) {
        var msg = steamNetworkMessage.Deserialize<SeedSyncMessage>();
        UnityEngine.Random.InitState(msg.Seed);
        MapGenerator.seed = msg.Seed;
        MyRandom.random = new ConsistentRandom(msg.Seed);
        ModLogger.Msg($"[Client] Seed synced: {msg.Seed}");
    }
    
    [NetworkMessageHandler(MessageType.SpawnedObjectBatch)]
    private void HandleInteractableSpawnBatch(SteamNetworkMessage steamNetworkMessage) {
        var msg = steamNetworkMessage.Deserialize<SpawnedObjectBatchMessage>();
        ModLogger.Msg($"[Client] Receiving {msg.Spawns.Count} interactable spawns from host.");
        
        Managers.MatchContext.Current?.SpawnedObjects.HandleSpawnedObjectBatch(msg);
    }
    
    [NetworkMessageHandler(MessageType.Chat)]
    private void HandleChatMessage(SteamNetworkMessage steamNetworkMessage) {
        var msg = steamNetworkMessage.Deserialize<Networking.Messages.Shared.ChatMessage>();

        ModLogger.Msg($"[Client] Chat from {msg.SenderSteamId}: {msg.Text}");

        UI.Chat.ChatWindowUi.Instance?.AddMessage(msg.SenderSteamId, msg.Text);
    }

    private void Reset() {
        ReleasePendingReceives();
        // The match is over, so throw away what hasn't been sent.
        _steamNetworkMessageSendQueue.Clear();

        CloseConnection();

        UnsubscribeFromCallbacksAndCallResults();

        ResetNetworkMessageDispatcher();

        Array.Clear(_steamNetworkMessageReceiveBuffer);
        Array.Clear(_steamNetworkMessageSendBuffer);
        Array.Clear(_steamNetworkMessageSendResults);

        Instance = null;
    }

    private void CloseConnection() {
        if (_steamNetConnectionHandle == HSteamNetConnection.Invalid)
            return;

        // linger=false: don't wait for unsent messages.
        SteamNetworkingSockets.CloseConnection(_steamNetConnectionHandle, 0, string.Empty, false);
    }

    private void UnsubscribeFromCallbacksAndCallResults() {
        SteamNetworkingImpl.OnSteamNetAuthenticationStatusCurrent -= OnSteamNetAuthenticationStatusCurrent;
        SteamNetworkingImpl.OnSteamRelayNetworkStatusCurrent -= OnSteamRelayNetworkStatusCurrent;
        SteamNetworkingImpl.OnSteamNetConnectionStatusChangedConnectionAccepted -= OnSteamNetConnectionStatusChangedConnectionAccepted;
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

internal delegate void ClientConnectedDelegate();

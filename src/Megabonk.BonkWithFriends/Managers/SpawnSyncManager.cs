using Megabonk.BonkWithFriends.Steam;
using System;
using System.Collections.Generic;
using System.Linq;
using Megabonk.BonkWithFriends.Networking.Messages.Client;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Steam;
using Steamworks;

namespace Megabonk.BonkWithFriends.Managers
{
    // Makes everyone wait at the portal until all players are ready, so they spawn together.
    public class SpawnSyncManager : System.IDisposable
    {
        private static ulong _activeSessionId;
        private static int _nextRoundId;
        private static ulong _lastAcceptedServerSessionId;
        private static int _lastAcceptedServerRoundId;
        // The next floor's start message can arrive before we've unloaded the old floor.
        // ClearFloorState replaces this manager, so keep the message (and its all-ready reply) in
        // statics for the new one.
        private static ulong _pendingServerSessionId;
        private static int _pendingServerRoundId;
        private static ulong _pendingAllReadySessionId;
        private static int _pendingAllReadyRoundId;

        private readonly HashSet<ulong> _readyClients = new HashSet<ulong>();
        private readonly HashSet<ulong> _expectedPlayers = new HashSet<ulong>();
        private readonly HashSet<ulong> _activePlayersScratch = new HashSet<ulong>();
        private readonly List<CSteamID> _connectedUsersScratch = new List<CSteamID>();
        private bool _allPlayersReady = false;

        public ulong CurrentSessionId { get; private set; }
        public int CurrentRoundId { get; private set; }

        // The world snapshot code only needs the round number.
        public int CurrentSyncId => CurrentRoundId;

        private ulong _receivedServerSessionId;
        private int _receivedServerRoundId;

        // The round the server gave us. We send it back with ready so the server can check it.
        public ulong ServerSessionId => _receivedServerSessionId;
        public int ServerRoundId => _receivedServerRoundId;
        public int ServerSyncId => ServerRoundId;

        public bool IsWaitingForPlayers { get; private set; } = false;
        private SteamNetworkLobby _subscribedLobby;

        public static void ResetProtocolSession()
        {
            _activeSessionId = 0;
            _nextRoundId = 0;
            _lastAcceptedServerSessionId = 0;
            _lastAcceptedServerRoundId = 0;
            _pendingServerSessionId = 0;
            _pendingServerRoundId = 0;
            _pendingAllReadySessionId = 0;
            _pendingAllReadyRoundId = 0;
        }

        public void Dispose()
        {
            UnsubscribeFromLobbyEvents();

            _readyClients.Clear();
            _expectedPlayers.Clear();
            _allPlayersReady = false;
            IsWaitingForPlayers = false;
            CurrentSessionId = 0;
            CurrentRoundId = 0;
            _receivedServerSessionId = 0;
            _receivedServerRoundId = 0;
            ModLogger.Msg("[SpawnSync] Spawn sync state disposed");
        }

        public void StartWaiting()
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                CurrentSessionId = EnsureHostSessionId();
                CurrentRoundId = ++_nextRoundId;
                _receivedServerSessionId = CurrentSessionId;
                _receivedServerRoundId = CurrentRoundId;
                _lastAcceptedServerSessionId = CurrentSessionId;
                _lastAcceptedServerRoundId = CurrentRoundId;
            }
            else
            {
                CurrentSessionId = 0;
                CurrentRoundId = 0;
                _receivedServerSessionId = 0;
                _receivedServerRoundId = 0;
            }

            IsWaitingForPlayers = true;
            _allPlayersReady = false;
            _readyClients.Clear();
            _expectedPlayers.Clear();

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                CaptureExpectedPlayers();
            }
            else if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
            {
                ConsumePendingServerStart();
            }

            UnsubscribeFromLobbyEvents();
            SubscribeToLobbyEvents();

            string stamp = CurrentSessionId == 0 ? "pending server stamp" : FormatStamp(CurrentSessionId, CurrentRoundId);
            ModLogger.Msg($"[SpawnSync] Started waiting for players ({stamp}, Mode={SteamNetworkManager.Mode})");
        }

        private void SubscribeToLobbyEvents()
        {
            _subscribedLobby = SteamNetworkLobby.Instance;
            if (_subscribedLobby != null)
                _subscribedLobby.OnMemberRemoved += OnLobbyMemberRemoved;
        }

        private void UnsubscribeFromLobbyEvents()
        {
            if (_subscribedLobby == null)
                return;
            _subscribedLobby.OnMemberRemoved -= OnLobbyMemberRemoved;
            _subscribedLobby = null;
        }

        private void OnLobbyMemberRemoved(SteamNetworkLobby lobby, SteamNetworkLobbyMember member)
        {
            if (member == null || member.UserId == Steamworks.CSteamID.Nil)
                return;
            HandlePlayerDisconnected(member.UserId.m_SteamID);
        }

        public bool AreAllPlayersReady()
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return true;

            return _allPlayersReady;
        }

        public bool HasServerStartedSync()
        {
            return _receivedServerSessionId != 0 && _receivedServerRoundId > 0;
        }

        internal string DescribeReadiness() =>
            $"session={ServerSessionId}, round={ServerRoundId}, waiting={IsWaitingForPlayers}, " +
            $"allReady={_allPlayersReady}, ready=[{string.Join(",", _readyClients)}], " +
            $"missing=[{string.Join(",", _expectedPlayers.Where(id => !_readyClients.Contains(id)))}]";

        public void OnClientReadyForSpawn(ulong clientSteamId, ulong sessionId, int roundId)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return;

            if (!IsCurrentStamp(sessionId, roundId))
            {
                ModLogger.Diag($"[SpawnSync] DROPPED ready message from {clientSteamId} due to spawn stamp mismatch (Got {FormatStamp(sessionId, roundId)}, Expected {FormatStamp(CurrentSessionId, CurrentRoundId)})");
                return;
            }

            // Clients repeat ready until they hear all-ready. If they missed it, answer again so
            // they aren't stuck at the portal until the timeout.
            if (_allPlayersReady)
            {
                SendAllPlayersReady(clientSteamId);
                return;
            }

            if (!IsWaitingForPlayers)
            {
                ModLogger.Diag($"[SpawnSync] DROPPED ready message from {clientSteamId} for {FormatStamp(sessionId, roundId)} because the server is not waiting");
                return;
            }

            if (!_expectedPlayers.Contains(clientSteamId))
            {
                ModLogger.Warning($"[SpawnSync] Ignoring ready from unexpected participant {clientSteamId}");
                return;
            }

            bool newlyReady = _readyClients.Add(clientSteamId);

            if (newlyReady)
            {
                ModLogger.Msg(
                    $"[SpawnSync] Player {clientSteamId} ready ({GetReadyExpectedPlayerCount()}/{GetExpectedPlayerCount()})");
            }

            CheckForAllPlayersReady();
        }

        public void OnAllPlayersReadyReceived(ulong sessionId, int roundId)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
                return;

            if (!IsServerStamp(sessionId, roundId))
            {
                if (_pendingServerSessionId == sessionId && _pendingServerRoundId == roundId)
                {
                    _pendingAllReadySessionId = sessionId;
                    _pendingAllReadyRoundId = roundId;
                    ModLogger.Msg($"[SpawnSync] Cached early all-ready signal for {FormatStamp(sessionId, roundId)}");
                    return;
                }

                ModLogger.Diag($"[SpawnSync] DROPPED all-ready signal due to spawn stamp mismatch (Got {FormatStamp(sessionId, roundId)}, Expected {FormatStamp(_receivedServerSessionId, _receivedServerRoundId)})");
                return;
            }

            if (!IsWaitingForPlayers)
            {
                if (_allPlayersReady)
                    return;

                ModLogger.Diag($"[SpawnSync] Received late all-ready signal for {FormatStamp(sessionId, roundId)} after the local wait ended");
                _allPlayersReady = true;
                return;
            }

            ModLogger.Msg("[SpawnSync] Received all-ready signal from server!");

            _allPlayersReady = true;
            IsWaitingForPlayers = false;
        }

        public void OnServerSyncStartReceived(ulong sessionId, int roundId)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
                return;

            if (sessionId == 0 || roundId <= 0)
            {
                ModLogger.Diag($"[SpawnSync] DROPPED invalid sync start from server ({FormatStamp(sessionId, roundId)})");
                return;
            }

            if (IsServerStamp(sessionId, roundId)
                || (_pendingServerSessionId == sessionId && _pendingServerRoundId == roundId))
            {
                return;
            }

            if (_lastAcceptedServerSessionId == sessionId && roundId <= _lastAcceptedServerRoundId)
            {
                ModLogger.Diag($"[SpawnSync] DROPPED stale sync start from server ({FormatStamp(sessionId, roundId)}, Last {_lastAcceptedServerRoundId})");
                return;
            }

            if (!IsWaitingForPlayers)
            {
                _pendingServerSessionId = sessionId;
                _pendingServerRoundId = roundId;
                _pendingAllReadySessionId = 0;
                _pendingAllReadyRoundId = 0;
                _lastAcceptedServerSessionId = sessionId;
                _lastAcceptedServerRoundId = roundId;
                ModLogger.Msg($"[SpawnSync] Cached early sync start for {FormatStamp(sessionId, roundId)}");
                return;
            }

            AcceptServerStart(sessionId, roundId, "Accepted");
        }

        // Call after StartWaiting().
        public void BroadcastSyncStart(bool isRetry = false)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return;

            RefreshExpectedPlayers();

            if (!IsWaitingForPlayers || CurrentSessionId == 0 || CurrentRoundId <= 0)
            {
                if (!isRetry)
                    ModLogger.Warning("[SpawnSync] Refusing to broadcast sync start without an active server wait");
                return;
            }

            if (!isRetry)
                ModLogger.Msg($"[SpawnSync] Broadcasting sync start to clients ({FormatStamp(CurrentSessionId, CurrentRoundId)})");

            SteamNetworkServer.Instance?.BroadcastMessage(new ServerReadyForSpawnSyncMessage
            {
                SessionId = CurrentSessionId,
                RoundId = CurrentRoundId
            });
        }

        // Server: the host counts as one of the players, so there's only one ready check.
        public void MarkServerReady(ulong hostSteamId)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return;

            if (!IsWaitingForPlayers)
            {
                ModLogger.Diag($"[SpawnSync] DROPPED host ready for {hostSteamId} because the server is not waiting");
                return;
            }

            if (!_expectedPlayers.Contains(hostSteamId))
                _expectedPlayers.Add(hostSteamId);

            bool newlyReady = _readyClients.Add(hostSteamId);

            if (newlyReady)
            {
                ModLogger.Msg(
                    $"[SpawnSync] Host ready ({GetReadyExpectedPlayerCount()}/{GetExpectedPlayerCount()})");
            }

            CheckForAllPlayersReady();
        }

        public void HandlePlayerDisconnected(ulong steamId)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return;

            if (!IsWaitingForPlayers)
                return;

            _readyClients.Remove(steamId);
            _expectedPlayers.Remove(steamId);

            ModLogger.Msg(
                $"[SpawnSync] Player {steamId} disconnected during sync ({GetReadyExpectedPlayerCount()}/{GetExpectedPlayerCount()})");

            CheckForAllPlayersReady();
        }

        private static ulong EnsureHostSessionId()
        {
            if (_activeSessionId != 0)
                return _activeSessionId;

            byte[] bytes = Guid.NewGuid().ToByteArray();
            _activeSessionId = BitConverter.ToUInt64(bytes, 0);

            if (_activeSessionId == 0)
                _activeSessionId = 1;

            return _activeSessionId;
        }

        private bool IsCurrentStamp(ulong sessionId, int roundId)
        {
            return sessionId != 0
                   && roundId > 0
                   && sessionId == CurrentSessionId
                   && roundId == CurrentRoundId;
        }

        private bool IsServerStamp(ulong sessionId, int roundId)
        {
            return sessionId != 0
                   && roundId > 0
                   && sessionId == _receivedServerSessionId
                   && roundId == _receivedServerRoundId;
        }

        private void AcceptServerStart(ulong sessionId, int roundId, string action)
        {
            CurrentSessionId = sessionId;
            CurrentRoundId = roundId;
            _receivedServerSessionId = sessionId;
            _receivedServerRoundId = roundId;
            _lastAcceptedServerSessionId = sessionId;
            _lastAcceptedServerRoundId = roundId;
            ModLogger.Msg($"[SpawnSync] {action} sync start for {FormatStamp(sessionId, roundId)}");
        }

        private void ConsumePendingServerStart()
        {
            if (_pendingServerSessionId == 0 || _pendingServerRoundId <= 0)
                return;

            ulong sessionId = _pendingServerSessionId;
            int roundId = _pendingServerRoundId;
            _pendingServerSessionId = 0;
            _pendingServerRoundId = 0;

            AcceptServerStart(sessionId, roundId, "Consumed cached");

            if (_pendingAllReadySessionId == sessionId && _pendingAllReadyRoundId == roundId)
            {
                _pendingAllReadySessionId = 0;
                _pendingAllReadyRoundId = 0;
                _allPlayersReady = true;
                IsWaitingForPlayers = false;
                ModLogger.Msg($"[SpawnSync] Consumed cached all-ready signal for {FormatStamp(sessionId, roundId)}");
            }
            else
            {
                _pendingAllReadySessionId = 0;
                _pendingAllReadyRoundId = 0;
            }
        }

        private void CaptureExpectedPlayers()
        {
            ulong hostSteamId = LocalSteamIdentity.UserId.m_SteamID;
            if (hostSteamId != 0)
                _expectedPlayers.Add(hostSteamId);

            var server = SteamNetworkServer.Instance;
            bool haveConnectedUsers = server != null;
            if (haveConnectedUsers)
            {
                server.FillConnectedUserIds(_connectedUsersScratch);
                foreach (var userId in _connectedUsersScratch)
                {
                    if (userId != CSteamID.Nil)
                        _expectedPlayers.Add(userId.m_SteamID);
                }
            }

            // This shouldn't happen. Use the lobby members instead of assuming the host is alone.
            if (!haveConnectedUsers && SteamNetworkLobby.Instance != null)
            {
                foreach (var member in SteamNetworkLobby.Instance.Members)
                {
                    if (member.UserId != CSteamID.Nil)
                        _expectedPlayers.Add(member.UserId.m_SteamID);
                }
            }

            ModLogger.Msg($"[SpawnSync] Captured {_expectedPlayers.Count} expected participants: {string.Join(", ", _expectedPlayers)}");
        }

        private void RefreshExpectedPlayers()
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server || _expectedPlayers.Count == 0)
                return;

            var server = SteamNetworkServer.Instance;
            if (server == null)
                return;

            server.FillConnectedUserIds(_connectedUsersScratch);
            _activePlayersScratch.Clear();
            for (int i = 0; i < _connectedUsersScratch.Count; i++)
                _activePlayersScratch.Add(_connectedUsersScratch[i].m_SteamID);

            ulong hostSteamId = LocalSteamIdentity.UserId.m_SteamID;
            if (hostSteamId != 0)
                _activePlayersScratch.Add(hostSteamId);

            int removed = _expectedPlayers.RemoveWhere(steamId => !_activePlayersScratch.Contains(steamId));
            if (removed > 0)
            {
                _readyClients.RemoveWhere(steamId => !_expectedPlayers.Contains(steamId));
                ModLogger.Warning($"[SpawnSync] Removed {removed} disconnected participant(s) from the active spawn wait");
                CheckForAllPlayersReady();
            }
        }

        private int GetReadyExpectedPlayerCount()
        {
            int ready = 0;
            foreach (ulong steamId in _expectedPlayers)
            {
                if (_readyClients.Contains(steamId))
                    ready++;
            }

            return ready;
        }

        private bool AreExpectedPlayersReady()
        {
            if (_expectedPlayers.Count == 0)
                return false;

            foreach (ulong steamId in _expectedPlayers)
            {
                if (!_readyClients.Contains(steamId))
                    return false;
            }

            return true;
        }

        private void CheckForAllPlayersReady()
        {
            if (_allPlayersReady || !IsWaitingForPlayers || !AreExpectedPlayersReady())
                return;

            ModLogger.Msg("[SpawnSync] All expected players ready! Broadcasting...");
            BroadcastAllPlayersReady();
        }

        private void BroadcastAllPlayersReady()
        {
            ModLogger.Msg($"[SpawnSync] Broadcasting all-players-ready ({FormatStamp(CurrentSessionId, CurrentRoundId)}, {GetReadyExpectedPlayerCount()}/{GetExpectedPlayerCount()} ready)");

            SteamNetworkServer.Instance?.BroadcastMessage(new AllPlayersReadyForSpawnMessage
            {
                SessionId = CurrentSessionId,
                RoundId = CurrentRoundId
            });

            _allPlayersReady = true;
            IsWaitingForPlayers = false;
        }

        private void SendAllPlayersReady(ulong clientSteamId)
        {
            if (clientSteamId == 0)
                return;

            SteamNetworkServer.Instance?.SendMessage(new AllPlayersReadyForSpawnMessage
            {
                SessionId = CurrentSessionId,
                RoundId = CurrentRoundId
            }, new CSteamID(clientSteamId));
        }

        private static string FormatStamp(ulong sessionId, int roundId)
        {
            return $"SessionId: {sessionId}, RoundId: {roundId}";
        }

        private int GetExpectedPlayerCount()
        {
            return _expectedPlayers.Count;
        }
    }
}

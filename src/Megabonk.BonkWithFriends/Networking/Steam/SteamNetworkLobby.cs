using Assets.Scripts._Data;
using Assets.Scripts._Data.MapsAndStages;
using Megabonk.BonkWithFriends.Steam;
using Steamworks;
using UnityEngine;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;
using Megabonk.BonkWithFriends.UI.Networking;

namespace Megabonk.BonkWithFriends.Networking.Steam;

internal sealed class SteamNetworkLobby {
    // Marks our lobbies, so Quickplay (SteamNetworkLobbyManager.FindLobby) only finds those.
    internal const string LobbyDataModKey = "bwf";
    internal const string LobbyDataModValue = "1";
    // The owner's mod version. Missing in versions before 0.5.2.
    internal const string LobbyDataVersionKey = "bwf_ver";
    internal const string LobbyDataQuickplayKey = "bwf_qp";
    internal const string LobbyDataQuickplayValue = "1";
    internal const string LobbyDataQuickplayStateKey = "bwf_qp_state";
    internal const string LobbyDataQuickplayCreatedAtKey = "bwf_qp_created";
    internal const string QuickplayStateWaiting = "waiting";
    internal const string QuickplayStateExpired = "expired";
    internal const string QuickplayStateStarted = "started";

    private const string LobbyDataNameKey = "name";
    private const string LobbyDataMapKey = "map";
    private const string LobbyDataTierKey = "tier";
    private const string LobbyDataSeedKey = "seed";
    private const string LobbyDataChallengeKey = "challenge";
    private const string LobbyDataEndlessKey = "endless";
    private const string LobbyDataCoopChallengeKey = "coopChallenge";
    private const string LobbyDataServerReadyKey = "serverReady";
    private const string LobbyDataNetworkLobbyUiTypeKey = "nlui";

    private const string LobbyMemberDataReadyKey = "ready";
    private const string LobbyMemberDataCharacterKey = "character";
    private const string LobbyMemberDataSkinTypeKey = "skinType";
    private const string LobbyMemberDataHatKey = "hat";

    internal static SteamNetworkLobby Instance;

    private readonly object _syncRoot = new object();
    private readonly bool _created;

    private bool _firstLobbyUpdate;
    private List<SteamNetworkLobbyMember> _members;

    internal CSteamID LobbyId { get; private set; }
    internal CSteamID LobbyOwnerUserId { get; private set; }
    internal SteamNetworkLobbyType LobbyType { get; set; } = SteamNetworkLobbyType.Unknown;
    internal IReadOnlyList<SteamNetworkLobbyMember> Members { get => _members; }
    internal int MemberCount { get => _members.Count; }
    internal int MaxMembers { get; private set; }

    internal string Name { get; private set; }
    internal EMap Map { get; private set; }
    internal int Tier { get; private set; }
    internal int Seed { get; private set; }
    internal string ChallengeName { get; private set; }
    internal bool Endless { get; private set; }
    // Ours. ChallengeName is the game's own challenge, and both can be on.
    internal Managers.CoopChallenge CoopChallenge { get; private set; }
    internal bool ServerReady { get; private set; }
    internal NetworkLobbyUiType NetworkLobbyUiType { get; private set; }
    internal bool IsQuickplay { get; private set; }
    internal string QuickplayState { get; private set; }
    internal long QuickplayCreatedAtUnixSeconds { get; private set; }

    internal delegate void ServerReadyChangedDelegate(bool serverReady);
    internal ServerReadyChangedDelegate OnServerReadyChanged;

    internal SteamNetworkLobby(CSteamID steamLobbyId, bool created, bool quickplayCreated = false) {
        if (Instance != null)
            throw new InvalidOperationException(nameof(Instance));

        if (steamLobbyId == CSteamID.Nil)
            throw new ArgumentNullException(nameof(steamLobbyId));

        Instance = this;

        _created = created;
        LobbyId = steamLobbyId;
        if (created)
            LobbyOwnerUserId = LocalSteamIdentity.UserId;

        if (quickplayCreated) {
            IsQuickplay = true;
            QuickplayState = QuickplayStateWaiting;
            QuickplayCreatedAtUnixSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        }

        Setup();
    }

    private void Setup() {
        _firstLobbyUpdate = false;

        lock (_syncRoot) {
            _members = new List<SteamNetworkLobbyMember>(MaxMembers);
        }

        SubscribeToCallbacksAndCallResults();
    }

    private void SubscribeToCallbacksAndCallResults() {
        SteamMatchmakingImpl.OnLobbyChatUpdateMemberEntered += OnLobbyChatUpdateMemberEntered;
        SteamMatchmakingImpl.OnLobbyChatUpdateMemberLeft += OnLobbyChatUpdateMemberLeft;
        SteamMatchmakingImpl.OnLobbyChatUpdateMemberDisconnected += OnLobbyChatUpdateMemberDisconnected;
        SteamMatchmakingImpl.OnLobbyChatUpdateMemberKicked += OnLobbyChatUpdateMemberKicked;
        SteamMatchmakingImpl.OnLobbyChatUpdateMemberBanned += OnLobbyChatUpdateMemberBanned;
        SteamMatchmakingImpl.OnLobbyDataUpdateLobby += OnLobbyDataUpdateLobby;
        SteamMatchmakingImpl.OnLobbyDataUpdateMember += OnLobbyDataUpdateMember;
        SteamMatchmakingImpl.OnLobbyChatMsg += OnLobbyChatMsg;
    }

    internal bool OwnedByUs() => LobbyOwnerUserId == LocalSteamIdentity.UserId;

    internal bool Created => _created;

    private bool IsThisLobby(CSteamID steamLobbyId) => LobbyId != CSteamID.Nil && steamLobbyId != CSteamID.Nil && LobbyId == steamLobbyId;

    internal bool HasMember(CSteamID steamUserId) => GetMember(steamUserId) != null;

    internal SteamNetworkLobbyMember GetMember(CSteamID steamUserId) {
        if (steamUserId == CSteamID.Nil)
            throw new ArgumentNullException(nameof(steamUserId));

        lock (_syncRoot) {
            // No LINQ, this runs often.
            for (int i = 0; i < _members.Count; i++)
            {
                var member = _members[i];
                if (member != null && member.UserId == steamUserId)
                    return member;
            }
            return null;
        }
    }

    internal delegate void OnMemberAddedDelegate(SteamNetworkLobby steamNetworkLobby, SteamNetworkLobbyMember member);
    internal OnMemberAddedDelegate OnMemberAdded;

    private void AddMember(CSteamID steamUserId) {
        if (steamUserId == CSteamID.Nil)
            throw new ArgumentNullException(nameof(steamUserId));

        if (HasMember(steamUserId))
            throw new ArgumentOutOfRangeException(nameof(steamUserId));

        var newSteamNetworkLobbyMember = new SteamNetworkLobbyMember(LobbyId, steamUserId);

        lock (_syncRoot) {
            _members.Add(newSteamNetworkLobbyMember);

            OnMemberAdded?.Invoke(this, newSteamNetworkLobbyMember);
        }
    }

    internal delegate void OnMemberRemovedDelegate(SteamNetworkLobby steamNetworkLobby, SteamNetworkLobbyMember member);
    internal OnMemberRemovedDelegate OnMemberRemoved;

    private void RemoveMember(CSteamID steamUserId) {
        if (steamUserId == CSteamID.Nil)
            throw new ArgumentNullException(nameof(steamUserId));

        lock (_syncRoot) {
            var memberToRemove = GetMember(steamUserId);
            if (memberToRemove == null)
                return;

            if (_members.Remove(memberToRemove))
                OnMemberRemoved?.Invoke(this, memberToRemove);
        }
    }

    private void OnLobbyChatUpdateMemberEntered(CSteamID steamLobbyId, CSteamID steamUserIdRecipient, CSteamID steamUserIdInitiator) {
        if (!IsThisLobby(steamLobbyId) || steamUserIdRecipient == CSteamID.Nil)
            return;

        AddMember(steamUserIdRecipient);
    }

    private void OnLobbyChatUpdateMemberLeft(CSteamID steamLobbyId, CSteamID steamUserIdRecipient, CSteamID steamUserIdInitiator) {
        if (!IsThisLobby(steamLobbyId) || steamUserIdRecipient == CSteamID.Nil)
            return;

        RemoveMember(steamUserIdRecipient);
    }

    private void OnLobbyChatUpdateMemberDisconnected(CSteamID steamLobbyId, CSteamID steamUserIdRecipient, CSteamID steamUserIdInitiator) {
        if (!IsThisLobby(steamLobbyId) || steamUserIdRecipient == CSteamID.Nil)
            return;

        RemoveMember(steamUserIdRecipient);
    }

    private void OnLobbyChatUpdateMemberKicked(CSteamID steamLobbyId, CSteamID steamUserIdRecipient, CSteamID steamUserIdInitiator) {
        if (!IsThisLobby(steamLobbyId) || steamUserIdRecipient == CSteamID.Nil)
            return;

        RemoveMember(steamUserIdRecipient);
    }

    private void OnLobbyChatUpdateMemberBanned(CSteamID steamLobbyId, CSteamID steamUserIdRecipient, CSteamID steamUserIdInitiator) {
        if (!IsThisLobby(steamLobbyId) || steamUserIdRecipient == CSteamID.Nil)
            return;

        RemoveMember(steamUserIdRecipient);
    }

    private void OnLobbyDataUpdateLobby(CSteamID steamLobbyId) {
        if (!IsThisLobby(steamLobbyId))
            return;

        if (!_firstLobbyUpdate) {
            MaxMembers = SteamMatchmaking.GetLobbyMemberLimit(LobbyId);

            LobbyOwnerUserId = SteamMatchmaking.GetLobbyOwner(LobbyId);
            if (LobbyOwnerUserId == CSteamID.Nil)
                throw new NullReferenceException(nameof(LobbyOwnerUserId));

            var lobbyMembers = SteamMatchmaking.GetNumLobbyMembers(LobbyId);
            for (int i = 0; i < lobbyMembers; i++) {
                var lobbyMemberUserId = SteamMatchmaking.GetLobbyMemberByIndex(LobbyId, i);
                if (lobbyMemberUserId == CSteamID.Nil)
                    throw new NullReferenceException(nameof(lobbyMemberUserId));

                AddMember(lobbyMemberUserId);
                UpdateMemberData(lobbyMemberUserId);
            }

            if (_created) {
                SetModTag();
                if (IsQuickplay)
                    PublishQuickplayMetadata();
                SetLobbyName();
                
                int _seed = (int)((DateTime.UtcNow.Ticks ^ (long)LocalSteamIdentity.UserId.m_SteamID) & 0x7fffffff);
                SetSeed(_seed);
                SetEndless(Preferences.EndlessRun.Value);
                
                SteamNetworkManager.CreateAndStartServer();
                if (SteamNetworkServer.Instance.IsListening) {
                    ModLogger.Msg($"Set Server Ready!");
                    SetServerReady(true);
                }
            } else {
                
            }

            _firstLobbyUpdate = true;
        }

        UpdateLobbyData();
    }
    
    private void SetModTag() {
        if (LobbyOwnerUserId != LocalSteamIdentity.UserId) {
            return;
        }

        if (!SteamMatchmaking.SetLobbyData(LobbyId, LobbyDataModKey, LobbyDataModValue)) {
            ModLogger.Error($"[{nameof(SetModTag)}] Failed to set mod tag on lobby {LobbyId}");
        }

        if (!SteamMatchmaking.SetLobbyData(LobbyId, LobbyDataVersionKey, Handlers.HandshakeSystem.LocalVersionKey)) {
            ModLogger.Error($"[{nameof(SetModTag)}] Failed to set mod version on lobby {LobbyId}");
        }
    }

    private void PublishQuickplayMetadata() {
        if (!OwnedByUs() || !IsQuickplay)
            return;

        bool published = SteamMatchmaking.SetLobbyData(LobbyId, LobbyDataQuickplayKey, LobbyDataQuickplayValue)
                         && SteamMatchmaking.SetLobbyData(LobbyId, LobbyDataQuickplayStateKey, QuickplayStateWaiting)
                         && SteamMatchmaking.SetLobbyData(LobbyId, LobbyDataQuickplayCreatedAtKey, QuickplayCreatedAtUnixSeconds.ToString());
        if (!published)
            ModLogger.Error($"[{nameof(PublishQuickplayMetadata)}] Failed to publish Quickplay metadata for lobby {LobbyId}");
    }


    internal void SetLobbyName(string name = "") {
        if (LobbyOwnerUserId != LocalSteamIdentity.UserId) {
            return;
        }

        ModLogger.Msg($"Requesting lobby name change to: {name}");

        if (!SteamMatchmaking.SetLobbyData(LobbyId, LobbyDataNameKey, string.IsNullOrWhiteSpace(name) ? $"{SteamFriends.GetPersonaName()}'s Lobby" : name)) {
            return;
        }
    }

    internal delegate void OnUpdateLobbyDataDelegate(SteamNetworkLobby steamNetworkLobby);
    internal OnUpdateLobbyDataDelegate OnUpdateLobbyData;

    private void UpdateLobbyData()
    {
        var name = SteamMatchmaking.GetLobbyData(LobbyId, LobbyDataNameKey);
        var quickplayAsString = SteamMatchmaking.GetLobbyData(LobbyId, LobbyDataQuickplayKey);
        if (quickplayAsString == LobbyDataQuickplayValue)
            IsQuickplay = true;

        var quickplayState = SteamMatchmaking.GetLobbyData(LobbyId, LobbyDataQuickplayStateKey);
        if (!string.IsNullOrWhiteSpace(quickplayState))
            QuickplayState = quickplayState;

        var quickplayCreatedAt = SteamMatchmaking.GetLobbyData(LobbyId, LobbyDataQuickplayCreatedAtKey);
        if (long.TryParse(quickplayCreatedAt, out var createdAtUnixSeconds))
            QuickplayCreatedAtUnixSeconds = createdAtUnixSeconds;

        if (!string.IsNullOrWhiteSpace(name) && !name.Equals(Name))
        {
            Name = name;
            ModLogger.Msg($"Lobby name changed to: {Name}");
        }

        var mapAsString = SteamMatchmaking.GetLobbyData(LobbyId, LobbyDataMapKey);
        if (!string.IsNullOrWhiteSpace(mapAsString))
        {
            if (Enum.TryParse<EMap>(mapAsString, false, out var map) && Map != map)
            {
                Map = map;
                ModLogger.Msg($"Map changed to: {Map}");
            }
        }

        var tierAsString = SteamMatchmaking.GetLobbyData(LobbyId, LobbyDataTierKey);
        if (!string.IsNullOrWhiteSpace(tierAsString))
        {
            if (int.TryParse(tierAsString, out var tier) && Tier != tier)
            {
                Tier = tier;
                ModLogger.Msg($"Tier changed to: {Tier}");
            }
        }

        var seedAsString = SteamMatchmaking.GetLobbyData(LobbyId, LobbyDataSeedKey);
        if (!string.IsNullOrWhiteSpace(seedAsString))
        {
            if (int.TryParse(seedAsString, out var seed) && Seed != seed)
            {
                Seed = seed;
                ModLogger.Msg($"Seed changed to: {Seed}");
            }
        }

        Endless = SteamMatchmaking.GetLobbyData(LobbyId, LobbyDataEndlessKey) == bool.TrueString;
        CoopChallenge = Managers.CoopChallenges.Parse(SteamMatchmaking.GetLobbyData(LobbyId, LobbyDataCoopChallengeKey));

        var challengeAsString = SteamMatchmaking.GetLobbyData(LobbyId, LobbyDataChallengeKey);
        if (string.IsNullOrWhiteSpace(challengeAsString))
        {
            // The host picked no challenge. Clear it, or the next run starts with the old one.
            if (!string.IsNullOrEmpty(ChallengeName))
            {
                ChallengeName = null;
                ModLogger.Msg("Challenge cleared");
            }
        }
        else if (challengeAsString != ChallengeName)
        {
            // This also runs for other changes. Only search when the name is new,
            // FindObjectsOfTypeAll goes through every loaded object.
            var challenges = UnityEngine.Resources.FindObjectsOfTypeAll<ChallengeData>();
            foreach (var challenge in challenges)
            {
                if (challenge.name == challengeAsString)
                {
                    ChallengeName = challenge.name;
                    ModLogger.Msg($"Challenge changed to: {ChallengeName}");
                    break;
                }
            }
        }



        var lobbyOwnerUserId = SteamMatchmaking.GetLobbyOwner(LobbyId);
        if (lobbyOwnerUserId != CSteamID.Nil && lobbyOwnerUserId != LobbyOwnerUserId) {
            var tempLobbyOwnerUserID = LobbyOwnerUserId;
            LobbyOwnerUserId = lobbyOwnerUserId;
            ModLogger.Msg($"Lobby owner changed from {SteamPersonaNameCache.GetOrRequestName(tempLobbyOwnerUserID)} ({tempLobbyOwnerUserID}) to {SteamPersonaNameCache.GetOrRequestName(LobbyOwnerUserId)} ({LobbyOwnerUserId})");
        }

        if (!_created && IsQuickplay && OwnedByUs() && QuickplayState == QuickplayStateWaiting) {
            ModLogger.Warning($"Quickplay lobby {LobbyId} transferred ownership to this client; removing the orphaned lobby from matchmaking");
            ExpireQuickplayListing();
        }


        var serverReadyAsString = SteamMatchmaking.GetLobbyData(LobbyId, LobbyDataServerReadyKey);
        if (!string.IsNullOrWhiteSpace(serverReadyAsString)) {
            if (bool.TryParse(serverReadyAsString, out var serverReady) && ServerReady != serverReady) {
                ServerReady = serverReady;
                ModLogger.Msg($"Server ready status changed to: {ServerReady}");

                if (ServerReady && !_created) {
                    SteamNetworkManager.CreateClientAndConnect(LobbyOwnerUserId, OnClientConnected);
                }

                OnServerReadyChanged?.Invoke(ServerReady);
            }
        }

        var networkLobbyUiTypeAsString = SteamMatchmaking.GetLobbyData(LobbyId, LobbyDataNetworkLobbyUiTypeKey);
        if (!string.IsNullOrWhiteSpace(networkLobbyUiTypeAsString)) {
            if (Enum.TryParse<NetworkLobbyUiType>(networkLobbyUiTypeAsString, out var networkLobbyUiType) && NetworkLobbyUiType != networkLobbyUiType) {
                NetworkLobbyUiType = networkLobbyUiType;
                ModLogger.Msg($"Network lobby UI type changed to: {NetworkLobbyUiType}");
            }
        }

        OnUpdateLobbyData?.Invoke(this);
    }

    private void OnClientConnected() {
        if (!SteamNetworkClient.Instance.IsConnected)
            return;
    }

    private void OnLobbyDataUpdateMember(CSteamID steamLobbyId, CSteamID steamMemberId) {
        if (!IsThisLobby(steamLobbyId) || steamMemberId == CSteamID.Nil)
            return;

        UpdateMemberData(steamMemberId);
    }

    internal delegate void OnUpdateMemberDataDelegate(SteamNetworkLobby steamNetworkLobby, SteamNetworkLobbyMember member);
    internal OnUpdateMemberDataDelegate OnUpdateMemberData;

    private void UpdateMemberData(CSteamID steamMemberId) {
        if (!HasMember(steamMemberId))
            return;

        var member = GetMember(steamMemberId);
        if (member == null)
            return;

        var readyAsString = SteamMatchmaking.GetLobbyMemberData(LobbyId, steamMemberId, LobbyMemberDataReadyKey);
        if (!string.IsNullOrWhiteSpace(readyAsString)) {
            if (bool.TryParse(readyAsString, out var ready) && member.IsReady != ready) {
                member.IsReady = ready;
                ModLogger.Msg($"[{SteamPersonaNameCache.GetOrRequestName(steamMemberId)}] member ready status changed to: {member.IsReady}");
            }
        }

        var eCharacterAsString = SteamMatchmaking.GetLobbyMemberData(LobbyId, steamMemberId, LobbyMemberDataCharacterKey);
        if (!string.IsNullOrWhiteSpace(eCharacterAsString)) {
            if (Enum.TryParse<ECharacter>(eCharacterAsString, out var eCharacter)) {
                member.HasSelectedCharacter = true;

                if (member.Character != eCharacter) {
                    member.Character = eCharacter;
                    ModLogger.Msg($"[{SteamPersonaNameCache.GetOrRequestName(steamMemberId)}] character changed to: {member.Character}");
                }
            }
        }

        var eSkinTypeAsString = SteamMatchmaking.GetLobbyMemberData(LobbyId, steamMemberId, LobbyMemberDataSkinTypeKey);
        if (!string.IsNullOrWhiteSpace(eSkinTypeAsString)) {
            if (Enum.TryParse<ESkinType>(eSkinTypeAsString, out var eSkinType) && member.SkinType != eSkinType) {
                member.SkinType = eSkinType;
                ModLogger.Msg($"[{SteamPersonaNameCache.GetOrRequestName(steamMemberId)}] skin type changed to: {member.SkinType}");
            }
        }

        var eHatAsString = SteamMatchmaking.GetLobbyMemberData(LobbyId, steamMemberId, LobbyMemberDataHatKey);
        if (!string.IsNullOrWhiteSpace(eHatAsString)) {
            if (Enum.TryParse<Assets.Scripts._Data.Hats.EHat>(eHatAsString, out var eHat) && member.Hat != eHat) {
                member.Hat = eHat;
                ModLogger.Msg($"[{SteamPersonaNameCache.GetOrRequestName(steamMemberId)}] hat changed to: {member.Hat}");
            }
        }

        OnUpdateMemberData?.Invoke(this, member);
    }

    private void OnLobbyChatMsg(CSteamID steamLobbyId, CSteamID steamUserId, string message) {
        if (!IsThisLobby(steamLobbyId) || steamUserId == CSteamID.Nil)
            return;

        if (!HasMember(steamUserId))
            return;

        var isCommand = message.StartsWith('/');
        if (isCommand) {
            var command = message.Substring(1);
            var splitCommand = command.Split(' ', 2);
            if (splitCommand.Length != 2)
                return;

            var action = splitCommand[0];
            var parameter = splitCommand[1];

            if (string.IsNullOrWhiteSpace(action))
                return;

            if (action.Equals("kick", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(parameter) && ulong.TryParse(parameter, out var kickedSteamIdAsUlong)) {
                var kickedSteamId = new CSteamID(kickedSteamIdAsUlong);
                OnLobbyMemberKickRequested(steamUserId, kickedSteamId);
            } else if (action.Equals("ban", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(parameter) && ulong.TryParse(parameter, out var bannedSteamIdAsUlong)) {
                var bannedSteamId = new CSteamID(bannedSteamIdAsUlong);
                OnLobbyMemberBanRequested(steamUserId, bannedSteamId);
            }
        }
    }

    private void OnLobbyMemberKickRequested(CSteamID initiatorSteamUserId, CSteamID kickedSteamId) {
        if (initiatorSteamUserId != LobbyOwnerUserId || kickedSteamId != BWFSteamManager.Instance.CurrentUserId)
            return;

        SteamNetworkLobbyManager.LeaveLobby();
    }

    private void OnLobbyMemberBanRequested(CSteamID initiatorSteamUserId, CSteamID bannedSteamId) {
        if (initiatorSteamUserId != LobbyOwnerUserId || bannedSteamId != BWFSteamManager.Instance.CurrentUserId)
            return;

        SteamNetworkLobbyManager.LeaveLobby();
    }

    internal void SetSeed(int seed) {
        if (LobbyOwnerUserId != LocalSteamIdentity.UserId) {
            return;
        }

        ModLogger.Msg($"Requesting seed change to: {seed}");

        if (!SteamMatchmaking.SetLobbyData(LobbyId, LobbyDataSeedKey, seed.ToString())) {
            ModLogger.Msg($"Failed to set seed change to: {seed}");
            return;
        }
    }
    
    internal void SetMap(EMap eMap = EMap.None) {
        if (LobbyOwnerUserId != LocalSteamIdentity.UserId) {
            return;
        }

        ModLogger.Msg($"Requesting map change to: {eMap}");

        if (!SteamMatchmaking.SetLobbyData(LobbyId, LobbyDataMapKey, eMap.ToString())) {
            return;
        }
    }

    internal void SetTier(int tier = 0) {
        if (LobbyOwnerUserId != LocalSteamIdentity.UserId) {
            return;
        }

        // 0 = tier 1
        if (tier < 0 || tier > 2) {
            return;
        }

        ModLogger.Msg($"Requesting tier change to: {tier}");

        if (!SteamMatchmaking.SetLobbyData(LobbyId, LobbyDataTierKey, tier.ToString())) {
            return;
        }
    }

    internal void SetTier(ETier eTier = ETier.Tier1) => SetTier((int)eTier);
    
    internal void SetChallenge(ChallengeData challengeData) {
        if (LobbyOwnerUserId != LocalSteamIdentity.UserId) {
            return;
        }

        var challengeName = challengeData != null ? challengeData.name : "";

        ModLogger.Msg($"Requesting challengeData change to: {challengeName}");

        if (!SteamMatchmaking.SetLobbyData(LobbyId, LobbyDataChallengeKey, challengeName)) {
            return;
        }
    }

    internal void SetEndless(bool endless) {
        if (LobbyOwnerUserId != LocalSteamIdentity.UserId) {
            return;
        }

        // Steam updates our copy a moment later, but the button and the start need it now.
        if (SteamMatchmaking.SetLobbyData(LobbyId, LobbyDataEndlessKey, endless.ToString()))
            Endless = endless;
    }

    internal void SetCoopChallenge(Managers.CoopChallenge challenge) {
        if (LobbyOwnerUserId != LocalSteamIdentity.UserId) {
            return;
        }

        if (SteamMatchmaking.SetLobbyData(LobbyId, LobbyDataCoopChallengeKey, ((byte)challenge).ToString()))
            CoopChallenge = challenge;
    }

    internal void SetServerReady(bool serverReady) {
        if (LobbyOwnerUserId != LocalSteamIdentity.UserId) {
            return;
        }

        ModLogger.Msg($"Requesting server ready status change to: {serverReady}");

        if (!SteamMatchmaking.SetLobbyData(LobbyId, LobbyDataServerReadyKey, serverReady.ToString())) {
            return;
        }
    }

    internal void SetJoinable(bool joinable) {
        if (LobbyOwnerUserId != LocalSteamIdentity.UserId) {
            return;
        }

        ModLogger.Msg($"Requesting lobby joinable change to: {joinable}");

        if (!SteamMatchmaking.SetLobbyJoinable(LobbyId, joinable)) {
            ModLogger.Error($"[{nameof(SetJoinable)}] Failed to set lobby joinable={joinable} on {LobbyId}");
        }
    }

    internal void MarkQuickplayStarted() => SetQuickplayState(QuickplayStateStarted);

    internal void ExpireQuickplayListing() {
        SetQuickplayState(QuickplayStateExpired);
        SetJoinable(false);
    }

    private void SetQuickplayState(string state) {
        if (!OwnedByUs() || !IsQuickplay)
            return;

        if (!SteamMatchmaking.SetLobbyData(LobbyId, LobbyDataQuickplayStateKey, state)) {
            ModLogger.Error($"[{nameof(SetQuickplayState)}] Failed to set Quickplay state '{state}' on lobby {LobbyId}");
            return;
        }

        QuickplayState = state;
    }

    internal void SetNetworkLobbyUiType(NetworkLobbyUiType networkLobbyUiType) {
        if (LobbyOwnerUserId != LocalSteamIdentity.UserId) {
            return;
        }

        ModLogger.Msg($"Requesting network lobby UI type change to: {networkLobbyUiType}");
        if (!SteamMatchmaking.SetLobbyData(LobbyId, LobbyDataNetworkLobbyUiTypeKey, networkLobbyUiType.ToString())) {
            return;
        }
    }

    internal void MemberSetReady(bool isReady) {
        ModLogger.Msg($"Requesting member ready status change to: {isReady}");

        SteamMatchmaking.SetLobbyMemberData(LobbyId, LobbyMemberDataReadyKey, isReady.ToString());

        // Steam updates this later, so change our own copy now. The host has to see right away that
        // it's ready.
        var localMember = GetMember(LocalSteamIdentity.UserId);
        if (localMember != null && localMember.IsReady != isReady) {
            localMember.IsReady = isReady;
            OnUpdateMemberData?.Invoke(this, localMember);
        }
    }

    internal void MemberSetCharacter(ECharacter eCharacter = ECharacter.Fox) {
        ModLogger.Msg($"Requesting character change to: {eCharacter}");

        SteamMatchmaking.SetLobbyMemberData(LobbyId, LobbyMemberDataCharacterKey, eCharacter.ToString());
    }

    internal void MemberSetHat(Assets.Scripts._Data.Hats.EHat eHat) {
        ModLogger.Msg($"Requesting hat change to: {eHat}");

        SteamMatchmaking.SetLobbyMemberData(LobbyId, LobbyMemberDataHatKey, eHat.ToString());
    }

    internal void MemberSetSkinType(ESkinType eSkinType = ESkinType.Default) {
        ModLogger.Msg($"Requesting skin type change to: {eSkinType}");

        SteamMatchmaking.SetLobbyMemberData(LobbyId, LobbyMemberDataSkinTypeKey, eSkinType.ToString());
    }

    internal void MemberKick(CSteamID steamUserId) {
        if (LobbyOwnerUserId != LocalSteamIdentity.UserId || steamUserId == CSteamID.Nil || !HasMember(steamUserId)) {
            return;
        }

        var command = $"/kick {steamUserId.m_SteamID}";
        var buffer = Encoding.UTF8.GetBytes(command);
        if (!SteamMatchmaking.SendLobbyChatMsg(LobbyId, buffer, buffer.Length))
            ModLogger.Msg($"Failed to request to kick {steamUserId.m_SteamID}");
    }

    internal void MemberBan(CSteamID steamUserId) {
        if (LobbyOwnerUserId != LocalSteamIdentity.UserId || steamUserId == CSteamID.Nil || !HasMember(steamUserId)) {
            return;
        }

        var command = $"/ban {steamUserId.m_SteamID}";
        var buffer = Encoding.UTF8.GetBytes(command);
        if (!SteamMatchmaking.SendLobbyChatMsg(LobbyId, buffer, buffer.Length))
            ModLogger.Msg($"Failed to request to ban {steamUserId.m_SteamID}");
    }

    internal bool AreAllMembersReady() {
        lock (_syncRoot) {
            // No LINQ, this runs often.
            for (int i = 0; i < _members.Count; i++)
            {
                var member = _members[i];
                if (member == null || !member.IsReady)
                    return false;
            }
            return true;
        }
    }

    internal void Reset() {
        if (_created) {
            SteamNetworkManager.DestroyServer();
        } else {
            SteamNetworkManager.DestroyClient();
        }

        UnsubscribeFromCallbacksAndCallResults();

        lock (_syncRoot) {
            _members?.Clear();
        }

        LobbyId = CSteamID.Nil;
        LobbyOwnerUserId = CSteamID.Nil;

        Instance = null;
    }

    private void UnsubscribeFromCallbacksAndCallResults() {
        SteamMatchmakingImpl.OnLobbyChatUpdateMemberEntered -= OnLobbyChatUpdateMemberEntered;
        SteamMatchmakingImpl.OnLobbyChatUpdateMemberLeft -= OnLobbyChatUpdateMemberLeft;
        SteamMatchmakingImpl.OnLobbyChatUpdateMemberDisconnected -= OnLobbyChatUpdateMemberDisconnected;
        SteamMatchmakingImpl.OnLobbyChatUpdateMemberKicked -= OnLobbyChatUpdateMemberKicked;
        SteamMatchmakingImpl.OnLobbyChatUpdateMemberBanned -= OnLobbyChatUpdateMemberBanned;
        SteamMatchmakingImpl.OnLobbyDataUpdateLobby -= OnLobbyDataUpdateLobby;
        SteamMatchmakingImpl.OnLobbyDataUpdateMember -= OnLobbyDataUpdateMember;
        SteamMatchmakingImpl.OnLobbyChatMsg -= OnLobbyChatMsg;
    }
}

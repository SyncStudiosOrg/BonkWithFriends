using Megabonk.BonkWithFriends.Steam;
using Il2CppInterop.Runtime.Attributes;
using Megabonk.BonkWithFriends;
using Il2CppInterop.Runtime.Injection;
using Megabonk.BonkWithFriends.HarmonyPatches.Combat;
using Megabonk.BonkWithFriends.HarmonyPatches.Items;
using Megabonk.BonkWithFriends.Managers.Enemies;
using Megabonk.BonkWithFriends.Net;
using Megabonk.BonkWithFriends.Networking.Steam;
using Megabonk.BonkWithFriends.Player;
using Megabonk.BonkWithFriends.UI;
using Steamworks;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;
using Megabonk.BonkWithFriends.HarmonyPatches.Enemies;
using Megabonk.BonkWithFriends.Managers;
using Megabonk.BonkWithFriends.Managers.Player;
using Megabonk.BonkWithFriends.Managers.Server;
using UnityEngine;
using UnityEngine.SceneManagement;
using Megabonk.BonkWithFriends.Managers.World;
using Rewired;

namespace Megabonk.BonkWithFriends.Steam;

[RegisterTypeInIl2Cpp]
internal sealed class BWFSteamManager : MonoBehaviour {
    private const uint CMegabonkSteamAppId = 3405340;
    private static readonly AppId_t MegabonkSteamAppId = new AppId_t(CMegabonkSteamAppId);

    internal static BWFSteamManager Instance { get; set; }

    internal bool Initialized { get; set; }

    internal CSteamID CurrentUserId { get; set; }
    [HideFromIl2Cpp] internal SteamNetworkLobby Lobby { get; set; }
    [HideFromIl2Cpp] internal SteamNetworkServer Server { get; set; }
    [HideFromIl2Cpp] internal SteamNetworkClient Client { get; set; }

    internal SteamAvatarImageCache AvatarImageCache { get; set; }

    public BWFSteamManager(IntPtr intPtr) : base(intPtr) { }

    public BWFSteamManager() : base(ClassInjector.DerivedConstructorPointer<BWFSteamManager>()) => ClassInjector.DerivedConstructorBody(this);

    private void Awake() {
        if (Instance is not null) {
            DestroyImmediate(Instance);
            return;
        }

        Instance = this;
    }

    private void Start() {
        SetupSteamApi();

        if (!Initialized) {
            ModLogger.Error($"[{nameof(SteamManager)}.{nameof(Start)}] Aborting setting up further steam integrations..");
            return;
        }

        SetupSteamComponents();
        SetupSteamImplementations();
    }

    // Checks that the user owns the game with an encrypted ticket. GetAppID() can be faked, this
    // can't.
    private bool VerifySteamOwnership() {
        try {
            byte[] ticketData = new byte[1024];
            uint ticketLength = 0;
            var networkIdentity = new SteamNetworkingIdentity();
            HAuthTicket authTicket = SteamUser.GetAuthSessionTicket(ticketData, 1024, out ticketLength, ref networkIdentity);

            if (authTicket == HAuthTicket.Invalid || ticketLength == 0) {
                ModLogger.Error("[VerifySteamOwnership] Failed to get auth session ticket");
                return false;
            }
            
            SteamUser.CancelAuthTicket(authTicket);

            ModLogger.Msg("[VerifySteamOwnership] Steam ownership verified via auth ticket");
            return true;

        } catch (Exception ex) {
            ModLogger.Error($"[VerifySteamOwnership] Exception during verification.", ex);
            return false;
        }
    }

    private void SetupSteamApi() {
        if (!Packsize.Test()) {
            ModLogger.Error($"[{nameof(SteamManager)}.{nameof(SetupSteamApi)}] Packsize failed!");
            return;
        }

        if (!DllCheck.Test()) {
            ModLogger.Error($"[{nameof(SteamManager)}.{nameof(SetupSteamApi)}] DllCheck failed!");
            return;
        }

        if (SteamAPI.RestartAppIfNecessary(MegabonkSteamAppId)) {
            ModLogger.Error($"[{nameof(SteamManager)}.{nameof(SetupSteamApi)}] Steam not available or game was started through the executable!");
            Application.Quit();
            return;
        }

        if (!(Initialized = SteamAPI.Init())) {
            ModLogger.Error($"[{nameof(SteamManager)}.{nameof(SetupSteamApi)}] Couldn't initialize SteamAPI!");
            return;
        }

        if (!VerifySteamOwnership()) {
            ModLogger.Error($"[{nameof(SteamManager)}.{nameof(SetupSteamApi)}] Steam ownership verification failed!");

            ToastNotification.Show("BonkWithFriends multiplayer requires legitimate game ownership.\nPlease purchase and launch Megabonk through Steam.", 10f);

            Initialized = false;
            SteamAPI.Shutdown();
            return;
        }

        var currentAppId = SteamUtils.GetAppID();
        if (currentAppId != MegabonkSteamAppId) {
            ModLogger.Warning($"[{nameof(SteamManager)}.{nameof(SetupSteamApi)}] Running under AppID {currentAppId.m_AppId} (expected {CMegabonkSteamAppId})");
            Initialized = false;
            SteamAPI.Shutdown();
            return;
        }

        CurrentUserId = LocalSteamIdentity.UserId;

        ModLogger.Msg($"[{nameof(SteamManager)}.{nameof(SetupSteamApi)}] SteamAPI initialized! (Name: {SteamFriends.GetPersonaName()}, ID: {CurrentUserId})");
    }

    private static void SteamNetworkingSocketsDebugOutput(ESteamNetworkingSocketsDebugOutputType nType, StringBuilder pszMsg) {
        if (pszMsg == null || pszMsg.Length <= 0)
            return;

        switch (nType) {
            case ESteamNetworkingSocketsDebugOutputType.k_ESteamNetworkingSocketsDebugOutputType_Bug:
            case ESteamNetworkingSocketsDebugOutputType.k_ESteamNetworkingSocketsDebugOutputType_Error:
                ModLogger.Error($"{pszMsg.ToString()}");
                break;
            case ESteamNetworkingSocketsDebugOutputType.k_ESteamNetworkingSocketsDebugOutputType_Important:
            case ESteamNetworkingSocketsDebugOutputType.k_ESteamNetworkingSocketsDebugOutputType_Warning:
                ModLogger.Warning($"{pszMsg.ToString()}");
                break;
            case ESteamNetworkingSocketsDebugOutputType.k_ESteamNetworkingSocketsDebugOutputType_None:
            case ESteamNetworkingSocketsDebugOutputType.k_ESteamNetworkingSocketsDebugOutputType_Msg:
            case ESteamNetworkingSocketsDebugOutputType.k_ESteamNetworkingSocketsDebugOutputType_Verbose:
            case ESteamNetworkingSocketsDebugOutputType.k_ESteamNetworkingSocketsDebugOutputType_Debug:
            case ESteamNetworkingSocketsDebugOutputType.k_ESteamNetworkingSocketsDebugOutputType_Everything:
                ModLogger.Msg($"{pszMsg.ToString()}");
                break;
            default:
                break;
        }
    }

    private void SetupSteamComponents() {
        AvatarImageCache = gameObject.AddComponent<SteamAvatarImageCache>();
    }

    private void SetupSteamImplementations() {
        SteamNetworkingImpl.Setup();
        SteamMatchmakingImpl.Setup();
        SteamFriendsImpl.Setup();
        SteamPersonaNameCache.Setup();
    }

    private void FixedUpdate() {
        if (!Initialized)
            return;

        var fixedDeltaTime = Time.fixedDeltaTime;
        var fixedTimeAsDouble = Time.fixedTimeAsDouble;
        Server?.FixedUpdate(fixedDeltaTime, fixedTimeAsDouble);
        Client?.FixedUpdate(fixedDeltaTime, fixedTimeAsDouble);
    }

    private void Update() {
        // SetMode normally does this. Here in case it wasn't on the main thread.
        HarmonyPatches.ModeGatedPatches.EnsureForMode(Megabonk.BonkWithFriends.Networking.Steam.SteamNetworkManager.Mode);

        if (!Initialized)
            return;

        // Times the mod's own work, so we know if a slow frame was us. Almost free when diagnostics
        // are off.
        long modWorkStart = Managers.Diagnostics.PerformanceDiagnostics.BeginModWork();

        CheckInputs();

        SteamAPI.RunCallbacks();

        var deltaTime = Time.deltaTime;
        var timeAsDouble = Time.timeAsDouble;
        Networking.Handlers.EnemyLifecycleReplication.Flush();
        Networking.Handlers.PickupReplication.Flush();
        Server?.Update(deltaTime, timeAsDouble);
        Client?.Update(deltaTime, timeAsDouble);

        Networking.Handlers.EnemyDamageReplication.Tick();
        NetUpdate();
        HarmonyPatches.Combat.RemoteProjectileVisualPatches.Tick();
        HarmonyPatches.Enemies.EnemyVisualThrottlingPatches.Tick();
        HarmonyPatches.Items.TornadoSyncPatches.Tick();
        HarmonyPatches.UI.BossObjectiveSyncPatches.Tick();
        HarmonyPatches.FinalBoss.BossWeaponVisualPatches.Tick();
        HarmonyPatches.Items.ChargeShrineRewardPatches.Tick();
        Networking.Handlers.ContentCheckSystem.Tick();
        Managers.Party.PartyStatus.Tick();
        UI.Party.PartyHud.Tick();
        Managers.Party.TeamStats.Tick();
        Managers.CoopChallenges.Tick();
        Managers.Party.TeamQuests.Tick();
        UI.Party.TeamStatsPanel.Tick();
        Managers.Ping.TeamPingManager.Tick();
        Managers.Player.PlayerInvulnerability.Tick(deltaTime);
        HarmonyPatches.UI.RewardGrace.Tick();
        HarmonyPatches.UI.PickTimer.Tick();

        // After the network update, so new voice packets play this frame.
        Managers.Voice.VoiceChatManager.Instance?.Tick(deltaTime);

        Managers.Diagnostics.PerformanceDiagnostics.EndModWork(modWorkStart);
        Managers.Diagnostics.PerformanceDiagnostics.Tick();
    }

    private void NetUpdate() {
        if (SteamNetworkManager.Mode == SteamNetworkMode.Client && PlayerSceneManager.HasPendingSceneLoad(out string sceneToLoad)) {
            PlayerSceneManager.ClearPendingSceneLoad();
            ModLogger.Msg($"[MP] Executing queued scene load for '{sceneToLoad}'...");
            SceneManager.LoadScene(sceneToLoad);
            return;
        }
        
        if (SteamNetworkManager.Mode == SteamNetworkMode.Server) {
            Managers.MatchContext.Current?.HostEnemies.HostNetworkTick();
            Managers.MatchContext.Current?.EnemyRetarget.Tick();
            Managers.MatchContext.Current?.FinalBossOrbs.SendOrbUpdates();

            // A pickup can be waiting because its collector wasn't ready
            // (TryStartFollowingAuthoritatively). Without this it would stay on the host forever.
            PickupPatches.ProcessPendingFollows();
        } else if (SteamNetworkManager.Mode == SteamNetworkMode.Client) {
            Managers.MatchContext.Current?.TimeSync.Update();
            Managers.MatchContext.Current?.RemoteEnemies.Update();
            
            PickupPatches.ProcessPendingSpawns();
            PickupPatches.ProcessPendingValueUpdates();
            PickupPatches.ProcessPendingFollows();
            PickupPatches.ProcessPendingDespawns();
        }

        if (SteamNetworkManager.Mode != SteamNetworkMode.None)
        {
            Managers.MatchContext.Current?.LocalPlayer.BroadcastPlayerStateChange();
        }
    }

    private void CheckInputs() {
        var playerHelper = ReInput.players;
        if (playerHelper == null)
            return;

        var allPlayers = playerHelper.AllPlayers;
        if (allPlayers == null)
            return;

        var megabonkPlayer = allPlayers[1];
        if (megabonkPlayer == null)
            return;

        var controllerHelper = megabonkPlayer.controllers;
        if (controllerHelper == null)
            return;

        var keyboard = controllerHelper.Keyboard;
        if (keyboard == null)
            return;

        if (keyboard.GetModifierKey(ModifierKey.Control)) {
            if (keyboard.GetKeyDown(KeyCode.Alpha1)) {
                SteamNetworkLobbyManager.CreateLobby();
            }

            if (keyboard.GetKeyDown(KeyCode.Alpha2)) {
                SteamNetworkLobbyManager.OpenInviteDialog();
            }

            // Start game
            if (keyboard.GetKeyDown(KeyCode.Alpha3)) {

            }

            if (keyboard.GetKeyDown(KeyCode.Alpha0)) {
                SteamNetworkLobbyManager.LeaveLobby();
            }
        }
    }

    private void LateUpdate() {
        var deltaTime = Time.deltaTime;
        var timeAsDouble = Time.timeAsDouble;
        Server?.LateUpdate(deltaTime, timeAsDouble);
        Client?.LateUpdate(deltaTime, timeAsDouble);
    }

    private void OnDestroy() {
        SteamAPI.Shutdown();

        RemoveSteamImplementations();
        RemoveSteamComponents();

        Initialized = false;
    }

    private void RemoveSteamImplementations() {
        SteamNetworkLobbyManager.Reset();

        SteamPersonaNameCache.Reset();
        SteamFriendsImpl.Reset();
        SteamMatchmakingImpl.Reset();
        SteamNetworkingImpl.Reset();
    }

    private void RemoveSteamComponents() {
        Destroy(AvatarImageCache);
    }
}

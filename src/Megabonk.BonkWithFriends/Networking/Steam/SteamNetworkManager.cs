


using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Steam;

using Steamworks;

using System;

using UnityEngine;
using UnityEngine.SceneManagement;

namespace Megabonk.BonkWithFriends.Networking.Steam;

internal static class SteamNetworkManager {
    internal static SteamNetworkMode Mode { get; private set; }

    internal static void CreateAndStartServer() {
        var steamManager = BWFSteamManager.Instance;
        if (steamManager == null)
            return;

        if (steamManager.Server != null) {
            DestroyServer();
        }

        var steamNetworkServer = new SteamNetworkServer();
        steamManager.Server = steamNetworkServer;
        steamNetworkServer.StartListening();

        SetMode(SteamNetworkMode.Server);
    }

    internal static void CreateServer() {
        var steamManager = BWFSteamManager.Instance;
        if (steamManager == null)
            return;

        if (steamManager.Server != null) {
            DestroyServer();
        }

        var steamNetworkServer = new SteamNetworkServer();
        steamManager.Server = steamNetworkServer;

        SetMode(SteamNetworkMode.Server);
    }

    internal static void DestroyServer() {
        var steamManager = BWFSteamManager.Instance;
        if (steamManager == null)
            return;

        if (steamManager.Server == null)
            return;
        
        SetMode(SteamNetworkMode.None);

        var steamNetworkServer = steamManager.Server;
        steamNetworkServer.Dispose();
        steamManager.Server = null;
    }

    internal static void CreateClientAndConnect(CSteamID steamUserId) {
        var steamManager = BWFSteamManager.Instance;
        if (steamManager == null)
            return;

        if (steamManager.Client != null) {
            DestroyClient();
        }

        var steamNetworkClient = new SteamNetworkClient();
        steamManager.Client = steamNetworkClient;
        steamNetworkClient.Connect(steamUserId);

        SetMode(SteamNetworkMode.Client);
    }

    internal static void CreateClientAndConnect(CSteamID steamUserId, ClientConnectedDelegate clientConnectedDelegate) {
        var steamManager = BWFSteamManager.Instance;
        if (steamManager == null)
            return;

        if (steamManager.Client != null) {
            DestroyClient();
        }

        var steamNetworkClient = new SteamNetworkClient();
        steamNetworkClient.OnConnected += clientConnectedDelegate;
        steamManager.Client = steamNetworkClient;
        steamNetworkClient.Connect(steamUserId);

        SetMode(SteamNetworkMode.Client);
    }

    internal static void CreateClient() {
        var steamManager = BWFSteamManager.Instance;
        if (steamManager == null)
            return;

        if (steamManager.Client != null) {
            DestroyClient();
        }

        var steamNetworkClient = new SteamNetworkClient();
        steamManager.Client = steamNetworkClient;

        SetMode(SteamNetworkMode.Client);
    }

    internal static void DestroyClient() {
        var steamManager = BWFSteamManager.Instance;
        if (steamManager == null)
            return;

        if (steamManager.Client == null)
            return;

        SetMode(SteamNetworkMode.None);

        var steamNetworkClient = steamManager.Client;
        steamNetworkClient.Dispose();
        steamManager.Client = null;
    }

    internal static void ResetTransport() {
        var steamManager = BWFSteamManager.Instance;
        if (steamManager == null) {
            SetMode(SteamNetworkMode.None);
            return;
        }

        if (steamManager.Server != null) {
            DestroyServer();
        }

        if (steamManager.Client != null) {
            DestroyClient();
        }

        SetMode(SteamNetworkMode.None);
    }

    internal static void StartMultiplayerGame(string sceneName) {
        if (string.IsNullOrWhiteSpace(sceneName))
            throw new ArgumentNullException(nameof(sceneName));

        if (Mode != SteamNetworkMode.Server)
            return;
    }

    private static void SetMode(SteamNetworkMode steamNetworkMode)
    {
        Mode = steamNetworkMode;

        // Install this mode's patches before any game code runs in it. Main thread only, since it
        // writes detours. SteamManager.Update catches the other cases.
        var mainContext = BonkWithFriendsMod.Instance?.MainThreadSyncContext;
        if (mainContext != null && System.Threading.SynchronizationContext.Current == mainContext)
            HarmonyPatches.ModeGatedPatches.EnsureForMode(steamNetworkMode);
    }
}

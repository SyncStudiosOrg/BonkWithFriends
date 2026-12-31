using BepInEx;
using Megabonk.BonkWithFriends.Networking.Messages;
using Megabonk.BonkWithFriends.Networking.Messages.Client;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Steam;
using Megabonk.BonkWithFriends.UI;
using Semver;
using Steamworks;
using System.Reflection;

namespace Megabonk.BonkWithFriends.Networking.Handlers
{
    public static class HandshakeSystem
    {
        private static SemVersion _localVersion;

        // Our version as shown in the lobby, used by Quickplay. Same fields as
        // AreVersionsCompatible, so a lobby that matches can be joined.
        internal static string LocalVersionKey => string.IsNullOrEmpty(_localVersion.Prerelease)
            ? $"{_localVersion.Major}.{_localVersion.Minor}.{_localVersion.Patch}"
            : $"{_localVersion.Major}.{_localVersion.Minor}.{_localVersion.Patch}-{_localVersion.Prerelease}";

        static HandshakeSystem()
        {
            var pluginInfo = typeof(BonkWithFriendsMod).GetCustomAttribute<BepInPlugin>();
            if (pluginInfo != null && SemVersion.TryParse(pluginInfo.Version.ToString(), SemVersionStyles.Strict, out var parsed))
                _localVersion = parsed;
            else
                _localVersion = new SemVersion(0, 0, 0);
        }

        internal static void SendClientHello()
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
                return;

            var msg = new ClientHelloMessage(_localVersion);
            SteamNetworkClient.Instance?.SendMessage(msg);

            ModLogger.Msg($"[HandshakeSystem] Sent ClientHello (version {_localVersion})");
        }

        [NetworkMessageHandler(MessageType.ClientHello)]
        private static void HandleClientHello(SteamNetworkMessage message)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return;

            var msg = message.Deserialize<ClientHelloMessage>();
            var clientVersion = msg.SemVersion;
            var clientSteamId = message.SteamUserId;

            ModLogger.Msg($"[HandshakeSystem] Received ClientHello from {clientSteamId} (version {clientVersion})");

            if (!AreVersionsCompatible(_localVersion, clientVersion))
            {
                ModLogger.Warning(
                    $"[HandshakeSystem] Version mismatch! Server: {_localVersion}, Client: {clientVersion}. Rejecting connection.");

                SteamNetworkServer.Instance?.DisconnectClient(clientSteamId, "Version mismatch");
                return;
            }

            var response = new ServerHelloMessage(_localVersion);
            SteamNetworkServer.Instance?.SendMessage(response, clientSteamId);
            ContentCheckSystem.SendTo(clientSteamId);

            ModLogger.Msg($"[HandshakeSystem] Sent ServerHello to {clientSteamId} (version {_localVersion})");
        }

        [NetworkMessageHandler(MessageType.ServerHello)]
        private static void HandleServerHello(SteamNetworkMessage message)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
                return;

            var msg = message.Deserialize<ServerHelloMessage>();
            var serverVersion = msg.SemVersion;

            ModLogger.Msg($"[HandshakeSystem] Received ServerHello (version {serverVersion})");

            if (!AreVersionsCompatible(_localVersion, serverVersion))
            {
                ModLogger.Error($"[HandshakeSystem] Version mismatch! Client: {_localVersion}, Server: {serverVersion}. Disconnecting.");

                ToastNotification.Show($"Version mismatch!\nYour version: {_localVersion}\nHost version: {serverVersion}\nAll players need the same version.", 5f);

                SteamNetworkLobbyManager.LeaveLobby();
                SteamNetworkManager.DestroyClient();
                return;
            }

            Managers.SharedUnlocks.SendLocal();
            ModLogger.Diag($"[Handshake] Host version accepted; clientVersion={_localVersion}, hostVersion={serverVersion}, host={message.SteamUserId}.");
        }

        // Everything must match exactly, patch and prerelease too. Patch releases change messages
        // (0.5.1 changed enemy damage), so 0.5.0 and 0.5.1 would connect and then lose each other's
        // hits. Build metadata is ignored.
        private static bool AreVersionsCompatible(SemVersion v1, SemVersion v2)
        {
            if (v1 == null || v2 == null)
                return false;

            return v1.Major == v2.Major && v1.Minor == v2.Minor && v1.Patch == v2.Patch
                && v1.Prerelease == v2.Prerelease;
        }
    }
}

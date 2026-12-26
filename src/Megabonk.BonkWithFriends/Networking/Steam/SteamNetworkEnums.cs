using Steamworks;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Megabonk.BonkWithFriends.Networking.Steam;

internal enum SteamNetConnectionEnd {
    Invalid = ESteamNetConnectionEnd.k_ESteamNetConnectionEnd_Invalid,
    Generic = ESteamNetConnectionEnd.k_ESteamNetConnectionEnd_App_Generic,
    ServerShutdown,
    ClientShutdown,
    ExceptionGeneric = ESteamNetConnectionEnd.k_ESteamNetConnectionEnd_AppException_Generic,
    ServerError,
    ClientError
}

internal enum SteamNetworkLobbyState {
    None,
    Searching,
    Leaving,
    InvitePending,
    Joining,
    Joined
}

internal enum SteamNetworkLobbyType {
    Unknown = -1,
    Private,
    FriendsOnly,
    Public
}

internal enum ETier {
    Tier1,
    Tier2,
    Tier3
}

internal enum SteamNetworkMode {
    None,
    Server,
    Client
}

internal enum SteamNetworkServerState {
    None,
    ReadyToListen,
    Listening,
    Error
}

internal enum SteamNetworkClientState {
    None,
    ReadyToConnect,
    Connecting,
    Connected,
    Error
}

internal enum ChatType : byte {
    Text,
    Command
}


using Assets.Scripts._Data;
using Assets.Scripts._Data.Hats;

using Steamworks;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Megabonk.BonkWithFriends.Networking.Steam;

internal sealed class SteamNetworkLobbyMember {
    internal CSteamID LobbyId { get; private set; }
    internal CSteamID UserId { get; private set; }

    internal bool IsReady { get; set; }

    internal ECharacter Character { get; set; }
    internal ESkinType SkinType { get; set; }
    internal EHat Hat { get; set; }

    internal bool HasSelectedCharacter { get; set; }

    internal SteamNetworkLobbyMember(CSteamID steamLobbyId, CSteamID steamUserId) {
        LobbyId = steamLobbyId;
        UserId = steamUserId;
    }
}

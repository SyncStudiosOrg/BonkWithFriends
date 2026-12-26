using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using UnityEngine.Localization.Tables;

namespace Megabonk.BonkWithFriends.Localization.Tables;

internal class MainMenuTable : CustomLocalizationTable {
    internal StringTableEntry Multiplayer;
    internal StringTableEntry Lobby;
    internal StringTableEntry Invite;
    internal StringTableEntry JoinLobby;
    internal StringTableEntry CreateLobby;

    internal MainMenuTable() : base(LocalizationManager.MainMenuTable) {
        Multiplayer = AddEntry($"{LocalizationManager.Prefix}_Multiplayer", "Multiplayer");
        Lobby = AddEntry($"{LocalizationManager.Prefix}_Lobby", "Lobby");
        Invite = AddEntry($"{LocalizationManager.Prefix}_Invite", "Invite");
        JoinLobby = AddEntry($"{LocalizationManager.Prefix}_JoinLobby", "Join lobby");
        CreateLobby = AddEntry($"{LocalizationManager.Prefix}_CreateLobby", "Create lobby");
    }
}

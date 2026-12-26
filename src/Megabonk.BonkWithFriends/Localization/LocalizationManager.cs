using Megabonk.BonkWithFriends.Localization.Tables;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using UnityEngine.Localization.Settings;
using UnityEngine.Localization.Tables;

namespace Megabonk.BonkWithFriends.Localization;

internal static class LocalizationManager {
    internal const string Prefix = nameof(BonkWithFriendsMod);

    internal const string MainMenuTable = "Main Menu";

    internal static MainMenuTable MainMenu;

    internal static bool Initialized { get; private set; }

    internal static void Setup() {
        if (Initialized)
            return;

        MainMenu = new MainMenuTable();

        Initialized = true;
    }
}

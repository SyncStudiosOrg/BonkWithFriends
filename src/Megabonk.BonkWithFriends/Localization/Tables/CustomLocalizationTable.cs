using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using UnityEngine.Localization.Settings;
using UnityEngine.Localization.Tables;

namespace Megabonk.BonkWithFriends.Localization.Tables;

internal class CustomLocalizationTable {
    internal StringTable StringTable { get; private set; }
    internal string TableName { get; private set; }

    internal CustomLocalizationTable(string tableName) {
        TableName = tableName;

        StringTable = LocalizationSettings.StringDatabase.GetTable(TableName);
    }

    internal StringTableEntry GetEntry(string key) {
        return StringTable.GetEntry(key);
    }

    internal StringTableEntry AddEntry(string key, string value) {
        return StringTable.AddEntry(key, value);
    }
}

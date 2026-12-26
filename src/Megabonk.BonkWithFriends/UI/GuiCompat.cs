using UnityEngine;

namespace Megabonk.BonkWithFriends.UI
{
    // IMGUI helpers that avoid members missing in some Unity/IL2CPP versions (GUIContent.none, for
    // example).
    internal static class GuiCompat
    {
        private static GUIContent _emptyContent;
        public static GUIContent Empty => _emptyContent ??= new GUIContent(string.Empty);

        private static GUIStyle _styleNone;
        public static GUIStyle StyleNone => _styleNone ??= new GUIStyle();
    }
}

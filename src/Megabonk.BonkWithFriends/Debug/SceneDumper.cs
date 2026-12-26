using System;
using System.Text;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Megabonk.BonkWithFriends.Managers.Player;
using Megabonk.BonkWithFriends.Player;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Debugging
{
    // Dumps the Camera.main root and the LocalPlayer. Avoids reflection APIs that IL2CPP strips.
    public static class SceneDumper
    {
        public static void Dump(int maxDepth = 3)
        {
            var cam = Camera.main;
            if (cam == null)
            {
                ModLogger.Msg("[DUMP] MainCamera not found.");
            }
            else
            {
                var t = cam.transform;
                ModLogger.Msg($"[DUMP] MainCamera path: {GetPath(t)}");

                var root = t;
                while (root.parent != null) root = root.parent;

                ModLogger.Msg($"[DUMP] Dumping camera root subtree: '{root.name}' (depth {maxDepth})");
                DumpTransform(root, 0, maxDepth);
            }

            var lp = Managers.MatchContext.Current?.LocalPlayer.LocalPlayer;
            if (lp != null)
            {
                ModLogger.Msg($"[DUMP] LocalPlayer bound: '{lp.name}' path: {GetPath(lp.transform)}");
                DumpTransform(lp.transform, 0, 2);
            }
            else
            {
                ModLogger.Msg("[DUMP] LocalPlayer is not bound yet.");
            }
        }

        static void DumpTransform(Transform t, int depth, int maxDepth)
        {
            if (t == null) return;
            var sb = new StringBuilder();
            for (int i = 0; i < depth; i++) sb.Append("  ");
            var go = t.gameObject;

            var comps = go.GetComponents<Component>();
            sb.Append("- ").Append(go.name).Append(" [");
            for (int i = 0; i < comps.Length; i++)
            {
                var c = comps[i];
                if (c == null) continue;
                var tn = c.GetType().Name;
                sb.Append(tn);
                if (i < comps.Length - 1) sb.Append(',');
            }
            sb.Append(']');

            var lower = go.name.ToLowerInvariant();
            if (lower.Contains("player") || lower.Contains("pawn") || lower.Contains("character"))
                sb.Append("  <-- LIKELY PLAYER");

            ModLogger.Msg(sb.ToString());

            if (depth >= maxDepth) return;
            for (int i = 0; i < t.childCount; i++)
                DumpTransform(t.GetChild(i), depth + 1, maxDepth);
        }

        static string GetPath(Transform t)
        {
            var sb = new StringBuilder();
            var stack = new System.Collections.Generic.List<Transform>();
            for (var x = t; x != null; x = x.parent) stack.Add(x);
            for (int i = stack.Count - 1; i >= 0; i--) sb.Append('/').Append(stack[i].name);
            return sb.ToString();
        }
    }
}

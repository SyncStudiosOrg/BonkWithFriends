using HarmonyLib;
using Assets.Scripts.Managers;
using Megabonk.BonkWithFriends.Networking.Steam;
using Rewired.Integration.UnityUI;
using UnityEngine;

namespace Megabonk.BonkWithFriends.HarmonyPatches.UI;

// Keeps a gameplay key press from picking a reward that just opened.
[HarmonyPatch]
internal static class RewardInputGracePatches
{
    private static float _graceUntilRealtime;
    private static string _uiSubmit;
    private static string _uiCancel;

    internal static void Begin()
    {
        if (SteamNetworkManager.Mode == SteamNetworkMode.None)
            return;

        float seconds = Preferences.RewardInputGraceSeconds?.Value ?? 0.8f;
        if (!float.IsFinite(seconds) || seconds <= 0f)
        {
            _graceUntilRealtime = 0f;
            return;
        }

        _graceUntilRealtime = Time.realtimeSinceStartup + seconds;
    }

    private static bool IsGraceActive()
    {
        if (_graceUntilRealtime <= 0f || SteamNetworkManager.Mode == SteamNetworkMode.None)
            return false;

        if (Time.realtimeSinceStartup >= _graceUntilRealtime)
        {
            _graceUntilRealtime = 0f;
            return false;
        }

        return UiManager.Instance?.encounterWindows?.encounterInProgress == true;
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(MyInputManager), nameof(MyInputManager.GetButtonDown))]
    private static bool GetButtonDown_Prefix(string __0, ref bool __result)
    {
        // Block the UI action, not the key itself, which is also jump.
        if (!IsGraceActive())
            return true;
        _uiSubmit ??= MyInputManager.UISubmit;
        _uiCancel ??= MyInputManager.UICancel;
        if (__0 != _uiSubmit && __0 != _uiCancel)
            return true;

        __result = false;
        return false;
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(RewiredStandaloneInputModule), "SendSubmitEventToSelectedObject")]
    private static bool SendSubmitEvent_Prefix(ref bool __result)
    {
        // This reads Rewired.Player directly instead of MyInputManager. Only skip submit/cancel,
        // navigation and the mouse still work.
        if (!IsGraceActive())
            return true;

        __result = false;
        return false;
    }

    internal static void ClearState() => _graceUntilRealtime = 0f;
}

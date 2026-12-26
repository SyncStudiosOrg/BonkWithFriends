using Assets.Scripts.UI.HUD;
using HarmonyLib;
using Megabonk.BonkWithFriends.Managers.Enemies;
using Megabonk.BonkWithFriends.Networking.Steam;
using UnityEngine;

namespace Megabonk.BonkWithFriends.HarmonyPatches.UI;

// Replays the host's objective change without the global minimap event.
[HarmonyPatch]
internal static class BossObjectiveSyncPatches
{
    private static ObjectiveUi _hud;
    private static bool _received;
    private static bool _pending;
    private static bool _openingPortal;
    private static bool _applyingHost;
    private static ulong _sessionId;
    private static int _roundId;
    private static ObjectiveUi _appliedHud;
    private static float _nextAttempt;

    [HarmonyPostfix]
    [HarmonyPatch(typeof(ObjectiveUi), "Awake")]
    private static void OnAwake(ObjectiveUi __instance)
    {
        _hud = __instance;
        // Wait for the next network tick so the HUD is done with Awake/Start.
        if (_received && EnemyMessageStamp.IsCurrent(_sessionId, _roundId))
        {
            _pending = true;
            _nextAttempt = 0f;
        }
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(ObjectiveUi), "OnDestroy")]
    private static void OnDestroy(ObjectiveUi __instance)
    {
        if (_hud == __instance)
            _hud = null;
        if (_appliedHud == __instance)
            _appliedHud = null;
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(ObjectiveUi), nameof(ObjectiveUi.OnBossDefeated))]
    private static bool OnBossDefeated()
    {
        // Pool releases on a client can fire this with an incomplete boss list. The host's message
        // decides instead.
        return _applyingHost || SteamNetworkManager.Mode != SteamNetworkMode.Client ||
            !EnemyMessageStamp.IsCurrent(EnemyMessageStamp.SessionId, EnemyMessageStamp.RoundId);
    }

    internal static void Receive(bool openingPortal, ulong sessionId, int roundId)
    {
        if (SteamNetworkManager.Mode != SteamNetworkMode.Client ||
            !EnemyMessageStamp.IsCurrent(sessionId, roundId))
            return;
        if (_received && _sessionId == sessionId && _roundId == roundId)
            return;

        _received = true;
        _pending = true;
        _openingPortal = openingPortal;
        _sessionId = sessionId;
        _roundId = roundId;
        _appliedHud = null;
        _nextAttempt = 0f;
    }

    internal static void Tick()
    {
        if (!_pending)
            return;
        if (SteamNetworkManager.Mode != SteamNetworkMode.Client ||
            !EnemyMessageStamp.IsCurrent(_sessionId, _roundId))
        {
            ClearState();
            return;
        }
        float now = Time.unscaledTime;
        if (now < _nextAttempt)
            return;
        _nextAttempt = now + 0.2f;
        try
        {
            // Awake usually sets this. The fallback is for a HUD that existed before the mod was
            // enabled.
            if (!_hud)
                _hud = Object.FindObjectOfType<ObjectiveUi>();
            if (!_hud)
                return;
            if (_appliedHud != _hud)
            {
                _applyingHost = true;
                _hud.OnBossDefeated(_openingPortal);
                _appliedHud = _hud;
                ModLogger.Diag($"[BossObjectiveSync] Applied host boss objective; " +
                    $"openingPortal={_openingPortal}, round={_roundId}.");
            }
            _pending = false;
        }
        catch (System.Exception ex)
        {
            ModLogger.Warning($"[BossObjectiveSync] HUD update failed; retrying when ready; " +
                $"openingPortal={_openingPortal}, round={_roundId}, error={ex.GetType().Name}.");
        }
        finally
        {
            _applyingHost = false;
        }
    }

    internal static void ClearState()
    {
        // Keep the cached HUD, it can survive a floor change.
        _received = false;
        _pending = false;
        _openingPortal = false;
        _applyingHost = false;
        _sessionId = 0;
        _roundId = 0;
        _appliedHud = null;
        _nextAttempt = 0f;
    }
}

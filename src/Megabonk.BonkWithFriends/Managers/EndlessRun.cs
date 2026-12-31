using System;
using System.Collections;
using Assets.Scripts._Data.MapsAndStages;
using Assets.Scripts.Actors.Player;
using Assets.Scripts.Managers;
using Megabonk.BonkWithFriends.Networking.Steam;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Managers;

// Endless: beating a map's final boss takes everyone to the next map instead of ending the run.
// Forest and Desert take turns, with all three stages and the final boss each time.
//
// The host decides when a map ends and names the next one in LoadStageMessage. Items carry over
// because the game keeps the inventory between stages.
internal static class EndlessRun
{
    private const float SecondsBeforeLeaving = 2f;
    private const float HpPerMap = 1.5f;
    private const float DamagePerMap = 1.2f;
    private const int LastStageIndex = 2;

    private static bool _enabled;

    internal static bool Active => _enabled && SteamNetworkManager.Mode != SteamNetworkMode.None;

    internal static int MapsCleared { get; private set; }

    // The game treats stage index 0 as a new run and makes its enemies weak. Both are only right on
    // the first map.
    internal static bool IsPastFirstMap => MapsCleared > 0 && Active;

    // A map would look the same every time it comes back without this.
    internal static int MapSeed
    {
        get
        {
            int seed = SteamNetworkLobby.Instance.Seed;
            return IsPastFirstMap ? unchecked(seed + MapsCleared * 104729) & int.MaxValue : seed;
        }
    }

    // Graveyard moves between its rooms in its own way.
    internal static bool Supports(EMap map) => map is EMap.Forest or EMap.Desert;

    internal static void Configure(bool enabled, EMap map)
    {
        _enabled = enabled && Supports(map);
        MapsCleared = 0;
        ModLogger.Diag($"[Endless] enabled={_enabled}, requested={enabled}, map={map}.");
    }

    internal static void ClearState()
    {
        _enabled = false;
        MapsCleared = 0;
    }

    internal static EMap NextMap() =>
        MapController.currentMap && MapController.currentMap.eMap == EMap.Forest ? EMap.Desert : EMap.Forest;

    // Everyone does this right before LoadNextStage, which then loads the map's first stage.
    internal static bool EnterMap(EMap map, int mapsCleared)
    {
        var data = DataManager.Instance?.GetMap(map);
        var config = MapController.runConfig;
        if (!data || data.stages == null || data.stages.Length == 0 || config == null)
        {
            ModLogger.Error($"[Endless] Cannot load the next map {map}: its data is missing.");
            return false;
        }

        config.mapData = data;
        config.stageData = data.stages[Math.Clamp(config.mapTierIndex, 0, data.stages.Length - 1)];
        MapController.currentMap = data;
        MapController.isFinalBossStage = false;
        // LoadNextStage adds one.
        MapController.index = -1;
        MapsCleared = mapsCleared;
        ModLogger.Diag($"[Endless] Entering {map}, map {mapsCleared + 1} of this run.");
        return true;
    }

    // The final boss portal was used. Clients only play the teleport and wait for LoadStage.
    internal static void LeaveFinalStage()
    {
        try
        {
            var player = MyPlayer.Instance;
            if (player && !player.IsDead())
                player.TeleportPlayerNextStage();
        }
        catch (Exception ex)
        {
            ModLogger.Warning("[Endless] Could not play the teleport effect.", ex);
        }

        if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            CoroutineRunner.Start(LoadNextMapSoon(MatchContext.Current));
    }

    private static IEnumerator LoadNextMapSoon(MatchContext match)
    {
        // Same wait as the normal portal. Real time, so a pause can't hold it up.
        yield return new WaitForSecondsRealtime(SecondsBeforeLeaving);
        if (!Active || match == null || MatchContext.Current != match ||
            match.GameState.State != GameLifecycleState.GameStarted || !MapController.isFinalBossStage)
            yield break;

        MapController.LoadNextStage();
    }

    // From the second map on, every stage counts as a third stage. Otherwise enemy health would
    // drop to less than a hundredth on every new map (IDA: the stage bonus is 0, 27 and 145).
    internal static void ThirdStageStats_Prefix(out int __state)
    {
        __state = int.MinValue;
        if (!IsPastFirstMap)
            return;
        __state = MapController.index;
        MapController.index = LastStageIndex;
    }

    internal static void Hp_Finalizer(int __state, ref float __result) =>
        RestoreAndScale(__state, ref __result, HpPerMap);

    internal static void Damage_Finalizer(int __state, ref float __result) =>
        RestoreAndScale(__state, ref __result, DamagePerMap);

    private static void RestoreAndScale(int index, ref float value, float perMap)
    {
        if (index == int.MinValue)
            return;
        MapController.index = index;
        value = (float)Math.Min(float.MaxValue, value * Math.Pow(perMap, MapsCleared));
    }
}

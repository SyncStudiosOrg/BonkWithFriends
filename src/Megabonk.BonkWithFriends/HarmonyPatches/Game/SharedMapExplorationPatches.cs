using System.Collections.Generic;
using Assets.Scripts.Saves___Serialization.Progression.Challenges;
using HarmonyLib;
using Megabonk.BonkWithFriends.Managers;
using Megabonk.BonkWithFriends.MonoBehaviours.Player;
using Megabonk.BonkWithFriends.Networking.Steam;
using UnityEngine;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Game;

[HarmonyPatch(typeof(FullMap), nameof(FullMap.FixedUpdate))]
internal static class SharedMapExplorationPatches
{
    private static readonly List<NetworkedPlayer> Players = new(4);
    private static float _nextRevealTime;

    [HarmonyPrefix]
    private static void Prefix(FullMap __instance)
    {
        var context = MatchContext.Current;
        if (SteamNetworkManager.Mode == SteamNetworkMode.None
            || context?.GameState.State != GameLifecycleState.GameStarted)
            return;

        float now = Time.unscaledTime;
        if (now < _nextRevealTime || !__instance.fogTexture)
            return;
        _nextRevealTime = now + 0.2f;
        if (ChallengesTracker.HasChallengeModifier("blind"))
            return;

        Players.Clear();
        context.RemotePlayers.FillAlivePlayers(Players);
        try
        {
            foreach (var player in Players)
            {
                if (player && player.ModelInstance)
                    QueueTeammateCell(__instance, player.transform.position);
            }
        }
        finally
        {
            Players.Clear();
        }
        // Vanilla FixedUpdate reveals the whole queue when a map is open. That saves a texture
        // upload per teammate and keeps exploration while it's closed.
    }

    private static void QueueTeammateCell(FullMap map, Vector3 position)
    {
        // QueueRevealFog checks movement with MyPlayer.Instance even when given another position
        // (IDA, 1.0.69). Queue the cell ourselves without changing lastPos.
        float size = map.worldSize;
        int resolution = map.textureSize;
        var visited = map.visitedCords;
        var revealed = map.revealedIndices;
        if (size <= 0f || resolution <= 0 || visited == null || revealed == null)
            return;

        float half = size * 0.5f;
        if (position.x < -half || position.x >= half || position.z < -half || position.z >= half)
            return;

        int x = (int)((position.x + half) / size * resolution);
        int z = (int)((position.z + half) / size * resolution);
        int index = x + z * resolution;
        if (index < 0 || index >= visited.Length || visited[index])
            return;

        visited[index] = true;
        revealed.Add(index);
    }

    internal static void ClearState()
    {
        Players.Clear();
        _nextRevealTime = 0f;
    }
}

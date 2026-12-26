using Megabonk.BonkWithFriends.Steam;
using System;
using System.Collections.Generic;
using Assets.Scripts.Actors.Player;
using Megabonk.BonkWithFriends.Networking.Steam;
using Steamworks;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Managers.Enemies
{
    internal static class EnemyTargetTracker
    {
        // Network enemy id -> target's Steam id. Clients keep their own vanilla enemy.id.
        private static readonly Dictionary<uint, ulong> _targets = new(64);

        // A stack, because attacks can nest (an Init called from a coroutine's MoveNext).
        private struct RetargetBracket
        {
            internal ulong Target;
            internal IntPtr LocalPlayerPointer;
            internal Transform Transform;
        }

        private static readonly Stack<RetargetBracket> _activeStack = new(8);
        internal static IntPtr ActiveLocalPlayerPointer { get; private set; }
        internal static Transform ActiveTransform { get; private set; }

        internal static int ActiveDepth => _activeStack.Count;

        internal static ulong ActiveTarget { get; private set; }

        internal static void SetTarget(uint enemyId, ulong steamId)
        {
            if (enemyId == 0)
                return;
            _targets[enemyId] = steamId;
        }

        internal static ulong GetTarget(uint enemyId)
        {
            return _targets.TryGetValue(enemyId, out var steamId) ? steamId : 0;
        }

        internal static void ClearEnemy(uint enemyId)
        {
            _targets.Remove(enemyId);
        }

        // Called by each attack's prefix. Push even when steamId is 0 (no redirect), so Pop stays
        // balanced.
        internal static void Push(ulong steamId)
        {
            var bracket = new RetargetBracket { Target = steamId };
            // Look up the player before pushing, since the lookup reads transforms too. Done again
            // for every MoveNext.
            if (steamId != 0 && SteamNetworkLobbyManager.State == SteamNetworkLobbyState.Joined
                && steamId != LocalSteamIdentity.UserId.m_SteamID)
            {
                var localPlayer = MyPlayer.Instance;
                var remote = MatchContext.Current?.RemotePlayers.GetPlayer(new CSteamID(steamId));
                var rb = remote?.CachedRigidbody;
                if (localPlayer && rb)
                {
                    bracket.LocalPlayerPointer = localPlayer.Pointer;
                    bracket.Transform = rb.transform;
                }
            }

            _activeStack.Push(bracket);
            SetActive(bracket);
        }

        internal static void Pop()
        {
            if (_activeStack.Count == 0)
                return;
            _activeStack.Pop();
            SetActive(_activeStack.Count > 0 ? _activeStack.Peek() : default);
        }

        private static void SetActive(RetargetBracket bracket)
        {
            ActiveTarget = bracket.Target;
            ActiveLocalPlayerPointer = bracket.LocalPlayerPointer;
            ActiveTransform = bracket.Transform;
        }

        internal static void Reset()
        {
            _targets.Clear();
            _activeStack.Clear();
            SetActive(default);
        }
    }
}

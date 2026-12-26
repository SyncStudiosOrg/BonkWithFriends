using System;
using System.Collections.Generic;
using Megabonk.BonkWithFriends.MonoBehaviours.Player;
using Steamworks;

namespace Megabonk.BonkWithFriends.Managers.Player
{
    public static class RemotePlayerContext
    {
        private struct ContextEntry
        {
            internal ulong Owner;
            internal NetworkedPlayer Player;
        }

        private static readonly List<ContextEntry> _stack = new(8);

        // Hot path, checked on every Transform read.
        internal static bool IsActive => _stack.Count > 0;

        public static PopScope Push(ulong steamId)
        {
            PushUnscoped(steamId);
            return new PopScope();
        }

        // Harmony patches use this one and call Pop in both the postfix and the finalizer.
        public static void PushUnscoped(ulong steamId)
        {
            _stack.Add(new ContextEntry { Owner = steamId });
        }

        internal static bool TryGetCurrentPlayer(out NetworkedPlayer player)
        {
            player = null;
            if (_stack.Count == 0)
                return false;

            int index = _stack.Count - 1;
            var entry = _stack[index];
            if (!entry.Player)
            {
                entry.Player = MatchContext.Current?.RemotePlayers.GetPlayer(new CSteamID(entry.Owner));
                _stack[index] = entry;
            }
            player = entry.Player;
            return player;
        }

        // Safe on an empty stack.
        public static void Pop()
        {
            if (_stack.Count > 0)
                _stack.RemoveAt(_stack.Count - 1);
        }

        public static bool TryGetCurrent(out ulong steamId)
        {
            if (_stack.Count > 0)
            {
                steamId = _stack[_stack.Count - 1].Owner;
                return true;
            }

            steamId = 0;
            return false;
        }

        public static void Clear()
        {
            _stack.Clear();
        }

        // Returned as a struct so `using` doesn't allocate.
        public struct PopScope : IDisposable
        {
            private bool _disposed;

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                Pop();
            }
        }
    }
}

using System.Collections.Generic;
using Megabonk.BonkWithFriends.Managers;
using Megabonk.BonkWithFriends.Managers.Enemies;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Networking.Steam;

namespace Megabonk.BonkWithFriends.Networking.Handlers;

internal static class EnemyDamageReplication
{
    private static readonly EnemyDamageBatchMessage Requests = new();
    private static readonly EnemyDamageBatchMessage Notifications = new();
    private static readonly Dictionary<uint, (EnemyDamagedMessage Hit, LinkedListNode<uint> Node)> Latest = new();
    private static readonly LinkedList<uint> Pending = new();
    // Host: hits that were waiting when another player hit the same enemy. Sent first and
    // unchanged, so nobody's damage is lost.
    private static readonly List<EnemyDamagedMessage> Displaced = new();
    private static long _nextFlush;

    // Host: one waiting message per enemy. More hits by the same player are added to it, so clients
    // get one combined number. A hit by someone else replaces it, and the old one is still sent.
    internal static void Queue(EnemyDamagedMessage hit)
    {
        if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
        {
            if (!Latest.TryGetValue(hit.EnemyId, out var previous))
            {
                Latest[hit.EnemyId] = (hit, Pending.AddLast(hit.EnemyId));
                return;
            }
            if (ReferenceEquals(previous.Hit, hit))
                return; // already waiting, the caller updated it
            if (previous.Hit.AttackerId == hit.AttackerId
                && previous.Hit.SessionId == hit.SessionId && previous.Hit.RoundId == hit.RoundId)
            {
                previous.Hit.Absorb(hit);
                return;
            }
            Displaced.Add(previous.Hit);
            Latest[hit.EnemyId] = (hit, previous.Node);
        }
        else if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
        {
            if (!Requests.SharesStamp(hit)) FlushRequests();
            Requests.Hits.Add(hit); // never combine these, each one is a damage request
            if (Requests.Hits.Count == EnemyDamageBatchMessage.MaxEntries) FlushRequests();
        }
    }

    // Host: this enemy's waiting message, or null. The caller adds the next hit to it.
    internal static EnemyDamagedMessage PendingHostHit(uint enemyId) =>
        Latest.TryGetValue(enemyId, out var entry) ? entry.Hit : null;

    private static void FlushRequests()
    {
        if (Requests.Hits.Count == 0) return;
        SteamNetworkClient.Instance?.SendMessage(Requests);
        Requests.Hits.Clear();
    }

    internal static void Tick()
    {
        long now = System.Environment.TickCount64;
        if (now < _nextFlush) return;
        _nextFlush = now + 50;
        FlushRequests();
        // These come first, they happened before the hits that replaced them.
        foreach (var displaced in Displaced)
        {
            if (!EnemyMessageStamp.IsCurrent(displaced.SessionId, displaced.RoundId)) continue;
            var target = MatchContext.Current?.HostEnemies.GetTrackedEnemy(displaced.EnemyId);
            if (!target || target.hp <= 0f || !(displaced.ResultHp > 0f)) continue; // the death or despawn message handles this
            if (!Notifications.SharesStamp(displaced)) FlushNotifications();
            Notifications.Hits.Add(displaced);
            if (Notifications.Hits.Count == EnemyDamageBatchMessage.MaxEntries) FlushNotifications();
        }
        Displaced.Clear();
        // Limited per send. Whatever is left keeps collecting hits.
        int visits = System.Math.Min(128, Pending.Count);
        for (int i = 0; i < visits; i++)
        {
            uint id = Pending.First.Value;
            Pending.RemoveFirst();
            if (!Latest.Remove(id, out var entry)) continue;
            var hit = entry.Hit;
            if (!EnemyMessageStamp.IsCurrent(hit.SessionId, hit.RoundId)) continue;
            var enemy = MatchContext.Current?.HostEnemies.GetTrackedEnemy(id);
            if (!enemy || enemy.hp <= 0f) continue; // the death or despawn message handles this
            hit.ResultHp = enemy.hp;
            if (!Notifications.SharesStamp(hit)) FlushNotifications();
            Notifications.Hits.Add(hit);
            if (Notifications.Hits.Count == EnemyDamageBatchMessage.MaxEntries) FlushNotifications();
        }
        FlushNotifications();
    }

    private static void FlushNotifications()
    {
        if (Notifications.Hits.Count == 0) return;
        SteamNetworkServer.Instance?.BroadcastMessage(Notifications);
        Notifications.Hits.Clear();
    }

    internal static void Forget(uint id)
    {
        if (Latest.Remove(id, out var entry)) Pending.Remove(entry.Node);
    }

    internal static void Clear()
    {
        Requests.Hits.Clear(); Notifications.Hits.Clear(); Latest.Clear(); Pending.Clear(); Displaced.Clear(); _nextFlush = 0;
    }
}

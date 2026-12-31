using System;
using System.Collections.Generic;
using Assets.Scripts.Saves___Serialization.Progression.Stats;
using Megabonk.BonkWithFriends.Managers.Enemies;
using Megabonk.BonkWithFriends.Networking.Messages;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Networking.Steam;
using Megabonk.BonkWithFriends.Steam;
using Steamworks;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Managers.Party;

// Damage, kills and revives per player for the end screen. Everyone counts their own from the
// game's run stats, so the numbers match their own damage list, and sends them every few seconds.
// That way players who left early are still listed.
internal static class TeamStats
{
    internal sealed class Entry
    {
        internal ulong SteamId;
        internal string Name;
        internal Color Color;
        internal float Damage;
        internal int Kills;
        internal int Revives;
        internal int[] QuestStats;

        internal int Get(EMyStat stat)
        {
            int index = Array.IndexOf(TeamStats.QuestStats, stat);
            return QuestStats == null || index < 0 ? 0 : QuestStats[index];
        }
    }

    // The run stats that team quests need from everyone.
    internal static readonly EMyStat[] QuestStats =
    {
        EMyStat.eliteKills, EMyStat.minibossKills, EMyStat.chestsOpened, EMyStat.shrineCharge,
        EMyStat.shrineChallenge, EMyStat.potsBroken, EMyStat.goldEarned, EMyStat.crits,
        EMyStat.powerupsUsed
    };

    private const float SendInterval = 5f;

    private static readonly Dictionary<ulong, Entry> Entries = new();
    private static int _localRevives;
    private static float _nextSend;

    // Goes up with every change, so the end screen knows when to redraw.
    internal static int Version { get; private set; }

    internal static void Tick()
    {
        if (SteamNetworkManager.Mode == SteamNetworkMode.None ||
            MatchContext.Current?.GameState.HasGameStarted != true)
            return;

        float now = Time.unscaledTime;
        if (now < _nextSend)
            return;
        _nextSend = now + SendInterval;
        PublishLocal();
    }

    internal static void AddLocalRevive() => _localRevives++;

    internal static void FillSortedByDamage(List<Entry> results)
    {
        results.Clear();
        results.AddRange(Entries.Values);
        results.Sort((a, b) => b.Damage.CompareTo(a.Damage));
    }

    // Also called when the end screen opens, so the last few seconds count.
    internal static void PublishLocal()
    {
        if (SteamNetworkManager.Mode == SteamNetworkMode.None)
            return;

        try
        {
            var msg = new PlayerRunStatsMessage
            {
                SessionId = EnemyMessageStamp.SessionId,
                RoundId = EnemyMessageStamp.RoundId,
                SteamUserId = LocalSteamIdentity.UserId.m_SteamID,
                Damage = LocalDamage(),
                Kills = RunStats.GetStat(EMyStat.kills),
                Revives = _localRevives
            };
            for (int i = 0; i < QuestStats.Length; i++)
                msg.QuestStats[i] = RunStats.GetStat(QuestStats[i]);
            if (!Store(msg))
                return;

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
                SteamNetworkServer.Instance?.BroadcastMessage(msg);
            else
                SteamNetworkClient.Instance?.SendMessage(msg);
        }
        catch (Exception ex)
        {
            ModLogger.Warning("[TeamStats] Could not send our run stats.", ex);
        }
    }

    [NetworkMessageHandler(MessageType.PlayerRunStats)]
    private static void Receive(SteamNetworkMessage message)
    {
        var msg = message.Deserialize<PlayerRunStatsMessage>();
        // From the last floor or run. The next one follows in a few seconds.
        if (!EnemyMessageStamp.IsCurrent(msg.SessionId, msg.RoundId) || !float.IsFinite(msg.Damage))
            return;

        if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
        {
            // Don't trust the player id in the message, use the sender's.
            msg.SteamUserId = message.SteamUserId.m_SteamID;
            SteamNetworkServer.Instance?.BroadcastMessageExcept(msg, message.SteamUserId);
        }

        if (msg.SteamUserId == 0 || msg.SteamUserId == LocalSteamIdentity.UserId.m_SteamID)
            return;
        Store(msg);
    }

    internal static void ClearState()
    {
        Entries.Clear();
        _localRevives = 0;
        _nextSend = 0f;
        Version++;
    }

    private static bool Store(PlayerRunStatsMessage msg)
    {
        ulong steamId = msg.SteamUserId;
        bool isNew = !Entries.TryGetValue(steamId, out var entry);
        if (isNew)
            Entries[steamId] = entry = new Entry { SteamId = steamId };
        else if (entry.Damage == msg.Damage && entry.Kills == msg.Kills && entry.Revives == msg.Revives &&
                 entry.QuestStats.AsSpan().SequenceEqual(msg.QuestStats))
            return false;

        // Kept here, because both are gone once a player has left.
        string name = SteamPersonaNameCache.GetOrRequestName(new CSteamID(steamId));
        if (!string.IsNullOrWhiteSpace(name))
            entry.Name = name;
        var remotePlayers = MatchContext.Current?.RemotePlayers;
        if (isNew)
            entry.Color = steamId == LocalSteamIdentity.UserId.m_SteamID || remotePlayers == null
                ? Color.white
                : remotePlayers.GetPlayerColor(steamId);

        entry.Damage = msg.Damage;
        entry.Kills = msg.Kills;
        entry.Revives = msg.Revives;
        entry.QuestStats = msg.QuestStats;
        Version++;
        return true;
    }

    private static float LocalDamage()
    {
        var sources = RunStats.damageSources;
        if (sources == null)
            return 0f;

        float total = 0f;
        foreach (var pair in sources)
        {
            if (pair.Value != null)
                total += pair.Value.damage;
        }
        return total;
    }
}

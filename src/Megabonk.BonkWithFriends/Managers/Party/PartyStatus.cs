using Megabonk.BonkWithFriends.Steam;
using System;
using System.Collections.Generic;
using Megabonk.BonkWithFriends.Networking.Messages;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Networking.Steam;
using Steamworks;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Managers.Party
{
    internal static class PartyStatus
    {
        internal sealed class Loadout
        {
            internal int Level;
            internal float Difficulty;
            internal readonly List<PlayerLoadoutMessage.Entry> Weapons = new();
            internal readonly List<PlayerLoadoutMessage.Entry> Tomes = new();
            internal int Version;
        }

        private const float LoadoutPollInterval = 0.5f;
        private const float LoadoutResendInterval = 10f;
        private const float PingBroadcastInterval = 2f;

        private static readonly Dictionary<ulong, Loadout> Loadouts = new();
        private static readonly Dictionary<ulong, int> HostPings = new();

        private static readonly PlayerLoadoutMessage LocalMessage = new();
        private static readonly PartyPingMessage _pingMessage = new();
        // Reused for every loadout packet. The host relays it before the entries are copied out, so
        // that's safe.
        private static readonly PlayerLoadoutMessage _loadoutScratch = new();
        private static readonly PartyPingMessage _pingScratch = new();
        private static readonly List<PlayerLoadoutMessage.Entry> ScratchWeapons = new();
        private static readonly List<PlayerLoadoutMessage.Entry> ScratchTomes = new();
        private static readonly List<PartyPingMessage.Entry> ScratchPings = new();
        private static readonly List<MonoBehaviours.Player.NetworkedPlayer> RosterScratch = new(4);
        private static bool _hasSentLoadout;
        private static float _nextLoadoutPoll;
        private static float _nextLoadoutResend;
        private static float _nextPingBroadcast;

        internal static bool TryGetLoadout(ulong steamId, out Loadout loadout) => Loadouts.TryGetValue(steamId, out loadout);

        // In ms.
        internal static bool TryGetPing(ulong steamId, out int ping)
        {
            ping = 0;
            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
                return SteamNetworkServer.Instance?.TryGetPing(new CSteamID(steamId), out ping) == true;

            if (SteamNetworkManager.Mode != SteamNetworkMode.Client ||
                SteamNetworkClient.Instance?.TryGetPing(out int hostPing) != true)
                return false;

            var lobby = SteamNetworkLobby.Instance;
            if (lobby != null && lobby.LobbyOwnerUserId.m_SteamID == steamId)
            {
                ping = hostPing;
                return true;
            }

            // Other clients' data goes through the host, so add both pings.
            if (!HostPings.TryGetValue(steamId, out int theirPing))
                return false;
            ping = hostPing + theirPing;
            return true;
        }

        internal static void Tick()
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None ||
                MatchContext.Current?.GameState.HasGameStarted != true)
                return;

            float now = Time.unscaledTime;
            if (now >= _nextLoadoutPoll)
            {
                _nextLoadoutPoll = now + LoadoutPollInterval;
                try
                {
                    PublishLocalLoadout(now);
                }
                catch (Exception ex)
                {
                    ModLogger.Warning("[PartyStatus] Could not publish the local loadout.", ex);
                    _nextLoadoutPoll = now + LoadoutResendInterval;
                }
            }

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server && now >= _nextPingBroadcast)
            {
                _nextPingBroadcast = now + PingBroadcastInterval;
                BroadcastPings();
            }
        }

        private static void PublishLocalLoadout(float now)
        {
            var inventory = MatchContext.Current?.LocalPlayer?.GetPlayerInventory();
            if (inventory == null)
                return;

            ScratchWeapons.Clear();
            var weapons = inventory.weaponInventory?.weapons;
            if (weapons != null)
            {
                foreach (var pair in weapons)
                {
                    var weapon = pair.Value;
                    if (weapon == null) continue;
                    ScratchWeapons.Add(new PlayerLoadoutMessage.Entry { Type = ClampByte((int)pair.Key), Level = ClampByte(weapon.level) });
                }
            }

            ScratchTomes.Clear();
            var tomes = inventory.tomeInventory?.tomeLevels;
            if (tomes != null)
            {
                foreach (var pair in tomes)
                    ScratchTomes.Add(new PlayerLoadoutMessage.Entry { Type = ClampByte((int)pair.Key), Level = ClampByte(pair.Value) });
            }

            int level = inventory.playerXp != null ? inventory.playerXp.level : 0;
            float difficulty = HarmonyPatches.Game.TeamDifficultyPatches.LocalDifficulty();
            if (!float.IsFinite(difficulty)) difficulty = 0f;
            bool changed = !_hasSentLoadout || LocalMessage.Level != level ||
                Mathf.Abs(LocalMessage.Difficulty - difficulty) > 0.0001f ||
                !SameEntries(LocalMessage.Weapons, ScratchWeapons) || !SameEntries(LocalMessage.Tomes, ScratchTomes);
            if (!changed && now < _nextLoadoutResend)
                return;

            LocalMessage.Level = (ushort)Mathf.Clamp(level, 0, ushort.MaxValue);
            LocalMessage.Difficulty = difficulty;
            CopyEntries(ScratchWeapons, LocalMessage.Weapons);
            CopyEntries(ScratchTomes, LocalMessage.Tomes);
            _hasSentLoadout = true;
            _nextLoadoutResend = now + LoadoutResendInterval;

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                LocalMessage.SteamUserId = 0;
                SteamNetworkServer.Instance?.BroadcastMessage(LocalMessage);
            }
            else
            {
                LocalMessage.SteamUserId = LocalSteamIdentity.UserId.m_SteamID;
                SteamNetworkClient.Instance?.SendMessage(LocalMessage);
            }
        }

        private static void BroadcastPings()
        {
            var server = SteamNetworkServer.Instance;
            var remotePlayers = MatchContext.Current?.RemotePlayers;
            if (server == null || remotePlayers == null)
                return;

            ScratchPings.Clear();
            remotePlayers.FillAllPlayers(RosterScratch);
            foreach (var player in RosterScratch)
            {
                if (server.TryGetPing(new CSteamID(player.SteamId), out int ping))
                    ScratchPings.Add(new PartyPingMessage.Entry { SteamUserId = player.SteamId, Ping = (ushort)Mathf.Clamp(ping, 0, ushort.MaxValue) });
            }

            if (ScratchPings.Count == 0)
                return;

            var message = _pingMessage;
            message.Entries.Clear();
            message.Entries.AddRange(ScratchPings);
            server.BroadcastMessage(message);
        }

        [NetworkMessageHandler(MessageType.PlayerLoadout)]
        private static void HandlePlayerLoadout(SteamNetworkMessage message)
        {
            var msg = _loadoutScratch;
            message.Deserialize(msg);

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                msg.SteamUserId = message.SteamUserId.m_SteamID;
                SteamNetworkServer.Instance?.BroadcastMessageExcept(msg, message.SteamUserId);
            }

            ulong owner = msg.SteamUserId != 0 ? msg.SteamUserId : message.SteamUserId.m_SteamID;
            if (owner == 0 || owner == LocalSteamIdentity.UserId.m_SteamID)
                return;

            if (!Loadouts.TryGetValue(owner, out var loadout))
                Loadouts[owner] = loadout = new Loadout();

            loadout.Level = msg.Level;
            loadout.Difficulty = msg.Difficulty;
            CopyEntries(msg.Weapons, loadout.Weapons);
            CopyEntries(msg.Tomes, loadout.Tomes);
            loadout.Version++;
            RefreshTeamDifficulty();
        }

        private static readonly List<float> ScratchDifficulties = new();

        private static void RefreshTeamDifficulty()
        {
            ScratchDifficulties.Clear();
            foreach (var loadout in Loadouts.Values)
                ScratchDifficulties.Add(loadout.Difficulty);
            HarmonyPatches.Game.TeamDifficultyPatches.Refresh(ScratchDifficulties);
        }

        [NetworkMessageHandler(MessageType.PartyPing)]
        private static void HandlePartyPing(SteamNetworkMessage message)
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
                return;

            var msg = _pingScratch;
            message.Deserialize(msg);
            foreach (var entry in msg.Entries)
                HostPings[entry.SteamUserId] = entry.Ping;
        }

        internal static void RemovePlayer(ulong steamId)
        {
            Loadouts.Remove(steamId);
            HostPings.Remove(steamId);
            RefreshTeamDifficulty();
        }

        internal static void ClearState()
        {
            Loadouts.Clear();
            HostPings.Clear();
            HarmonyPatches.Game.TeamDifficultyPatches.ClearState();
            LocalMessage.Weapons.Clear();
            LocalMessage.Tomes.Clear();
            _hasSentLoadout = false;
            _nextLoadoutPoll = 0f;
            _nextLoadoutResend = 0f;
            _nextPingBroadcast = 0f;
        }

        private static byte ClampByte(int value) => (byte)Mathf.Clamp(value, 0, byte.MaxValue);

        private static bool SameEntries(List<PlayerLoadoutMessage.Entry> a, List<PlayerLoadoutMessage.Entry> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                if (a[i].Type != b[i].Type || a[i].Level != b[i].Level)
                    return false;
            }
            return true;
        }

        private static void CopyEntries(List<PlayerLoadoutMessage.Entry> source, List<PlayerLoadoutMessage.Entry> destination)
        {
            destination.Clear();
            destination.AddRange(source);
        }
    }
}

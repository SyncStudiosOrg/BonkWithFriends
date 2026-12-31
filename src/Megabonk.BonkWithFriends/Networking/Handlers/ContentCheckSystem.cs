using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using BepInEx.Unity.IL2CPP;
using Megabonk.BonkWithFriends.Networking.Messages;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Networking.Steam;
using Megabonk.BonkWithFriends.Steam;
using Megabonk.BonkWithFriends.UI;
using Steamworks;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Networking.Handlers;

// Warns the host and a joining player when their games' content differs. Compares the items,
// weapons, enemies and so on that are really loaded instead of the installed mods. Mods that add no
// content don't matter, and two players can have the same mod set up differently.
internal static class ContentCheckSystem
{
    private const float ToastSeconds = 12f;
    // Nobody should be able to flood the host with warnings.
    private const float MinSecondsBetweenReplies = 10f;
    private const int MaxShownNames = 4;
    private const int MaxShownNameLength = 40;

    private static ContentManifestMessage _pendingHost;
    private static readonly Dictionary<ulong, float> LastReplyAt = new();

    // Host, once a client's version is accepted.
    internal static void SendTo(CSteamID client)
    {
        try
        {
            if (IsContentLoaded())
                SteamNetworkServer.Instance?.SendMessage(CreateLocal(), client);
        }
        catch (Exception ex)
        {
            ModLogger.Warning("[ContentCheck] Could not send our content list.", ex);
        }
    }

    [NetworkMessageHandler(MessageType.ContentManifest)]
    private static void Receive(SteamNetworkMessage message)
    {
        if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
        {
            _pendingHost = message.Deserialize<ContentManifestMessage>();
            return;
        }

        if (SteamNetworkManager.Mode != SteamNetworkMode.Server || !IsContentLoaded())
            return;

        ulong sender = message.SteamUserId.m_SteamID;
        float now = Time.unscaledTime;
        if (LastReplyAt.TryGetValue(sender, out float last) && now - last < MinSecondsBetweenReplies)
            return;
        LastReplyAt[sender] = now;

        string name = SteamPersonaNameCache.GetOrRequestName(message.SteamUserId);
        WarnIfDifferent(message.Deserialize<ContentManifestMessage>(), CreateLocal(),
            string.IsNullOrWhiteSpace(name) ? $"Player {sender}" : name);
    }

    // Someone who starts the game from an invite can connect before their content is loaded.
    internal static void Tick()
    {
        if (_pendingHost == null)
            return;

        if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
        {
            _pendingHost = null;
            return;
        }

        if (!IsContentLoaded())
            return;

        var host = _pendingHost;
        _pendingHost = null;
        try
        {
            var local = CreateLocal();
            // The host needs to know too, they decide when to start.
            if (WarnIfDifferent(host, local, null))
                SteamNetworkClient.Instance?.SendMessage(local);
        }
        catch (Exception ex)
        {
            ModLogger.Warning("[ContentCheck] Could not compare our content with the host's.", ex);
        }
    }

    private static bool IsContentLoaded()
    {
        var data = DataManager.Instance;
        return data && data.itemData != null && data.itemData.Count > 0;
    }

    // clientName is null when we're the one joining.
    private static bool WarnIfDifferent(ContentManifestMessage other, ContentManifestMessage local, string clientName)
    {
        var ours = new Dictionary<(ContentKind, int), ContentManifestMessage.Entry>();
        foreach (var entry in local.Entries)
            ours[(entry.Kind, entry.Id)] = entry;

        var missing = new List<string>();
        var different = new List<string>();
        foreach (var entry in other.Entries)
        {
            if (!ours.Remove((entry.Kind, entry.Id), out var mine))
                missing.Add(Describe(entry));
            else if (mine.Hash != entry.Hash)
                different.Add(Describe(entry));
        }
        var extra = ours.Values.Select(Describe).ToList();
        bool otherBuild = other.Build != local.Build;

        if (missing.Count == 0 && different.Count == 0 && extra.Count == 0 && !otherBuild)
        {
            ModLogger.Msg($"[ContentCheck] Same content as the other player ({other.Entries.Count} entries).");
            return false;
        }

        bool isHost = clientName != null;
        var toast = new StringBuilder(isHost
            ? $"{Shorten(clientName)}'s game doesn't match yours. Things may break or go out of sync."
            : "Your game doesn't match the host's. Things may break or go out of sync.");
        if (otherBuild)
            toast.Append("\nYou have different builds of BonkWithFriends");
        AddLine(toast, isHost ? "They're missing" : "You're missing", isHost ? extra : missing);
        AddLine(toast, isHost ? "Only they have" : "Only you have", isHost ? missing : extra);
        AddLine(toast, "Different stats", different);

        // The plugins don't cause a warning on their own, but help to find the reason.
        var theirPlugins = other.Plugins.Except(local.Plugins).ToList();
        var ourPlugins = local.Plugins.Except(other.Plugins).ToList();
        if (missing.Count + different.Count + extra.Count > 0)
        {
            AddLine(toast, isHost ? "Their other mods" : "Host's other mods", theirPlugins);
            AddLine(toast, "Your other mods", ourPlugins);
        }

        // Error, so the full list is in every log people send us.
        ModLogger.Error($"[ContentCheck] Content differs from {(isHost ? Clean(clientName) : "the host")}. " +
            $"OtherBuild: {otherBuild}. We're missing: [{Clean(string.Join(", ", missing))}]. " +
            $"Only we have: [{string.Join(", ", extra)}]. Different: [{Clean(string.Join(", ", different))}]. " +
            $"Their plugins: [{Clean(string.Join(", ", theirPlugins))}]. Our plugins: [{string.Join(", ", ourPlugins)}].");
        ToastNotification.Show(toast.ToString(), ToastSeconds);
        return true;
    }

    private static void AddLine(StringBuilder text, string label, List<string> names)
    {
        if (names.Count == 0)
            return;

        text.Append('\n').Append(label).Append(": ")
            .Append(string.Join(", ", names.Take(MaxShownNames).Select(Shorten)));
        if (names.Count > MaxShownNames)
            text.Append(" and ").Append(names.Count - MaxShownNames).Append(" more");
    }

    private static string Describe(ContentManifestMessage.Entry entry) =>
        $"{entry.Name} ({entry.Kind.ToString().ToLowerInvariant()})";

    // The other player's names are shown as text, so no line breaks or TextMeshPro tags.
    private static string Clean(string text) =>
        text.Replace('\n', ' ').Replace('\r', ' ').Replace('<', '(').Replace('>', ')');

    private static string Shorten(string name)
    {
        name = Clean(name);
        return name.Length <= MaxShownNameLength ? name : name[..MaxShownNameLength] + "...";
    }

    private static ContentManifestMessage CreateLocal()
    {
        var message = new ContentManifestMessage
        {
            Build = typeof(ContentCheckSystem).Assembly.ManifestModule.ModuleVersionId
        };
        var data = DataManager.Instance;

        foreach (var pair in data.itemData)
        {
            var item = pair.Value;
            if (!item) continue;
            Add(message, ContentKind.Item, (int)pair.Key, item.name, hash =>
                hash.Add((int)item.rarity).Add(item.maxAmount).Add(item.maxAmountPerRun));
        }

        foreach (var pair in data.weapons)
        {
            var weapon = pair.Value;
            if (!weapon) continue;
            Add(message, ContentKind.Weapon, (int)pair.Key, weapon.name, hash =>
                hash.Add(weapon.damage).Add(weapon.knockback).Add(weapon.critChance).Add((int)weapon.element)
                    .Add(weapon.projectiles).Add(weapon.projectileBounces).Add(weapon.attackDuration)
                    .Add(weapon.projectileSpeed).Add(weapon.endCooldown).Add(weapon.burstTime)
                    .Add(weapon.procCoefficient));
        }

        foreach (var pair in data.tomeData)
        {
            var tome = pair.Value;
            if (!tome) continue;
            var modifier = tome.statModifier;
            Add(message, ContentKind.Tome, (int)pair.Key, tome.name, hash => modifier == null
                ? hash
                : hash.Add((int)modifier.stat).Add((int)modifier.modifyType).Add(modifier.modification));
        }

        foreach (var pair in data.characterData)
        {
            var character = pair.Value;
            if (!character) continue;
            int weapon = character.weapon ? (int)character.weapon.eWeapon : -1;
            int passive = character.passive ? (int)character.passive.ePassive : -1;
            Add(message, ContentKind.Character, (int)pair.Key, character.name, hash =>
                hash.Add(weapon).Add(passive));
        }

        foreach (var pair in data.enemyData)
        {
            var enemy = pair.Value;
            if (!enemy) continue;
            Add(message, ContentKind.Enemy, (int)pair.Key, enemy.name, hash =>
                hash.Add(enemy.hp).Add(enemy.damage).Add(enemy.speed).Add(enemy.xp).Add(enemy.creditCost));
        }

        foreach (var map in data.maps)
        {
            if (!map) continue;
            int stages = map.stages != null ? map.stages.Length : 0;
            Add(message, ContentKind.Map, (int)map.eMap, map.name, hash =>
                hash.Add(stages).Add(map.stageDuration).Add(map.numShrinesMultiplier).Add(map.numChestsMultiplier));
        }

        foreach (var plugin in IL2CPPChainloader.Instance.Plugins.Values)
            message.Plugins.Add($"{plugin.Metadata.Name} {plugin.Metadata.Version}");
        message.Plugins.Sort(StringComparer.Ordinal);
        return message;
    }

    private static void Add(ContentManifestMessage message, ContentKind kind, int id, string name,
        Func<Fnv, Fnv> values)
    {
        name ??= string.Empty;
        message.Entries.Add(new ContentManifestMessage.Entry
        {
            Kind = kind,
            Id = id,
            Name = name,
            Hash = values(new Fnv().Add(name)).Value
        });
    }

    // FNV-1a. string.GetHashCode and HashCode give different results every time the game starts.
    private readonly struct Fnv
    {
        private const uint Offset = 2166136261;
        private const uint Prime = 16777619;

        // Stored without the offset, so default starts correctly.
        private readonly uint _state;

        private Fnv(uint value) => _state = value ^ Offset;

        internal uint Value => _state ^ Offset;

        internal Fnv Add(int value)
        {
            uint hash = Value;
            for (int shift = 0; shift < 32; shift += 8)
                hash = (hash ^ (byte)(value >> shift)) * Prime;
            return new Fnv(hash);
        }

        internal Fnv Add(float value) => Add(BitConverter.SingleToInt32Bits(value));

        internal Fnv Add(string value)
        {
            var result = this;
            foreach (char c in value)
                result = result.Add((int)c);
            return result;
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using Assets.Scripts.Saves___Serialization.Progression.Achievements;
using Assets.Scripts.Saves___Serialization.Progression.Unlocks;
using HarmonyLib;
using Megabonk.BonkWithFriends.IO;
using Megabonk.BonkWithFriends.Networking.Messages;
using Megabonk.BonkWithFriends.Networking.Messages.Client;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Networking.Steam;
using Megabonk.BonkWithFriends.Steam;

namespace Megabonk.BonkWithFriends.Managers;

internal readonly record struct UnlockId(ContentKind Kind, int Id);

// Items, weapons and tomes that one player has unlocked can show up for everyone during the run.
// Nothing is written to anyone's save.
//
// Clients send what they have, the host combines it and sends the result in GameStartedMessage.
[HarmonyPatch]
internal static class SharedUnlocks
{
    private const int MaxUnlocks = 4096;

    // Host only.
    private static readonly Dictionary<ulong, List<UnlockId>> ByPlayer = new();
    // The data objects the team has unlocked. They stay loaded as long as the game runs.
    private static readonly HashSet<IntPtr> Granted = new();

    // Sent when we connect, and again on Ready because the shop is open from the lobby.
    internal static void SendLocal()
    {
        if (SteamNetworkManager.Mode != SteamNetworkMode.Client)
            return;

        try
        {
            SteamNetworkClient.Instance?.SendMessage(new PlayerUnlocksMessage { Unlocks = CollectLocal() });
        }
        catch (Exception ex)
        {
            ModLogger.Warning("[SharedUnlocks] Could not send our unlocks.", ex);
        }
    }

    [NetworkMessageHandler(MessageType.PlayerUnlocks)]
    private static void Receive(SteamNetworkMessage message)
    {
        if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            ByPlayer[message.SteamUserId.m_SteamID] = message.Deserialize<PlayerUnlocksMessage>().Unlocks;
    }

    // Host, when the match starts. Empty if the setting is off.
    internal static List<UnlockId> CollectTeam()
    {
        var team = new HashSet<UnlockId>();
        if (Preferences.SharedUnlocks.Value)
        {
            team.UnionWith(CollectLocal());
            var members = SteamNetworkLobby.Instance?.Members;
            for (int i = 0; members != null && i < members.Count; i++)
                if (ByPlayer.TryGetValue(members[i].UserId.m_SteamID, out var unlocks))
                    team.UnionWith(unlocks);
        }
        return new List<UnlockId>(team);
    }

    // Has to happen before the run starts, because the game fills its item pool then.
    internal static void Apply(List<UnlockId> team)
    {
        Granted.Clear();
        if (team.Count == 0)
            return;

        try
        {
            var ids = new HashSet<UnlockId>(team);
            ForEachUnlockable((id, unlockable) =>
            {
                if (ids.Contains(id))
                    Granted.Add(unlockable.Pointer);
            });
            ModLogger.Diag($"[SharedUnlocks] The team has {Granted.Count} items, weapons and tomes unlocked.");
        }
        catch (Exception ex)
        {
            ModLogger.Warning("[SharedUnlocks] Could not apply the team's unlocks.", ex);
        }
    }

    internal static void ClearMatch() => Granted.Clear();

    // The game only asks this while it fills the item pool and rolls level-up choices (IDA), so
    // menus and saves don't see the team's unlocks.
    [HarmonyPostfix]
    [HarmonyPatch(typeof(MyAchievements), nameof(MyAchievements.IsAvailable))]
    private static void IsAvailable_Postfix(UnlockableBase unlockable, ref bool __result)
    {
        if (__result || Granted.Count == 0 || SteamNetworkManager.Mode == SteamNetworkMode.None ||
            unlockable is null || !Granted.Contains(unlockable.Pointer))
            return;

        // Players can switch off things they own. Leave those off.
        __result = MyAchievements.IsActivated(unlockable);
    }

    private static List<UnlockId> CollectLocal()
    {
        var unlocks = new List<UnlockId>();
        ForEachUnlockable((id, unlockable) =>
        {
            // Also asks for a team unlock during a match, but we only collect in the lobby.
            if (MyAchievements.IsAvailable(unlockable))
                unlocks.Add(id);
        });
        return unlocks;
    }

    private static void ForEachUnlockable(Action<UnlockId, UnlockableBase> action)
    {
        var data = DataManager.Instance;
        if (!data || data.itemData == null || data.weapons == null || data.tomeData == null)
            return;

        foreach (var pair in data.itemData)
            if (pair.Value) action(new UnlockId(ContentKind.Item, (int)pair.Key), pair.Value);
        foreach (var pair in data.weapons)
            if (pair.Value) action(new UnlockId(ContentKind.Weapon, (int)pair.Key), pair.Value);
        foreach (var pair in data.tomeData)
            if (pair.Value) action(new UnlockId(ContentKind.Tome, (int)pair.Key), pair.Value);
    }

    internal static void Write(NetworkWriter writer, List<UnlockId> unlocks)
    {
        writer.Write((ushort)unlocks.Count);
        foreach (var unlock in unlocks)
        {
            writer.Write((byte)unlock.Kind);
            writer.Write(unlock.Id);
        }
    }

    internal static List<UnlockId> Read(NetworkReader reader)
    {
        int count = reader.ReadUInt16();
        if (count > MaxUnlocks)
            throw new InvalidDataException($"Too many unlocks: {count}");
        var unlocks = new List<UnlockId>(count);
        for (int i = 0; i < count; i++)
            unlocks.Add(new UnlockId((ContentKind)reader.ReadByte(), reader.ReadInt32()));
        return unlocks;
    }
}

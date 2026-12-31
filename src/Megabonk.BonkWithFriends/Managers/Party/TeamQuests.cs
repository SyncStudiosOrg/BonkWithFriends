using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Assets.Scripts.Saves___Serialization.Progression.Stats;
using Megabonk.BonkWithFriends.Networking.Steam;
using Megabonk.BonkWithFriends.UI;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Managers.Party;

// Quests and co-op challenges for playing together. Everyone keeps their own progress in a file next to the settings.
//
// The silver goes into the game's save once we're out of the lobby, because the mod doesn't save
// during multiplayer.
internal static class TeamQuests
{
    internal sealed class Quest
    {
        internal string Id;
        // Only set for co-op challenges.
        internal CoopChallenge Challenge;
        internal string Text;
        internal int Silver;
        internal int Target;
        // Keeps counting over all runs. The others need to happen in one run.
        internal bool AllRuns;
        // This run's value.
        internal Func<double> Value;
    }

    private sealed class SaveData
    {
        public Dictionary<string, int> Progress { get; set; } = new();
        public HashSet<string> Paid { get; set; } = new();
    }

    // The ids are in everyone's file, don't change them.
    internal static readonly Quest[] Quests =
    {
        new() { Id = "kills_run", Text = "Kill 4,000 enemies as a team in one run", Silver = 1, Target = 4000, Value = () => Sum(e => e.Kills) },
        new() { Id = "kills_all", Text = "Kill 100,000 enemies as a team", Silver = 4, Target = 100000, AllRuns = true, Value = () => Sum(e => e.Kills) },
        new() { Id = "elites_run", Text = "Kill 100 elites as a team in one run", Silver = 2, Target = 100, Value = () => Sum(e => e.Get(EMyStat.eliteKills)) },
        new() { Id = "damage_run", Text = "Deal 10 million damage as a team in one run", Silver = 4, Target = 10000000, Value = () => Sum(e => e.Damage) },
        // Shared chests and shrines count for several players, so take the highest.
        new() { Id = "chests_run", Text = "Open 30 chests in one run", Silver = 2, Target = 30, Value = () => Highest(e => e.Get(EMyStat.chestsOpened)) },
        new() { Id = "shrines_run", Text = "Charge 20 shrines in one run", Silver = 2, Target = 20, Value = () => Highest(e => e.Get(EMyStat.shrineCharge)) },
        new() { Id = "revives_all", Text = "Revive teammates 10 times as a team", Silver = 2, Target = 10, AllRuns = true, Value = () => Sum(e => e.Revives) },
        new() { Id = "rallies_all", Text = "Teleport to 5 bosses with boss rally", Silver = 1, Target = 5, AllRuns = true, Value = () => _rallies },
        new() { Id = "clean_stages", Text = "Clear 3 stages in a row with nobody dying", Silver = 4, Target = 3, Value = () => _cleanStages },
        new() { Id = "bosses_all", Text = "Clear 25 stages together", Silver = 4, Target = 25, AllRuns = true, Value = () => _stagesCleared },
        new() { Id = "final_boss", Text = "Beat a final boss together", Silver = 4, Target = 1, Value = () => _finalBosses },
        new() { Id = "endless_maps", Text = "Reach the third map in Endless", Silver = 8, Target = 3, Value = () => EndlessMap() },
        new() { Id = "endless_maps_5", Text = "Reach the fifth map in Endless", Silver = 12, Target = 5, Value = () => EndlessMap() },
        new() { Id = "minibosses_all", Text = "Kill 50 minibosses as a team", Silver = 3, Target = 50, AllRuns = true, Value = () => Sum(e => e.Get(EMyStat.minibossKills)) },
        new() { Id = "crits_all", Text = "Land 25,000 critical hits as a team", Silver = 3, Target = 25000, AllRuns = true, Value = () => Sum(e => e.Get(EMyStat.crits)) },
        new() { Id = "powerups_all", Text = "Use 50 powerups as a team", Silver = 2, Target = 50, AllRuns = true, Value = () => Sum(e => e.Get(EMyStat.powerupsUsed)) },
        new() { Id = "challenge_shrines_run", Text = "Use 5 challenge shrines in one run", Silver = 2, Target = 5, Value = () => Highest(e => e.Get(EMyStat.shrineChallenge)) },
        new() { Id = "pots_run", Text = "Break 60 pots in one run", Silver = 1, Target = 60, Value = () => Highest(e => e.Get(EMyStat.potsBroken)) },
        // Gold can be shared too.
        new() { Id = "gold_run", Text = "Have one player earn 20,000 gold in one run", Silver = 3, Target = 20000, Value = () => Highest(e => e.Get(EMyStat.goldEarned)) },
        new() { Id = "full_team_all", Text = "Clear 5 stages with 4 or more players", Silver = 4, Target = 5, AllRuns = true, Value = () => _fullTeamStages }
    };

    internal static readonly Quest[] Challenges =
    {
        ForChallenge(CoopChallenge.OneFall, 6),
        ForChallenge(CoopChallenge.NoRevives, 5),
        ForChallenge(CoopChallenge.StayClose, 5),
        ForChallenge(CoopChallenge.GlassTeam, 6),
        ForChallenge(CoopChallenge.ThickSkin, 6)
    };

    private static readonly Quest[] All = Quests.Concat(Challenges).ToArray();

    private static Quest ForChallenge(CoopChallenge challenge, int silver) => new()
    {
        Id = $"challenge_{challenge}",
        Challenge = challenge,
        Text = $"{CoopChallenges.Name(challenge)}: {CoopChallenges.Rule(challenge)}",
        Silver = silver,
        Target = 1,
        Value = () => CoopChallenges.IsWon && CoopChallenges.Current == challenge ? 1 : 0
    };

    private static int EndlessMap() => EndlessRun.Active ? EndlessRun.MapsCleared + 1 : 0;

    private static readonly string FilePath = Path.Combine(BepInEx.Paths.ConfigPath, "BonkWithFriends.quests.json");
    private static readonly List<TeamStats.Entry> Team = new();

    private static SaveData _save;
    private static Dictionary<string, int> _beforeRun = new();
    private static bool _unsaved;
    private static bool _paymentPending = true;
    private static float _nextCheck;

    private static int _rallies;
    private static int _stagesCleared;
    private static int _cleanStages;
    private static int _finalBosses;
    private static int _fullTeamStages;
    private static bool _someoneDied;

    private static SaveData Save => _save ??= Load();

    internal static int ProgressOf(Quest quest) =>
        Save.Progress.TryGetValue(quest.Id, out int value) ? Math.Clamp(value, 0, quest.Target) : 0;

    internal static bool IsDone(Quest quest) => ProgressOf(quest) >= quest.Target;

    internal static void Tick()
    {
        float now = Time.unscaledTime;
        if (now < _nextCheck)
            return;
        _nextCheck = now + 1f;

        try
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                PaySilver();
            else if (MatchContext.Current?.GameState.HasGameStarted == true)
                Update();
        }
        catch (Exception ex)
        {
            ModLogger.Warning("[TeamQuests] Could not update the team quests.", ex);
        }
    }

    internal static void OnRunStarted()
    {
        _beforeRun = new Dictionary<string, int>(Save.Progress);
        _rallies = _stagesCleared = _cleanStages = _finalBosses = _fullTeamStages = 0;
        _someoneDied = false;
    }

    // Before the stats of the run are cleared.
    internal static void OnRunEnded()
    {
        if (_unsaved)
            WriteFile();
    }

    internal static void OnRallyTeleport() => _rallies++;

    internal static void OnStageCleared()
    {
        _stagesCleared++;
        if (GameBalance.PlayerCount >= 4)
            _fullTeamStages++;
        _cleanStages = _someoneDied ? 0 : _cleanStages + 1;
        _someoneDied = false;
        if (_unsaved)
            WriteFile();
    }

    internal static void OnFinalBossBeaten()
    {
        _finalBosses++;
        CoopChallenges.Win();
        OnStageCleared();
        // The run can end right after this.
        _nextCheck = 0f;
    }

    private static void Update()
    {
        if (GameBalance.PlayerCount < 2)
            return;

        var match = MatchContext.Current;
        if (match.LocalPlayer?.LocalPlayerState.IsDead == true || match.RemotePlayers?.IsAnyPlayerDead() == true)
        {
            _someoneDied = true;
            // A streak needs to be in a row.
            _cleanStages = 0;
        }

        TeamStats.FillSortedByDamage(Team);
        bool finished = false;
        foreach (var quest in All)
        {
            int before = quest.AllRuns && _beforeRun.TryGetValue(quest.Id, out int earlier) ? earlier : 0;
            int value = (int)Math.Clamp(before + quest.Value(), 0d, quest.Target);
            if (value <= ProgressOf(quest))
                continue;

            Save.Progress[quest.Id] = value;
            _unsaved = true;
            if (value < quest.Target)
                continue;

            finished = true;
            _paymentPending = true;
            ModLogger.Msg($"[TeamQuests] Finished '{quest.Id}'.");
            ToastNotification.Show($"{(quest.Challenge != CoopChallenge.None ? "Challenge won" : "Team quest done")}: {quest.Text}\n+{quest.Silver} silver when you leave the lobby", 6f);
        }

        if (finished)
            WriteFile();
    }

    private static void PaySilver()
    {
        if (!_paymentPending)
            return;

        var saveManager = SaveManager.Instance;
        if (!saveManager || saveManager.progression == null)
            return;

        _paymentPending = false;
        int silver = 0;
        var newlyPaid = new List<string>();
        foreach (var quest in All)
        {
            if (!IsDone(quest) || !Save.Paid.Add(quest.Id))
                continue;
            newlyPaid.Add(quest.Id);
            silver += quest.Silver;
        }
        if (silver == 0)
            return;

        // Write this down first, so nobody can get paid twice.
        if (!WriteFile())
        {
            Save.Paid.ExceptWith(newlyPaid);
            return;
        }

        saveManager.progression.AddSilver(silver);
        saveManager.SaveProgression();
        ModLogger.Diag($"[TeamQuests] Added {silver} silver for: {string.Join(", ", newlyPaid)}.");
    }

    private static double Sum(Func<TeamStats.Entry, double> value)
    {
        double total = 0;
        foreach (var entry in Team)
            total += value(entry);
        return total;
    }

    private static double Highest(Func<TeamStats.Entry, double> value)
    {
        double highest = 0;
        foreach (var entry in Team)
            highest = Math.Max(highest, value(entry));
        return highest;
    }

    private static SaveData Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var data = JsonSerializer.Deserialize<SaveData>(File.ReadAllText(FilePath));
                if (data?.Progress != null && data.Paid != null)
                    return data;
            }
        }
        catch (Exception ex)
        {
            ModLogger.Error("[TeamQuests] Could not read the quest file. Starting over, the old file is kept as .bak.", ex);
            try
            {
                File.Copy(FilePath, FilePath + ".bak", true);
            }
            catch (Exception copyError)
            {
                ModLogger.Warning("[TeamQuests] Could not back up the quest file.", copyError);
            }
        }
        return new SaveData();
    }

    private static bool WriteFile()
    {
        try
        {
            // Through a second file, so a crash can't leave half a file.
            string temporary = FilePath + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(Save, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, FilePath, true);
            _unsaved = false;
            return true;
        }
        catch (Exception ex)
        {
            ModLogger.Error("[TeamQuests] Could not save the quest progress.", ex);
            return false;
        }
    }
}

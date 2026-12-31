using System;
using System.Collections.Generic;
using Megabonk.BonkWithFriends.Managers;
using Megabonk.BonkWithFriends.Managers.Party;
using Megabonk.BonkWithFriends.Networking.Steam;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Megabonk.BonkWithFriends.UI.Networking;

// The middle of the lobby: co-op challenges on the left, team quests with our own progress on the
// right. Hidden until you open it with the button. The host can click a challenge to pick it.
internal static class LobbyGoalsPanel
{
    // The buttons are on the left of the lobby and the player list is on the right.
    private const float LeftSpace = 340f;
    private const float RightSpace = 520f;
    private const float Height = 720f;
    private const float HeaderHeight = 44f;
    private const float Padding = 14f;
    private const float ChallengeHeight = 84f;
    // Where the challenges end and the quests start.
    private const float Split = 0.44f;

    private static readonly Color Background = new(0.035f, 0.035f, 0.035f, 0.8f);
    private static readonly Color RowColor = new(1f, 1f, 1f, 0.06f);
    private static readonly Color PickedColor = new(0.95f, 0.65f, 0.1f, 0.4f);
    private static readonly Color DoneColor = new(0.45f, 0.9f, 0.45f);
    private static readonly Color MutedColor = new(0.75f, 0.75f, 0.75f);

    private sealed class ChallengeRow
    {
        internal CoopChallenge Challenge;
        internal TeamQuests.Quest Quest;
        internal Image Background;
        internal Button Button;
        internal TextMeshProUGUI Reward;
    }

    private static readonly List<ChallengeRow> ChallengeRows = new();
    private static readonly List<(TeamQuests.Quest Quest, TextMeshProUGUI Text, TextMeshProUGUI Progress)> QuestRows = new();
    private static TMP_FontAsset _font;
    private static GameObject _panel;

    internal static void Create(Transform lobbyWindow, TMP_FontAsset font)
    {
        _font = font;
        ChallengeRows.Clear();
        QuestRows.Clear();

        var root = NewRect("P_Goals", lobbyWindow);
        root.anchorMin = new Vector2(0f, 0.5f);
        root.anchorMax = new Vector2(1f, 0.5f);
        root.offsetMin = new Vector2(LeftSpace, -Height * 0.5f);
        root.offsetMax = new Vector2(-RightSpace, Height * 0.5f);
        // Behind the lobby's own buttons and lists.
        root.SetAsFirstSibling();
        AddImage(root, Background);

        var challenges = AddColumn(root, 0f, Split, "Co-op challenges");
        for (int i = 0; i < TeamQuests.Challenges.Length; i++)
            AddChallenge(challenges, i);

        var quests = AddColumn(root, Split, 1f, "Team quests");
        float questHeight = (Height - HeaderHeight - Padding * 2f) / TeamQuests.Quests.Length;
        for (int i = 0; i < TeamQuests.Quests.Length; i++)
            AddQuest(quests, i, questHeight);

        _panel = root.gameObject;
        _panel.SetActive(false);
    }

    internal static void Toggle()
    {
        if (!_panel)
            return;

        _panel.SetActive(!_panel.activeSelf);
        Refresh();
    }

    internal static void Hide()
    {
        if (_panel)
            _panel.SetActive(false);
    }

    internal static void Refresh()
    {
        if (!_panel || !_panel.activeSelf)
            return;

        var lobby = SteamNetworkLobby.Instance;
        bool isHost = lobby?.OwnedByUs() ?? false;
        var picked = lobby?.CoopChallenge ?? CoopChallenge.None;

        foreach (var row in ChallengeRows)
        {
            if (!row.Background)
                continue;
            row.Background.color = row.Challenge == picked ? PickedColor : RowColor;
            row.Button.interactable = isHost;
            bool done = TeamQuests.IsDone(row.Quest);
            row.Reward.text = done ? "Won" : $"{row.Quest.Silver} silver";
            row.Reward.color = done ? DoneColor : MutedColor;
        }

        foreach (var (quest, text, progress) in QuestRows)
        {
            if (!text)
                continue;
            bool done = TeamQuests.IsDone(quest);
            text.color = done ? DoneColor : Color.white;
            progress.color = done ? DoneColor : MutedColor;
            progress.text = done ? "Done" : $"{TeamQuests.ProgressOf(quest):N0} / {quest.Target:N0}";
        }
    }

    private static void Pick(CoopChallenge challenge)
    {
        var lobby = SteamNetworkLobby.Instance;
        if (lobby == null || !lobby.OwnedByUs())
            return;

        // Clicking the picked one turns it off.
        lobby.SetCoopChallenge(lobby.CoopChallenge == challenge ? CoopChallenge.None : challenge);
        NetworkLobbyWindowUi.Instance?.RefreshRunOptions();
    }

    private static RectTransform AddColumn(RectTransform root, float left, float right, string title)
    {
        var column = NewRect(title, root);
        column.anchorMin = new Vector2(left, 0f);
        column.anchorMax = new Vector2(right, 1f);
        column.offsetMin = new Vector2(Padding, Padding);
        column.offsetMax = new Vector2(-Padding, -Padding);

        var header = AddRow(column, "Header", 0f, HeaderHeight);
        AddText(header, 0f, 1f, 0f, 1f, 26f, TextAlignmentOptions.Left).text = title;
        return column;
    }

    private static void AddChallenge(RectTransform column, int index)
    {
        var quest = TeamQuests.Challenges[index];
        var challenge = quest.Challenge;
        var rect = AddRow(column, challenge.ToString(), HeaderHeight + index * (ChallengeHeight + 8f), ChallengeHeight);

        var background = AddImage(rect, RowColor);
        background.raycastTarget = true;
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = background;
        // Clients can't click it, but it shouldn't look faded for them.
        button.transition = Selectable.Transition.None;
        // Mouse only. On a controller, use the Challenge button.
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.onClick.AddListener((UnityAction)(Action)(() => Pick(challenge)));

        AddText(rect, 0f, 0.7f, 0.5f, 1f, 23f, TextAlignmentOptions.Left).text = CoopChallenges.Name(challenge);
        var rule = AddText(rect, 0f, 1f, 0f, 0.5f, 18f, TextAlignmentOptions.Left);
        rule.text = CoopChallenges.Rule(challenge);
        rule.color = MutedColor;

        ChallengeRows.Add(new ChallengeRow
        {
            Challenge = challenge,
            Quest = quest,
            Background = background,
            Button = button,
            Reward = AddText(rect, 0.7f, 1f, 0.5f, 1f, 18f, TextAlignmentOptions.Right)
        });
    }

    private static void AddQuest(RectTransform column, int index, float height)
    {
        var quest = TeamQuests.Quests[index];
        var rect = AddRow(column, quest.Id, HeaderHeight + index * height, height - 3f);
        AddImage(rect, RowColor);

        var text = AddText(rect, 0f, 0.74f, 0f, 1f, 18f, TextAlignmentOptions.Left);
        text.text = $"{quest.Text} ({quest.Silver} silver)";
        QuestRows.Add((quest, text, AddText(rect, 0.74f, 1f, 0f, 1f, 17f, TextAlignmentOptions.Right)));
    }

    private static RectTransform AddRow(RectTransform column, string name, float top, float height)
    {
        var row = NewRect(name, column);
        row.anchorMin = new Vector2(0f, 1f);
        row.anchorMax = Vector2.one;
        row.offsetMin = new Vector2(0f, -top - height);
        row.offsetMax = new Vector2(0f, -top);
        return row;
    }

    private static Image AddImage(RectTransform rect, Color color)
    {
        var image = rect.gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    private static TextMeshProUGUI AddText(RectTransform parent, float left, float right, float bottom, float top,
        float size, TextAlignmentOptions alignment)
    {
        var rect = NewRect("Text", parent);
        rect.anchorMin = new Vector2(left, bottom);
        rect.anchorMax = new Vector2(right, top);
        rect.offsetMin = new Vector2(8f, 1f);
        rect.offsetMax = new Vector2(-8f, -1f);

        var text = rect.gameObject.AddComponent<TextMeshProUGUI>();
        if (_font)
            text.font = _font;
        text.color = Color.white;
        text.alignment = alignment;
        text.enableWordWrapping = false;
        text.overflowMode = TextOverflowModes.Ellipsis;
        text.enableAutoSizing = true;
        text.fontSizeMin = 9f;
        text.fontSizeMax = size;
        text.raycastTarget = false;
        return text;
    }

    private static RectTransform NewRect(string name, Transform parent)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.layer = parent.gameObject.layer;
        return go.AddComponent<RectTransform>();
    }
}

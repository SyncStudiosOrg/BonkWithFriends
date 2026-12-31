using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using Megabonk.BonkWithFriends.Managers.Party;
using Megabonk.BonkWithFriends.Networking.Steam;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Megabonk.BonkWithFriends.UI.Party;

// A row under the game's end screen with everyone's damage, kills and revives.
[HarmonyPatch]
internal static class TeamStatsPanel
{
    private const float ReferenceWidth = 1920f;
    private const float SideMargin = 40f;
    private const float Gap = 10f;
    private const float MaxCellWidth = 450f;
    private const float CellHeight = 60f;
    private const float BottomMargin = 8f;

    private static GameObject _screen;
    private static GameObject _root;
    private static TMP_FontAsset _font;
    private static int _shownVersion;
    private static readonly List<TeamStats.Entry> SortedEntries = new();

    [HarmonyPostfix]
    [HarmonyPatch(typeof(DeathStatsUi), "Start")]
    private static void DeathStatsUi_Start_Postfix(DeathStatsUi __instance)
    {
        if (SteamNetworkManager.Mode == SteamNetworkMode.None)
            return;

        TeamStats.PublishLocal();
        _screen = __instance.gameObject;
        _font = __instance.t_stats ? __instance.t_stats.font : null;
        _shownVersion = -1;
    }

    internal static void Tick()
    {
        if (_screen is null)
            return;

        // The scene is gone.
        if (!_screen)
        {
            Close();
            return;
        }

        try
        {
            bool visible = _screen.activeInHierarchy;
            if (_root && _root.activeSelf != visible)
                _root.SetActive(visible);
            // Teammates' last numbers can arrive a moment later.
            if (visible && _shownVersion != TeamStats.Version)
                Rebuild();
        }
        catch (Exception ex)
        {
            ModLogger.Warning("[TeamStats] Could not show the team stats.", ex);
            Close();
        }
    }

    private static void Close()
    {
        if (_root)
            Object.Destroy(_root);
        _root = null;
        _screen = null;
        _font = null;
    }

    private static void Rebuild()
    {
        _shownVersion = TeamStats.Version;
        TeamStats.FillSortedByDamage(SortedEntries);
        // Leaving the lobby clears the stats. Keep showing the last ones.
        if (SortedEntries.Count == 0)
            return;

        if (_root)
            Object.Destroy(_root);

        // Its own canvas, so it doesn't change the game's layout. Nothing on it takes clicks.
        _root = new GameObject("BWF_TeamStats");
        var canvas = _root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 500;
        var scaler = _root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(ReferenceWidth, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        int count = SortedEntries.Count;
        float available = ReferenceWidth - SideMargin * 2f - Gap * (count - 1);
        float width = Mathf.Min(MaxCellWidth, available / count);
        float x = -(width * count + Gap * (count - 1)) * 0.5f;
        foreach (var entry in SortedEntries)
        {
            AddCell(entry, x, width);
            x += width + Gap;
        }
    }

    private static void AddCell(TeamStats.Entry entry, float x, float width)
    {
        var cell = NewRect("Player", _root.transform);
        cell.anchorMin = cell.anchorMax = new Vector2(0.5f, 0f);
        cell.pivot = Vector2.zero;
        cell.anchoredPosition = new Vector2(x, BottomMargin);
        cell.sizeDelta = new Vector2(width, CellHeight);

        var background = cell.gameObject.AddComponent<Image>();
        background.color = new Color(0.035f, 0.035f, 0.035f, 0.85f);
        background.raycastTarget = false;

        var stripe = NewRect("Color", cell);
        stripe.anchorMin = Vector2.zero;
        stripe.anchorMax = new Vector2(0f, 1f);
        stripe.pivot = Vector2.zero;
        stripe.anchoredPosition = Vector2.zero;
        stripe.sizeDelta = new Vector2(5f, 0f);
        var stripeImage = stripe.gameObject.AddComponent<Image>();
        stripeImage.color = entry.Color;
        stripeImage.raycastTarget = false;

        string name = string.IsNullOrWhiteSpace(entry.Name) ? $"Player {entry.SteamId}" : entry.Name;
        var nameText = AddText(cell, 0.5f, 1f, 22f, entry.Color);
        // Names can contain anything, don't read tags in them.
        nameText.richText = false;
        nameText.text = name;

        AddText(cell, 0f, 0.5f, 19f, Color.white).text =
            $"{Format(entry.Damage)} damage   {Count(entry.Kills, "kill")}   {Count(entry.Revives, "revive")}";
    }

    private static string Count(int value, string word) =>
        $"{Format(value)} {word}{(value == 1 ? "" : "s")}";

    // 1,234,567 is still readable. Above that, 12.3M.
    private static string Format(float value)
    {
        var culture = CultureInfo.InvariantCulture;
        if (value >= 1e12f) return (value / 1e12f).ToString("0.0", culture) + "T";
        if (value >= 1e9f) return (value / 1e9f).ToString("0.0", culture) + "B";
        if (value >= 1e7f) return (value / 1e6f).ToString("0.0", culture) + "M";
        return value.ToString("N0", culture);
    }

    private static TextMeshProUGUI AddText(RectTransform parent, float bottom, float top, float size, Color color)
    {
        var rect = NewRect("Text", parent);
        rect.anchorMin = new Vector2(0f, bottom);
        rect.anchorMax = new Vector2(1f, top);
        rect.offsetMin = new Vector2(14f, 1f);
        rect.offsetMax = new Vector2(-6f, -1f);

        var text = rect.gameObject.AddComponent<TextMeshProUGUI>();
        if (_font)
            text.font = _font;
        text.color = color;
        text.alignment = TextAlignmentOptions.Left;
        text.enableWordWrapping = false;
        text.overflowMode = TextOverflowModes.Ellipsis;
        // Shrinks for bigger lobbies.
        text.enableAutoSizing = true;
        text.fontSizeMin = 8f;
        text.fontSizeMax = size;
        text.raycastTarget = false;
        return text;
    }

    private static RectTransform NewRect(string name, Transform parent)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        return go.AddComponent<RectTransform>();
    }
}

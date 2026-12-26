using System;
using System.Collections.Generic;
using Assets.Scripts._Data.Tomes;
using Assets.Scripts.Actors.Player;
using Il2CppInterop.Runtime;
using Megabonk.BonkWithFriends.Managers;
using Megabonk.BonkWithFriends.Managers.Party;
using Megabonk.BonkWithFriends.Managers.Player;
using Megabonk.BonkWithFriends.Managers.Voice;
using Megabonk.BonkWithFriends.MonoBehaviours.Player;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Networking.Steam;
using Megabonk.BonkWithFriends.Steam;
using Steamworks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Megabonk.BonkWithFriends.UI.Party
{
    // Party panel: one card per teammate with health, shield, level, loadout, distance, ping and
    // voice. Updated from SteamManager.Update. It's the first child of the game's UI canvas, so the
    // game's windows are drawn over it.
    internal static class PartyHud
    {
        private const float CardWidth = 320f;
        private const float CardSpacing = 10f;
        private const float EdgeMargin = 22f;
        private const float VerticalOffset = 40f;
        private const float RosterInterval = 0.5f;

        private static readonly Color PanelColor = new(0.035f, 0.035f, 0.035f, 0.65f);
        private static readonly Color TextColor = new(0.96f, 0.97f, 1f, 1f);
        private static readonly Color SubtleText = new(0.62f, 0.66f, 0.74f, 1f);
        private static readonly Color TrackColor = new(0f, 0f, 0f, 1f);
        private static readonly Color HealthFillColor = new(1f, 0f, 0f, 1f);
        private static readonly Color FrameColor = new(0.28f, 0.28f, 0.28f, 1f);
        private static readonly Color HpHigh = new(0.30f, 0.86f, 0.45f, 1f);
        private static readonly Color HpMid = new(0.98f, 0.76f, 0.22f, 1f);
        private static readonly Color HpLow = new(0.94f, 0.27f, 0.27f, 1f);
        private static readonly Color ChipColor = new(1f, 0.93f, 0.80f, 1f);
        private static readonly Color ShieldColor = new(0f, 1f, 1f, 1f);
        private static readonly Color DownColor = new(1f, 0.32f, 0.30f, 1f);
        private static readonly Color SpeakColor = new(0.35f, 1f, 0.55f, 1f);
        private static readonly Color TileColor = new(0.09f, 0.09f, 0.09f, 0.75f);

        private static GameObject _root;
        private static RectTransform _container;
        private static CanvasGroup _rootGroup;
        private static GameObject _ownCanvas;
        private static TMP_FontAsset _font;
        private static Transform _cameraTransform;

        private static readonly Dictionary<ulong, Card> Cards = new();
        private static readonly List<Card> Ordered = new();
        private static readonly HashSet<ulong> SeenThisRefresh = new();
        // Reused, because GetAllPlayers() allocates.
        private static readonly List<NetworkedPlayer> RosterScratch = new(4);
        private static float _nextRoster;
        private static float _rootAlpha;
        private static float _lastContainerHeight = float.NaN;

        internal static void Tick()
        {
            try
            {
                TickInternal();
            }
            catch (Exception ex)
            {
                ModLogger.Warning("[PartyHud] Update failed; rebuilding next frame.", ex);
                ClearState();
            }
        }

        private static void TickInternal()
        {
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            bool visible = ShouldShow();

            if (!visible)
            {
                if (_root)
                {
                    // Only set it when it changes, or the whole panel is redrawn every frame.
                    float alpha = Mathf.MoveTowards(_rootAlpha, 0f, dt * 6f);
                    if (alpha != _rootAlpha)
                    {
                        _rootAlpha = alpha;
                        _rootGroup.alpha = alpha;
                    }
                    if (_rootAlpha <= 0f && _root.activeSelf) _root.SetActive(false);
                }
                return;
            }

            if (!EnsureRoot()) return;
            if (!_root.activeSelf) _root.SetActive(true);
            float visibleAlpha = Mathf.MoveTowards(_rootAlpha, 1f, dt * 6f);
            if (visibleAlpha != _rootAlpha)
            {
                _rootAlpha = visibleAlpha;
                _rootGroup.alpha = visibleAlpha;
            }

            float now = Time.unscaledTime;
            if (now >= _nextRoster)
            {
                _nextRoster = now + RosterInterval;
                RefreshRoster();
            }

            ApplyPlacement();

            if (!_cameraTransform)
            {
                var camera = Camera.main;
                _cameraTransform = camera ? camera.transform : null;
            }

            var localPlayer = MyPlayer.Instance;
            var localTransform = localPlayer ? localPlayer.transform : null;

            float y = 0f;
            for (int i = Ordered.Count - 1; i >= 0; i--)
            {
                if (Ordered[i].Finished)
                {
                    Ordered[i].Destroy();
                    Ordered.RemoveAt(i);
                }
            }

            foreach (var card in Ordered)
            {
                card.Update(dt, now, localTransform, _cameraTransform);
                card.Layout(dt, y);
                if (!card.Leaving) y += card.Height + CardSpacing;
            }

            float containerHeight = Mathf.Max(0f, y - CardSpacing);
            if (float.IsNaN(_lastContainerHeight) || !Mathf.Approximately(_lastContainerHeight, containerHeight))
            {
                // Changing this lays out every card again, so skip it when it's the same.
                _lastContainerHeight = containerHeight;
                _container.sizeDelta = new Vector2(CardWidth, containerHeight);
            }
        }

        private static bool ShouldShow()
        {
            if (Preferences.PartyHud?.Value != true || SteamNetworkManager.Mode == SteamNetworkMode.None)
                return false;
            var context = MatchContext.Current;
            return context?.GameState.HasGameStarted == true && context.RemotePlayers.PlayerCount > 0 &&
                MyPlayer.Instance;
        }

        private static bool EnsureRoot()
        {
            if (_root) return true;

            Cards.Clear();
            Ordered.Clear();
            _rootAlpha = 0f;
            _lastContainerHeight = float.NaN;

            Transform parent = null;
            var gameUi = GameObject.Find("UI");
            if (gameUi && gameUi.GetComponent<Canvas>())
            {
                parent = gameUi.transform;
            }
            else
            {
                if (!_ownCanvas)
                {
                    _ownCanvas = new GameObject("BWF_PartyHudCanvas");
                    Object.DontDestroyOnLoad(_ownCanvas);
                    var canvas = _ownCanvas.AddComponent<Canvas>();
                    canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                    canvas.sortingOrder = -10;
                    var scaler = _ownCanvas.AddComponent<CanvasScaler>();
                    scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                    scaler.referenceResolution = new Vector2(1920f, 1080f);
                    scaler.matchWidthOrHeight = 0.5f;
                }
                parent = _ownCanvas.transform;
            }

            if (!_font)
            {
                // The generic version doesn't work under IL2CPP interop.
                var component = parent.GetComponentInChildren(Il2CppType.Of<TextMeshProUGUI>(), true);
                var sample = component ? new TextMeshProUGUI(component.Pointer) : null;
                _font = sample ? sample.font : null;
            }

            _root = new GameObject("BWF_PartyHud");
            _root.transform.SetParent(parent, false);
            _root.transform.SetAsFirstSibling();
            var rootRect = _root.AddComponent<RectTransform>();
            rootRect.anchorMin = Vector2.zero;
            rootRect.anchorMax = Vector2.one;
            rootRect.offsetMin = Vector2.zero;
            rootRect.offsetMax = Vector2.zero;
            _rootGroup = _root.AddComponent<CanvasGroup>();
            _rootGroup.alpha = 0f;
            _rootGroup.blocksRaycasts = false;
            _rootGroup.interactable = false;

            var containerObject = new GameObject("Cards");
            containerObject.transform.SetParent(_root.transform, false);
            _container = containerObject.AddComponent<RectTransform>();
            _lastSide = (PartyHudSide)(-1);
            ApplyPlacement();
            return true;
        }

        private static PartyHudSide _lastSide;
        private static float _lastScale = -1f;

        private static void ApplyPlacement()
        {
            var side = Preferences.PartyHudPosition?.Value ?? PartyHudSide.Left;
            float scale = Mathf.Clamp(Preferences.PartyHudScale?.Value ?? 1f, 0.6f, 1.6f);
            if (side == _lastSide && Mathf.Approximately(scale, _lastScale)) return;
            _lastSide = side;
            _lastScale = scale;

            float x = side == PartyHudSide.Left ? 0f : 1f;
            _container.anchorMin = new Vector2(x, 0.5f);
            _container.anchorMax = new Vector2(x, 0.5f);
            _container.pivot = new Vector2(x, 0.5f);
            _container.anchoredPosition = new Vector2(side == PartyHudSide.Left ? EdgeMargin : -EdgeMargin, VerticalOffset);
            _container.localScale = Vector3.one * scale;
            foreach (var card in Ordered) card.SetSide(side);
        }

        private static void RefreshRoster()
        {
            var remotePlayers = MatchContext.Current?.RemotePlayers;
            if (remotePlayers == null) return;

            SeenThisRefresh.Clear();
            bool changed = false;
            remotePlayers.FillAllPlayers(RosterScratch);
            foreach (var player in RosterScratch)
            {
                ulong id = player.SteamId;
                SeenThisRefresh.Add(id);
                if (Cards.ContainsKey(id)) continue;

                var card = new Card(id, _container, _font, _lastSide);
                Cards[id] = card;
                Ordered.Add(card);
                changed = true;
            }

            foreach (var card in Ordered)
            {
                if (card.Leaving || SeenThisRefresh.Contains(card.SteamId)) continue;
                card.BeginLeave();
                Cards.Remove(card.SteamId);
                changed = true;
            }

            if (!changed) return;
            Ordered.Sort((a, b) => a.SteamId.CompareTo(b.SteamId));
            foreach (var card in Ordered)
            {
                if (!card.Leaving) card.SetColor(remotePlayers.GetPlayerColor(card.SteamId));
            }
        }

        internal static void ClearState()
        {
            foreach (var card in Ordered) card.Destroy();
            Cards.Clear();
            Ordered.Clear();
            if (_root) Object.Destroy(_root);
            if (_ownCanvas) Object.Destroy(_ownCanvas);
            _root = null;
            _ownCanvas = null;
            _container = null;
            _rootGroup = null;
            _cameraTransform = null;
            _nextRoster = 0f;
            _rootAlpha = 0f;
            _lastContainerHeight = float.NaN;
            _lastScale = -1f;
        }

        private static RectTransform NewRect(string name, Transform parent)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go.AddComponent<RectTransform>();
        }

        // From the top left, y goes down.
        private static void Place(RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
        }

        private static void Stretch(RectTransform rect, float inset = 0f)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(inset, inset);
            rect.offsetMax = new Vector2(-inset, -inset);
        }

        private static Image NewImage(string name, Transform parent, Sprite sprite, Color color, float radius)
        {
            var rect = NewRect(name, parent);
            var image = rect.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.type = Image.Type.Sliced;
            image.pixelsPerUnitMultiplier = PartyHudSprites.CornerMultiplier(radius);
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private static TextMeshProUGUI NewText(string name, Transform parent, TMP_FontAsset font, float size,
            Color color, TextAlignmentOptions alignment, bool bold)
        {
            var rect = NewRect(name, parent);
            var text = rect.gameObject.AddComponent<TextMeshProUGUI>();
            if (font) text.font = font;
            text.fontSize = size;
            text.color = color;
            text.alignment = alignment;
            text.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
            text.enableWordWrapping = false;
            text.overflowMode = TextOverflowModes.Ellipsis;
            text.raycastTarget = false;
            text.text = string.Empty;
            return text;
        }

        private static float Ease(float current, float target, float speed, float dt) =>
            Mathf.Lerp(current, target, 1f - Mathf.Exp(-speed * dt));

        private sealed class Slot
        {
            internal RectTransform Rect;
            internal RawImage Icon;
            internal TextMeshProUGUI Level;
            internal Image LevelBack;
        }

        private sealed class Card
        {
            private const float Pad = 12f;
            private const float PortraitSize = 56f;
            private const float ContentX = 84f;
            private const float BarWidth = CardWidth - ContentX - Pad;
            private const float WeaponTile = 26f;
            private const float TomeTile = 20f;
            private const float BaseHeight = 80f;
            private const float LoadoutHeight = 30f;

            internal readonly ulong SteamId;
            internal bool Leaving { get; private set; }
            internal bool Finished => Leaving && _appear <= 0f;
            internal float Height { get; private set; } = BaseHeight;

            private readonly RectTransform _rect;
            private readonly CanvasGroup _group;
            private readonly Image _outline;
            private readonly Image _accent;
            private readonly Image _ring;
            private readonly RectTransform _ringRect;
            private readonly RawImage _portrait;
            private readonly Image _levelBack;
            private readonly Image _levelRing;
            private readonly TextMeshProUGUI _levelText;
            private readonly TextMeshProUGUI _nameText;
            private readonly TextMeshProUGUI _distanceText;
            private readonly RectTransform _arrow;
            private readonly Image _arrowImage;
            private readonly Image[] _pingBars = new Image[3];
            private readonly RectTransform _hpTrack;
            private readonly RectTransform _hpChip;
            private readonly RectTransform _hpFill;
            private readonly TextMeshProUGUI _hpText;
            private readonly RectTransform _shieldTrack;
            private readonly RectTransform _shieldFill;
            private readonly TextMeshProUGUI _downText;
            private readonly RectTransform _loadout;
            private readonly TMP_FontAsset _font;
            private readonly List<Slot> _weaponSlots = new();
            private readonly List<Slot> _tomeSlots = new();

            private PartyHudSide _side;
            private Color _color = Color.white;
            private float _appear;
            private float _y = float.NaN;
            private float _fill = 1f;
            private float _chip = 1f;
            private float _chipHoldUntil;
            private float _shield;
            private float _flash;
            private Color _flashColor = DownColor;
            private float _shake;
            private float _speak;
            private int _lastHp = int.MinValue;
            private int _shownHp = int.MinValue;
            private int _shownMaxHp = int.MinValue;
            private int _shownLevel = int.MinValue;
            private int _shownDistance = int.MinValue;
            private int _shownPingBars = -1;
            private int _loadoutVersion = -1;
            private bool _dead;
            private bool _deadInitialised;
            private float _nextName;
            private float _nextPing;
            private ECharacter _shownCharacter = (ECharacter)(-1);

            internal Card(ulong steamId, RectTransform container, TMP_FontAsset font, PartyHudSide side)
            {
                SteamId = steamId;
                _font = font;
                _side = side;

                _rect = NewRect($"Player_{steamId}", container);
                Place(_rect, 0f, 0f, CardWidth, BaseHeight);
                _group = _rect.gameObject.AddComponent<CanvasGroup>();
                _group.alpha = 0f;

                var shadow = NewImage("Shadow", _rect, PartyHudSprites.Rounded, new Color(0f, 0f, 0f, 0.12f), 4f);
                Stretch(shadow.rectTransform);
                shadow.rectTransform.anchoredPosition = new Vector2(2f, -3f);

                Stretch(NewImage("Panel", _rect, PartyHudSprites.Rounded, PanelColor, 4f).rectTransform);
                _outline = NewImage("Outline", _rect, PartyHudSprites.Ring, FrameColor, 4f);
                Stretch(_outline.rectTransform);

                _accent = NewImage("Accent", _rect, PartyHudSprites.Rounded, Color.white, 2f);
                _accent.rectTransform.anchorMin = new Vector2(0f, 0f);
                _accent.rectTransform.anchorMax = new Vector2(0f, 1f);
                _accent.rectTransform.pivot = new Vector2(0f, 0.5f);
                _accent.rectTransform.offsetMin = new Vector2(5f, 16f);
                _accent.rectTransform.offsetMax = new Vector2(9f, -16f);

                _ring = NewImage("PortraitRing", _rect, PartyHudSprites.Rounded, Color.white, 4f);
                _ringRect = _ring.rectTransform;
                Place(_ringRect, Pad + 4f, 12f, PortraitSize, PortraitSize);
                _ringRect.pivot = new Vector2(0.5f, 0.5f);
                _ringRect.anchoredPosition = new Vector2(Pad + 4f + PortraitSize * 0.5f, -12f - PortraitSize * 0.5f);

                var mask = NewImage("PortraitMask", _ringRect, PartyHudSprites.Rounded, new Color(0.035f, 0.035f, 0.035f, 1f), 3f);
                Stretch(mask.rectTransform, 3f);
                mask.gameObject.AddComponent<Mask>().showMaskGraphic = true;

                var portraitRect = NewRect("Portrait", mask.rectTransform);
                Stretch(portraitRect);
                _portrait = portraitRect.gameObject.AddComponent<RawImage>();
                _portrait.raycastTarget = false;
                _portrait.color = Color.clear;

                _levelBack = NewImage("LevelPill", _rect, PartyHudSprites.Rounded, Color.black, 3f);
                Place(_levelBack.rectTransform, Pad + 4f + PortraitSize * 0.5f - 19f, 12f + PortraitSize - 10f, 38f, 18f);
                _levelRing = NewImage("LevelRing", _levelBack.rectTransform, PartyHudSprites.Ring, FrameColor, 3f);
                Stretch(_levelRing.rectTransform);
                _levelText = NewText("Level", _levelBack.rectTransform, font, 12f, TextColor, TextAlignmentOptions.Center, true);
                Stretch(_levelText.rectTransform);

                _nameText = NewText("Name", _rect, font, 18f, TextColor, TextAlignmentOptions.MidlineLeft, true);
                Place(_nameText.rectTransform, ContentX, 9f, BarWidth - 92f, 24f);

                for (int i = 0; i < _pingBars.Length; i++)
                {
                    float barHeight = 6f + i * 3.5f;
                    var bar = NewImage($"Ping{i}", _rect, PartyHudSprites.Rounded, SubtleText, 1.5f);
                    Place(bar.rectTransform, CardWidth - Pad - 16f + i * 6f, 27f - barHeight, 4f, barHeight);
                    _pingBars[i] = bar;
                }

                // Arrow and distance. Left-aligned so the arrow stays next to the number.
                _distanceText = NewText("Distance", _rect, font, 13f, SubtleText, TextAlignmentOptions.MidlineLeft, false);
                Place(_distanceText.rectTransform, CardWidth - Pad - 16f - 6f - 46f, 9f, 46f, 24f);

                _arrowImage = NewImage("Arrow", _rect, PartyHudSprites.Arrow, SubtleText, 1f);
                _arrowImage.type = Image.Type.Simple;
                _arrow = _arrowImage.rectTransform;
                _arrow.anchorMin = new Vector2(0f, 1f);
                _arrow.anchorMax = new Vector2(0f, 1f);
                _arrow.pivot = new Vector2(0.5f, 0.5f);
                _arrow.sizeDelta = new Vector2(12f, 12f);
                _arrow.anchoredPosition = new Vector2(CardWidth - Pad - 16f - 6f - 46f - 9f, -21f);

                _hpTrack = NewImage("HpTrack", _rect, PartyHudSprites.Rounded, TrackColor, 2f).rectTransform;
                Place(_hpTrack, ContentX, 46f, BarWidth, 16f);
                _hpChip = NewImage("HpChip", _hpTrack, PartyHudSprites.Rounded, ChipColor, 2f).rectTransform;
                var hpFillImage = NewImage("HpFill", _hpTrack, PartyHudSprites.Rounded, HealthFillColor, 2f);
                _hpFill = hpFillImage.rectTransform;
                _hpText = NewText("HpText", _hpTrack, font, 13f, Color.white, TextAlignmentOptions.Center, true);
                Stretch(_hpText.rectTransform);

                _shieldTrack = NewImage("ShieldTrack", _rect, PartyHudSprites.Rounded, TrackColor, 2.5f).rectTransform;
                Place(_shieldTrack, ContentX, 37f, BarWidth, 5f);
                _shieldFill = NewImage("ShieldFill", _shieldTrack, PartyHudSprites.Rounded, ShieldColor, 2.5f).rectTransform;

                _downText = NewText("Down", _rect, font, 15f, DownColor, TextAlignmentOptions.MidlineLeft, true);
                Place(_downText.rectTransform, ContentX, 35f, BarWidth, 20f);
                _downText.gameObject.SetActive(false);

                _loadout = NewRect("Loadout", _rect);
                Place(_loadout, ContentX, 70f, BarWidth, WeaponTile);

                SetBar(_hpFill, _hpTrack, 1f);
                SetBar(_hpChip, _hpTrack, 1f);
                SetBar(_shieldFill, _shieldTrack, 0f);
                SetSide(side);
            }

            internal void SetColor(Color color)
            {
                _color = color;
                _accent.color = color;
                _levelRing.color = FrameColor;
            }

            internal void SetSide(PartyHudSide side) => _side = side;

            internal void BeginLeave() => Leaving = true;

            internal void Destroy()
            {
                if (_rect) Object.Destroy(_rect.gameObject);
            }

            internal void Layout(float dt, float targetY)
            {
                if (float.IsNaN(_y)) _y = targetY;
                _y = Ease(_y, targetY, 14f, dt);

                float slide = (1f - EaseOutCubic(_appear)) * 40f * (_side == PartyHudSide.Left ? -1f : 1f);
                float shake = _shake > 0f ? Mathf.Sin(Time.unscaledTime * 70f) * 3.5f * _shake : 0f;
                _rect.anchoredPosition = new Vector2(slide + shake, -_y);
                _rect.sizeDelta = new Vector2(CardWidth, Height);
            }

            internal void Update(float dt, float now, Transform localTransform, Transform cameraTransform)
            {
                _appear = Mathf.MoveTowards(_appear, Leaving ? 0f : 1f, dt * 4f);
                _flash = Mathf.MoveTowards(_flash, 0f, dt * 3f);
                _shake = Mathf.MoveTowards(_shake, 0f, dt * 4f);

                var player = MatchContext.Current?.RemotePlayers.GetPlayer(new CSteamID(SteamId));
                if (Leaving || !player)
                {
                    _group.alpha = EaseOutCubic(_appear) * (player ? 1f : 0.6f);
                    return;
                }

                var state = player.State;
                UpdatePortrait(player);
                UpdateHealth(state, dt, now);
                UpdateDeath(state.IsDead, now);
                UpdateVoice(dt, now);

                if (now >= _nextName)
                    UpdateName(now);

                if (now >= _nextPing)
                {
                    _nextPing = now + 1f;
                    UpdatePing();
                }

                UpdateLoadout();
                UpdateDirection(player, localTransform, cameraTransform);

                // Frame color: flashes on hit and revive, pulses at low health.
                float lowPulse = !_dead && _fill < 0.3f && _fill > 0f ? (Mathf.Sin(now * 6f) + 1f) * 0.5f : 0f;
                var outline = FrameColor;
                outline = Color.Lerp(outline, HpLow, lowPulse * 0.75f);
                outline = Color.Lerp(outline, _flashColor, _flash);
                if (_dead) outline = Color.Lerp(FrameColor, _flashColor, _flash);
                _outline.color = outline;

                _group.alpha = EaseOutCubic(_appear);
            }

            // Same name cache as the lobby list, so it's normally filled already.
            private void UpdateName(float now)
            {
                var name = SteamPersonaNameCache.GetOrRequestName(new CSteamID(SteamId));
                _nextName = now + (string.IsNullOrEmpty(name) ? 0.5f : 5f);
                if (!string.IsNullOrEmpty(name) && _nameText.text != name) _nameText.text = name;
            }

            private void UpdatePortrait(NetworkedPlayer player)
            {
                if (player.Character == _shownCharacter) return;
                var data = DataManager.Instance?.GetCharacterData(player.Character);
                if (data == null || data.icon == null) return;
                _shownCharacter = player.Character;
                _portrait.texture = data.icon;
                _portrait.color = _dead ? DeadTint : Color.white;
            }

            private static readonly Color DeadTint = new(0.32f, 0.32f, 0.36f, 1f);

            private void UpdateHealth(PlayerState state, float dt, float now)
            {
                int hp = Mathf.Max(0, state.CurrentHp);
                int maxHp = Mathf.Max(0, state.MaxHp);
                float target = maxHp > 0 ? Mathf.Clamp01((float)hp / maxHp) : 0f;

                if (_lastHp != int.MinValue && hp < _lastHp && !_dead)
                {
                    _flashColor = new Color(HpLow.r, HpLow.g, HpLow.b, 1f);
                    _flash = 1f;
                    _shake = Mathf.Clamp01((float)(_lastHp - hp) / Mathf.Max(1, maxHp) * 6f + 0.35f);
                    _chipHoldUntil = now + 0.45f;
                }
                _lastHp = hp;

                _fill = Ease(_fill, target, 18f, dt);
                if (target >= _chip) _chip = Mathf.Max(_fill, target);
                else if (now >= _chipHoldUntil) _chip = Ease(_chip, target, 3.5f, dt);

                SetBar(_hpFill, _hpTrack, _fill);
                SetBar(_hpChip, _hpTrack, _chip);

                if (hp != _shownHp || maxHp != _shownMaxHp)
                {
                    _shownHp = hp;
                    _shownMaxHp = maxHp;
                    _hpText.text = maxHp > 0 ? $"{hp}/{maxHp}" : string.Empty;
                }

                float shieldTarget = state.MaxShield > 0f ? Mathf.Clamp01(state.Shield / state.MaxShield) : 0f;
                _shield = Ease(_shield, shieldTarget, 14f, dt);
                bool showShield = state.MaxShield > 0f && !_dead;
                if (_shieldTrack.gameObject.activeSelf != showShield) _shieldTrack.gameObject.SetActive(showShield);
                if (showShield) SetBar(_shieldFill, _shieldTrack, _shield);
            }

            private void UpdateDeath(bool dead, float now)
            {
                if (!_deadInitialised || dead != _dead)
                {
                    if (_deadInitialised && !dead)
                    {
                        _flashColor = new Color(SpeakColor.r, SpeakColor.g, SpeakColor.b, 1f);
                        _flash = 1f;
                    }
                    _deadInitialised = true;
                    _dead = dead;
                    _hpTrack.gameObject.SetActive(!dead);
                    _downText.gameObject.SetActive(dead);
                    _portrait.color = dead ? DeadTint : (_portrait.texture ? Color.white : Color.clear);
                    _accent.color = dead ? DownColor : _color;
                    if (dead) _downText.text = "DOWN  <color=#9EA6B8><size=80%>needs a revive</size></color>";
                }

                if (dead) _downText.alpha = 0.65f + 0.35f * (Mathf.Sin(now * 4f) + 1f) * 0.5f;
            }

            private void UpdateVoice(float dt, float now)
            {
                bool speaking = VoiceChatManager.Instance != null && VoiceChatManager.Instance.IsSpeakerSpeaking(SteamId);
                _speak = Ease(_speak, speaking ? 1f : 0f, 10f, dt);
                var baseRing = _dead ? new Color(0.35f, 0.35f, 0.4f, 1f) : _color;
                _ring.color = Color.Lerp(baseRing, SpeakColor, _speak);
                float pulse = 1f + _speak * 0.05f * (Mathf.Sin(now * 9f) + 1f) * 0.5f;
                _ringRect.localScale = new Vector3(pulse, pulse, 1f);
            }

            private void UpdatePing()
            {
                int bars = 0;
                Color color = SubtleText;
                if (PartyStatus.TryGetPing(SteamId, out int ping))
                {
                    if (ping < 80) { bars = 3; color = HpHigh; }
                    else if (ping < 160) { bars = 2; color = HpMid; }
                    else { bars = 1; color = HpLow; }
                }

                if (bars == _shownPingBars) return;
                _shownPingBars = bars;
                for (int i = 0; i < _pingBars.Length; i++)
                    _pingBars[i].color = i < bars ? color : new Color(1f, 1f, 1f, 0.12f);
            }

            private void UpdateDirection(NetworkedPlayer player, Transform localTransform, Transform cameraTransform)
            {
                if (!localTransform)
                {
                    SetDistance(-1);
                    return;
                }

                Vector3 target = player.transform.position;
                if (_dead)
                {
                    var shrine = MatchContext.Current?.ReviveShrines.GetShrine(SteamId);
                    if (shrine) target = shrine.transform.position;
                }

                Vector3 delta = target - localTransform.position;
                float distance = delta.magnitude;
                int meters = Mathf.RoundToInt(distance);
                SetDistance(meters >= 6 ? meters : -1);

                bool showArrow = meters >= 6 && cameraTransform;
                if (_arrow.gameObject.activeSelf != showArrow) _arrow.gameObject.SetActive(showArrow);
                if (!showArrow) return;

                var forward = cameraTransform.forward;
                forward.y = 0f;
                delta.y = 0f;
                if (forward.sqrMagnitude < 0.0001f || delta.sqrMagnitude < 0.0001f) return;
                float angle = Vector3.SignedAngle(forward, delta, Vector3.up);
                _arrow.localEulerAngles = new Vector3(0f, 0f, -angle);
                _arrowImage.color = _dead ? DownColor : Color.Lerp(SubtleText, TextColor, 0.35f);
            }

            private void SetDistance(int meters)
            {
                if (meters == _shownDistance) return;
                _shownDistance = meters;
                _distanceText.text = meters >= 0 ? $"{meters}m" : string.Empty;
            }

            private void UpdateLoadout()
            {
                if (!PartyStatus.TryGetLoadout(SteamId, out var loadout))
                {
                    if (_shownLevel != -1)
                    {
                        _shownLevel = -1;
                        _levelText.text = "-";
                    }
                    Height = BaseHeight;
                    return;
                }

                if (loadout.Level != _shownLevel)
                {
                    _shownLevel = loadout.Level;
                    _levelText.text = $"<size=75%><color=#FFFFFFAA>LV</color></size> {loadout.Level}";
                }

                if (loadout.Version == _loadoutVersion) return;
                _loadoutVersion = loadout.Version;

                float x = 0f;
                x = FillSlots(_weaponSlots, loadout.Weapons, true, x, WeaponTile);
                if (loadout.Weapons.Count > 0 && loadout.Tomes.Count > 0) x += 8f;
                FillSlots(_tomeSlots, loadout.Tomes, false, x, TomeTile);

                bool hasLoadout = loadout.Weapons.Count + loadout.Tomes.Count > 0;
                Height = hasLoadout ? BaseHeight + LoadoutHeight - 4f : BaseHeight;
            }

            private float FillSlots(List<Slot> slots, List<PlayerLoadoutMessage.Entry> entries, bool weapons, float x, float size)
            {
                var data = DataManager.Instance;
                int shown = 0;
                foreach (var entry in entries)
                {
                    Texture icon = null;
                    if (data != null)
                    {
                        if (weapons) icon = data.GetWeapon((EWeapon)entry.Type)?.icon;
                        else icon = data.GetTome((ETome)entry.Type)?.icon;
                    }
                    if (icon == null) continue;
                    if (x + size > BarWidth) break;

                    var slot = shown < slots.Count ? slots[shown] : AddSlot(slots, size);
                    slot.Rect.gameObject.SetActive(true);
                    Place(slot.Rect, x, (WeaponTile - size) * 0.5f, size, size);
                    slot.Icon.texture = icon;
                    bool showLevel = entry.Level > 1;
                    slot.LevelBack.gameObject.SetActive(showLevel);
                    if (showLevel) slot.Level.text = entry.Level.ToString();
                    x += size + 4f;
                    shown++;
                }

                for (int i = shown; i < slots.Count; i++) slots[i].Rect.gameObject.SetActive(false);
                return x;
            }

            private Slot AddSlot(List<Slot> slots, float size)
            {
                var tile = NewImage("Tile", _loadout, PartyHudSprites.Rounded, TileColor, 3f);
                var iconRect = NewRect("Icon", tile.rectTransform);
                Stretch(iconRect, 2.5f);
                var icon = iconRect.gameObject.AddComponent<RawImage>();
                icon.raycastTarget = false;

                var levelBack = NewImage("LevelBack", tile.rectTransform, PartyHudSprites.Rounded, Color.black, 2f);
                var levelRect = levelBack.rectTransform;
                levelRect.anchorMin = new Vector2(1f, 0f);
                levelRect.anchorMax = new Vector2(1f, 0f);
                levelRect.pivot = new Vector2(1f, 0f);
                levelRect.anchoredPosition = new Vector2(3f, -3f);
                levelRect.sizeDelta = new Vector2(size * 0.62f, size * 0.5f);
                var level = NewText("Level", levelRect, _font, size * 0.42f, TextColor, TextAlignmentOptions.Center, true);
                Stretch(level.rectTransform);

                var slot = new Slot { Rect = tile.rectTransform, Icon = icon, Level = level, LevelBack = levelBack };
                slots.Add(slot);
                return slot;
            }

            private static void SetBar(RectTransform fill, RectTransform track, float fraction)
            {
                bool show = fraction > 0.002f;
                if (fill.gameObject.activeSelf != show) fill.gameObject.SetActive(show);
                if (!show) return;

                // Narrower than its height it looks broken, so keep it at least a circle.
                var size = track.sizeDelta;
                float minimum = size.x > 0f ? Mathf.Min(1f, size.y / size.x) : 0f;
                fill.anchorMin = Vector2.zero;
                fill.anchorMax = new Vector2(Mathf.Max(fraction, minimum), 1f);
                fill.offsetMin = Vector2.zero;
                fill.offsetMax = Vector2.zero;
            }

            private static float EaseOutCubic(float t)
            {
                t = Mathf.Clamp01(t);
                float inv = 1f - t;
                return 1f - inv * inv * inv;
            }
        }
    }
}

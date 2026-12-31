using System;
using System.Collections.Generic;
using Assets.Scripts.Actors.Enemies;
using Assets.Scripts.Camera;
using Megabonk.BonkWithFriends.Managers.Enemies;
using Megabonk.BonkWithFriends.Networking.Messages;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Networking.Steam;
using Megabonk.BonkWithFriends.Steam;
using Rewired;
using TMPro;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Managers.Ping;

// Team ping: marks what you're looking at for everyone with a beam in your color and a minimap
// arrow, for a few seconds. Enemies and objects also get an outline and their name, and the mark
// follows them. One per player, a new one replaces the old.
//
// Updated from BWFSteamManager.Update, cleared by MatchContext. Multiplayer only.
internal static class TeamPingManager
{
    private const float DurationSeconds = 6f;
    private const float CooldownSeconds = 0.5f;
    // The host drops pings that come faster than this, so nobody can spam.
    private const float RelayIntervalSeconds = 0.25f;

    private const float MaxDistance = 400f;
    private const float FallbackDistance = 30f;
    private const int MaxRaycasts = 8;
    private const float RaycastSkip = 0.05f;
    // Way outside any map (crypts are near 7500). Catches bad data.
    private const float MaxCoordinate = 20000f;

    private const float BeamHeight = 25f;
    private const float BeamBaseWidth = 0.6f;
    private const float BeamTipWidth = 0.1f;

    // Bosses and elites don't have to be hit exactly.
    private const float BigEnemyAimRadius = 1.5f;
    private const float LabelFontSize = 8f;
    // The label is drawn at its normal size at this distance and scaled to look the same elsewhere.
    private const float LabelDistance = 20f;

    private sealed class Marker
    {
        internal GameObject Object;
        internal Transform Transform;
        internal float ExpiresAt;

        internal TeamPingTarget Target;
        internal uint TargetId;
        internal IntPtr EnemyPointer;
        internal Transform TargetTransform;
        internal float Height;
        internal LineRenderer Beam;
        internal PingHighlight Highlight;
        internal string Name;
        internal Transform Label;
        internal TextMeshPro LabelText;
        internal int ShownDistance = -1;
    }

    private static readonly Dictionary<ulong, Marker> _markers = new();
    private static readonly Dictionary<ulong, float> _lastRelayedAt = new();
    private static readonly List<ulong> _expiredScratch = new();
    private static Material _beamMaterial;
    private static bool _keyWasHeld;
    private static float _nextPingAllowedAt;

    internal static void Tick()
    {
        if (SteamNetworkManager.Mode == SteamNetworkMode.None)
        {
            if (_markers.Count > 0) ClearState();
            _keyWasHeld = false;
            return;
        }

        float now = Time.unscaledTime;
        if (_markers.Count > 0)
        {
            RemoveExpired(now);
            UpdateTargets();
        }

        bool held = IsKeyHeld(Preferences.PingKey.Value);
        bool pressed = held && !_keyWasHeld;
        _keyWasHeld = held;
        if (!pressed || now < _nextPingAllowedAt)
            return;
        if (MatchContext.Current?.GameState.HasGameStarted != true)
            return;

        try
        {
            PlaceLocalPing(now);
        }
        catch (Exception ex)
        {
            ModLogger.Error("[TeamPing] Could not place a ping.", ex);
        }
    }

    internal static void ClearState()
    {
        _expiredScratch.Clear();
        foreach (var pair in _markers)
            _expiredScratch.Add(pair.Key);
        foreach (ulong owner in _expiredScratch)
            Remove(owner);
        _expiredScratch.Clear();

        _lastRelayedAt.Clear();
        _keyWasHeld = false;
        _nextPingAllowedAt = 0f;
    }

    [NetworkMessageHandler(MessageType.TeamPing)]
    private static void Receive(SteamNetworkMessage message)
    {
        var msg = message.Deserialize<TeamPingMessage>();
        // A ping from the last floor.
        if (!EnemyMessageStamp.IsCurrent(msg.SessionId, msg.RoundId) || !IsValid(msg.Position))
            return;

        float now = Time.unscaledTime;
        if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
        {
            // Don't trust the player id in the message, use the sender's.
            ulong sender = message.SteamUserId.m_SteamID;
            msg.SteamUserId = sender;
            if (_lastRelayedAt.TryGetValue(sender, out float last) && now - last < RelayIntervalSeconds)
                return;
            _lastRelayedAt[sender] = now;
            SteamNetworkServer.Instance?.BroadcastMessageExcept(msg, message.SteamUserId);
        }

        // We already drew our own.
        if (msg.SteamUserId == 0 || msg.SteamUserId == LocalSteamIdentity.UserId.m_SteamID)
            return;

        Show(msg, now);
    }

    private static void PlaceLocalPing(float now)
    {
        var game = GameManager.Instance;
        var camera = game != null && game.playerCamera != null ? game.playerCamera.camera : null;
        if (!camera)
            return;

        // The camera is behind the player, so skip the player's own colliders.
        var player = game.player;
        Vector3 position = LookedAtPoint(camera.transform, player ? player.transform : null, out var target, out uint targetId);
        if (!IsValid(position))
            return;

        _nextPingAllowedAt = now + CooldownSeconds;

        ulong localId = LocalSteamIdentity.UserId.m_SteamID;
        var msg = new TeamPingMessage
        {
            SessionId = EnemyMessageStamp.SessionId,
            RoundId = EnemyMessageStamp.RoundId,
            SteamUserId = localId,
            Position = position,
            Target = target,
            TargetId = targetId
        };
        if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            SteamNetworkServer.Instance?.BroadcastMessage(msg);
        else
            SteamNetworkClient.Instance?.SendMessage(msg);

        Show(msg, now);
    }

    private static Vector3 LookedAtPoint(Transform cameraTransform, Transform ownPlayer,
        out TeamPingTarget target, out uint targetId)
    {
        target = TeamPingTarget.Spot;
        targetId = 0;
        Vector3 start = cameraTransform.position;
        Vector3 forward = cameraTransform.forward;
        Vector3 origin = start;
        float remaining = MaxDistance;

        for (int i = 0; i < MaxRaycasts && remaining > 0f; i++)
        {
            if (!Physics.Raycast(origin, forward, out RaycastHit hit, remaining, ~0, QueryTriggerInteraction.Ignore))
                break;

            var collider = hit.collider;
            if (collider && (ownPlayer == null || !collider.transform.IsChildOf(ownPlayer)))
            {
                if (PingTargets.TryGetEnemy(collider, out _, out targetId))
                    target = TeamPingTarget.Enemy;
                else if (PingTargets.TryGetObject(collider, out int objectId))
                {
                    target = TeamPingTarget.Object;
                    targetId = (uint)objectId;
                }
                else if (TryAimAtBigEnemy(start, forward, Vector3.Distance(start, hit.point), out targetId))
                    target = TeamPingTarget.Enemy;
                return hit.point;
            }

            float skipped = hit.distance + RaycastSkip;
            origin += forward * skipped;
            remaining -= skipped;
        }

        if (TryAimAtBigEnemy(start, forward, MaxDistance, out targetId))
            target = TeamPingTarget.Enemy;

        // Looking at the sky, so mark a point a bit ahead.
        return start + forward * FallbackDistance;
    }

    private static bool TryAimAtBigEnemy(Vector3 start, Vector3 forward, float maxDistance, out uint id)
    {
        id = 0;
        float best = float.MaxValue;
        var hits = Physics.SphereCastAll(start, BigEnemyAimRadius, forward, maxDistance,
            GameManager.Instance.whatIsEnemy.value, QueryTriggerInteraction.Ignore);
        foreach (var hit in hits)
        {
            if (hit.distance >= best || !hit.collider ||
                !PingTargets.TryGetEnemy(hit.collider, out Enemy enemy, out uint enemyId) ||
                (!enemy.IsBoss() && !enemy.IsElite()))
                continue;
            best = hit.distance;
            id = enemyId;
        }
        return best < float.MaxValue;
    }

    private static void Show(TeamPingMessage ping, float now)
    {
        ulong ownerId = ping.SteamUserId;
        Vector3 position = ping.Position;
        Remove(ownerId);

        Color color = ColorFor(ownerId);
        var marker = new GameObject("BWF_TeamPing");
        var transform = marker.transform;
        transform.position = position;

        var beam = marker.AddComponent<LineRenderer>();
        beam.useWorldSpace = true;
        beam.positionCount = 2;
        beam.SetPosition(0, position);
        beam.SetPosition(1, position + Vector3.up * BeamHeight);
        beam.startWidth = BeamBaseWidth;
        beam.endWidth = BeamTipWidth;
        beam.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        beam.receiveShadows = false;
        // Shared by all beams. The color comes from the line itself.
        var material = BeamMaterial();
        if (material)
            beam.sharedMaterial = material;
        beam.startColor = color;
        beam.endColor = new Color(color.r, color.g, color.b, 0.1f);

        try
        {
            var minimap = Minimap();
            if (minimap)
                minimap.AddArrow(transform, color);
        }
        catch (Exception ex)
        {
            ModLogger.Warning("[TeamPing] Could not add the minimap arrow.", ex);
        }

        var entry = new Marker { Object = marker, Transform = transform, Beam = beam, ExpiresAt = now + DurationSeconds };
        _markers[ownerId] = entry;

        try
        {
            AttachTarget(entry, ping, color);
        }
        catch (Exception ex)
        {
            // The beam still marks the spot.
            ModLogger.Warning("[TeamPing] Could not highlight the pinged target.", ex);
        }
    }

    // If we don't have the target (yet), it stays a normal ping on that spot.
    private static void AttachTarget(Marker marker, TeamPingMessage ping, Color color)
    {
        if (ping.Target == TeamPingTarget.Enemy)
        {
            var enemy = PingTargets.FindEnemy(ping.TargetId);
            if (!enemy)
                return;
            marker.EnemyPointer = enemy.Pointer;
            marker.TargetTransform = enemy.transform;
            marker.Height = enemy.GetHeight();
            marker.Name = PingTargets.NameOf(enemy);
            marker.Highlight = PingHighlight.ForEnemy(enemy.renderer, color);
        }
        else if (ping.Target == TeamPingTarget.Object)
        {
            var target = PingTargets.FindObject((int)ping.TargetId);
            if (!target)
                return;
            marker.TargetTransform = target.transform;
            marker.Height = Mathf.Max(1f, ping.Position.y - target.transform.position.y);
            marker.Name = PingTargets.NameOf(target);
            marker.Highlight = PingHighlight.ForObject(target, color);
        }
        else
        {
            return;
        }

        // Set last, so UpdateTargets never sees a half-finished one.
        marker.TargetId = ping.TargetId;
        marker.Target = ping.Target;

        var label = new GameObject("Label");
        marker.Label = label.transform;
        marker.Label.SetParent(marker.Transform, false);
        var text = label.AddComponent<TextMeshPro>();
        text.fontSize = LabelFontSize;
        text.alignment = TextAlignmentOptions.Center;
        text.enableWordWrapping = false;
        text.color = color;
        text.outlineColor = Color.black;
        text.outlineWidth = 0.25f;
        text.rectTransform.sizeDelta = new Vector2(30f, 3f);
        marker.LabelText = text;
    }

    private static void UpdateTargets()
    {
        var game = GameManager.Instance;
        var camera = game != null && game.playerCamera != null ? game.playerCamera.camera : null;
        var cameraTransform = camera ? camera.transform : null;

        _expiredScratch.Clear();
        foreach (var pair in _markers)
        {
            var marker = pair.Value;
            if (marker.Target == TeamPingTarget.Spot)
                continue;
            // Dead, opened or despawned. Enemies are pooled, so also check it's still the same one.
            if (!IsTargetAlive(marker))
            {
                _expiredScratch.Add(pair.Key);
                continue;
            }

            Vector3 position = marker.TargetTransform.position;
            marker.Transform.position = position;
            Vector3 top = position + Vector3.up * marker.Height;
            marker.Beam.SetPosition(0, top);
            marker.Beam.SetPosition(1, top + Vector3.up * BeamHeight);

            if (!cameraTransform || !marker.Label)
                continue;
            float distance = Vector3.Distance(cameraTransform.position, top);
            float scale = Mathf.Max(0.3f, distance / LabelDistance);
            marker.Label.position = top + Vector3.up * scale;
            marker.Label.rotation = cameraTransform.rotation;
            marker.Label.localScale = Vector3.one * scale;

            int meters = Mathf.RoundToInt(distance);
            if (meters != marker.ShownDistance)
            {
                marker.ShownDistance = meters;
                marker.LabelText.text = $"{marker.Name} {meters}m";
            }
        }
        foreach (ulong owner in _expiredScratch)
            Remove(owner);
        _expiredScratch.Clear();
    }

    private static bool IsTargetAlive(Marker marker)
    {
        if (!marker.TargetTransform)
            return false;
        if (marker.Target == TeamPingTarget.Object)
            return PingTargets.FindObject((int)marker.TargetId);

        var enemy = PingTargets.FindEnemy(marker.TargetId);
        return enemy && enemy.Pointer == marker.EnemyPointer;
    }

    private static void RemoveExpired(float now)
    {
        _expiredScratch.Clear();
        foreach (var pair in _markers)
        {
            // A scene change removes the marker early.
            if (now >= pair.Value.ExpiresAt || !pair.Value.Object)
                _expiredScratch.Add(pair.Key);
        }
        foreach (ulong owner in _expiredScratch)
            Remove(owner);
        _expiredScratch.Clear();
    }

    private static void Remove(ulong ownerId)
    {
        if (!_markers.Remove(ownerId, out var marker))
            return;

        // The target can outlive our marker, so always clean it up.
        marker.Highlight?.Remove();
        if (!marker.Object)
            return;

        try
        {
            var minimap = Minimap();
            if (minimap)
                minimap.RemoveArrow(marker.Transform);
        }
        catch (Exception ex)
        {
            ModLogger.Warning("[TeamPing] Could not remove the minimap arrow.", ex);
        }

        UnityEngine.Object.Destroy(marker.Object);
    }

    // Same color as the player's minimap arrow and party card. Ours is white, since the other
    // colors are all given to teammates.
    private static Color ColorFor(ulong ownerId)
    {
        if (ownerId == LocalSteamIdentity.UserId.m_SteamID)
            return Color.white;
        var remotePlayers = MatchContext.Current?.RemotePlayers;
        return remotePlayers != null ? remotePlayers.GetPlayerColor(ownerId) : Color.white;
    }

    private static Material BeamMaterial()
    {
        if (_beamMaterial)
            return _beamMaterial;

        var shader = Shader.Find("Sprites/Default");
        if (!shader)
        {
            ModLogger.Warning("[TeamPing] No shader found for the ping beam; the minimap arrow is still shown.");
            return null;
        }

        // Kept between floors.
        _beamMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        return _beamMaterial;
    }

    private static MinimapCamera Minimap()
    {
        var player = GameManager.Instance != null ? GameManager.Instance.player : null;
        if (!player || !player.minimapCamera)
            return null;
        return player.minimapCamera.GetComponent<MinimapCamera>();
    }

    private static bool IsValid(Vector3 position) =>
        MathF.Abs(position.x) <= MaxCoordinate && MathF.Abs(position.y) <= MaxCoordinate
        && MathF.Abs(position.z) <= MaxCoordinate;

    // We detect the press ourselves, so mouse and keyboard work the same.
    private static bool IsKeyHeld(KeyCode key)
    {
        if (key == KeyCode.None)
            return false;

        try
        {
            // Rewired's keyboard has no mouse buttons, so use Unity's input.
            if (key >= KeyCode.Mouse0 && key <= KeyCode.Mouse6)
                return Input.GetKey(key);

            // Same Rewired keyboard as the voice and boss rally hotkeys.
            var keyboard = ReInput.players?.AllPlayers?[1]?.controllers?.Keyboard;
            return keyboard != null && keyboard.GetKey(key);
        }
        catch
        {
            // Input isn't ready during some scene changes.
            return false;
        }
    }
}

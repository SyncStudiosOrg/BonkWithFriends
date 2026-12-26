using System;
using System.Collections.Generic;
using Assets.Scripts.Camera;
using Megabonk.BonkWithFriends.Managers.Enemies;
using Megabonk.BonkWithFriends.Networking.Messages;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Networking.Steam;
using Megabonk.BonkWithFriends.Steam;
using Rewired;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Managers.Ping;

// Team ping: marks the spot you're looking at for everyone with a beam in your color and a minimap
// arrow, for a few seconds. One per player, a new one replaces the old.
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

    private sealed class Marker
    {
        internal GameObject Object;
        internal Transform Transform;
        internal float ExpiresAt;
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
        if (_markers.Count > 0) RemoveExpired(now);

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

        Show(msg.SteamUserId, msg.Position, now);
    }

    private static void PlaceLocalPing(float now)
    {
        var game = GameManager.Instance;
        var camera = game != null && game.playerCamera != null ? game.playerCamera.camera : null;
        if (!camera)
            return;

        // The camera is behind the player, so skip the player's own colliders.
        var player = game.player;
        Vector3 position = LookedAtPoint(camera.transform, player ? player.transform : null);
        if (!IsValid(position))
            return;

        _nextPingAllowedAt = now + CooldownSeconds;

        ulong localId = LocalSteamIdentity.UserId.m_SteamID;
        var msg = new TeamPingMessage
        {
            SessionId = EnemyMessageStamp.SessionId,
            RoundId = EnemyMessageStamp.RoundId,
            SteamUserId = localId,
            Position = position
        };
        if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            SteamNetworkServer.Instance?.BroadcastMessage(msg);
        else
            SteamNetworkClient.Instance?.SendMessage(msg);

        Show(localId, position, now);
    }

    private static Vector3 LookedAtPoint(Transform cameraTransform, Transform ownPlayer)
    {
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
                return hit.point;

            float skipped = hit.distance + RaycastSkip;
            origin += forward * skipped;
            remaining -= skipped;
        }

        // Looking at the sky, so mark a point a bit ahead.
        return start + forward * FallbackDistance;
    }

    private static void Show(ulong ownerId, Vector3 position, float now)
    {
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

        _markers[ownerId] = new Marker { Object = marker, Transform = transform, ExpiresAt = now + DurationSeconds };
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
        if (!_markers.Remove(ownerId, out var marker) || !marker.Object)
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

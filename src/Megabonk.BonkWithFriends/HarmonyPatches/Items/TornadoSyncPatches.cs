using System;
using System.Collections.Generic;
using Assets.Scripts.Actors.Player;
using Assets.Scripts.Utility;
using HarmonyLib;
using Megabonk.BonkWithFriends.Managers.Enemies;
using Megabonk.BonkWithFriends.Networking.Messages;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Steam;
using UnityEngine;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Items;

[HarmonyPatch]
internal static class TornadoSyncPatches
{
    private sealed class HostState
    {
        internal uint Id, Sequence;
        internal Tornado Tornado;
        internal float NextSend, StartTime = float.NaN;
    }
    private sealed class Replica
    {
        internal Tornado Tornado;
        internal Transform Transform;
        internal TornadoStateMessage State;
        internal float ReceivedAt;
        internal float Volume;
    }
    private static readonly Dictionary<IntPtr, HostState> Hosts = new();
    private static readonly Dictionary<uint, Replica> Replicas = new();
    private static readonly Dictionary<IntPtr, Replica> ByInstance = new();
    private static readonly Dictionary<uint, uint> Sequences = new();
    private static uint _nextId;
    private static float _nextCleanup;
    private static readonly List<IntPtr> Removed = new();
    private static float _nextLiftReport;
    private static int _fixedChecks, _liftSteps, _queryChecks;
    private static string _liftStatus = "waiting for FixedUpdate";
    private static string _nearestStatus = "no query";
    private static float _lastDistance = float.PositiveInfinity, _lastForce, _lastMass, _nearestRadius;
    private static uint _nearestId;
    private static Vector3 _nearestPosition, _nearestBodyPosition, _nearestRbPosition;

    [HarmonyPrefix]
    [HarmonyPatch(typeof(EffectManager), nameof(EffectManager.SpawnTornadoes))]
    private static bool SpawnTornadoes_Prefix() => SteamNetworkManager.Mode != SteamNetworkMode.Client;

    [HarmonyPrefix]
    [HarmonyPatch(typeof(Tornado), "Start")]
    private static bool Start_Prefix() => SteamNetworkManager.Mode != SteamNetworkMode.Client;

    [HarmonyPostfix]
    [HarmonyPatch(typeof(Tornado), "Spawn")]
    private static void Spawn_Postfix(Tornado __instance) => Send(__instance, true);

    [HarmonyPrefix]
    [HarmonyPatch(typeof(Tornado), "Spawn")]
    private static bool Spawn_Prefix() => SteamNetworkManager.Mode != SteamNetworkMode.Client;

    [HarmonyPostfix]
    [HarmonyPatch(typeof(Tornado), "Update")]
    private static void Update_Postfix(Tornado __instance)
    {
        // Update has an inlined copy of Spawn for when the lifetime runs out. Watching startTime
        // catches those respawns too.
        Send(__instance, false);
    }

    private static void Send(Tornado tornado, bool force)
    {
        if (SteamNetworkManager.Mode != SteamNetworkMode.Server || !tornado || !tornado.rb
            || tornado.rb.isKinematic || EnemyMessageStamp.SessionId == 0 || EnemyMessageStamp.RoundId <= 0) return;
        if (!Hosts.TryGetValue(tornado.Pointer, out var host))
        {
            host = new HostState { Id = ++_nextId, Tornado = tornado };
            Hosts[tornado.Pointer] = host;
        }
        float now = MyTime.time;
        force |= host.StartTime != tornado.startTime;
        if (!force && now < host.NextSend) return;
        host.StartTime = tornado.startTime;
        host.NextSend = now + 0.1f;
        SteamNetworkServer.Instance?.BroadcastMessage(new TornadoStateMessage
        {
            SessionId = EnemyMessageStamp.SessionId, RoundId = EnemyMessageStamp.RoundId,
            Id = host.Id, Sequence = ++host.Sequence, Alive = true,
            Position = tornado.rb.position, Velocity = tornado.rb.velocity,
            Scale = tornado.defaultScale, ScaleMultiplier = tornado.scaleMultiplier,
            Age = Mathf.Max(0f, now - tornado.startTime), Remaining = Mathf.Max(0f, tornado.stopTime - now),
            FadeTime = tornado.fadeTime, Force = tornado.force
        });
    }

    // Tornado has no OnDestroy. Checking this short list twice a second is cheaper than patching
    // Object.Destroy.
    internal static void Tick()
    {
        if (SteamNetworkManager.Mode == SteamNetworkMode.Client && Replicas.Count > 0
            && Time.unscaledTime >= _nextLiftReport)
        {
            _nextLiftReport = Time.unscaledTime + 5f;
            // Keep the closest one over the whole interval. The last one checked is usually far
            // away.
            ModLogger.Diag($"[TornadoSync] Client lift: replicas={Replicas.Count}, fixedChecks={_fixedChecks}, overlapChecks={_queryChecks}, liftSteps={_liftSteps}, lastCheck={_liftStatus}, nearestId={_nearestId}, nearestStatus={_nearestStatus}, nearestAxisDistance={_lastDistance:F1}, radius={_nearestRadius:F1}, tornado={_nearestPosition}, bodyCenter={_nearestBodyPosition}, playerRb={_nearestRbPosition}, force={_lastForce}, mass={_lastMass}, paused={MyTime.paused}, fixedDeltaTime={MyTime.fixedDeltaTime}.");
            _fixedChecks = _liftSteps = _queryChecks = 0;
            _lastDistance = float.PositiveInfinity;
            _nearestId = 0;
            _nearestStatus = "no query";
            _lastForce = _lastMass = _nearestRadius = 0f;
            _nearestPosition = _nearestBodyPosition = _nearestRbPosition = default;
        }
        if (SteamNetworkManager.Mode != SteamNetworkMode.Server || Time.unscaledTime < _nextCleanup) return;
        _nextCleanup = Time.unscaledTime + 0.5f;
        foreach (var pair in Hosts)
        {
            var host = pair.Value;
            if (host.Tornado) continue;
            SteamNetworkServer.Instance?.BroadcastMessage(new TornadoStateMessage
            {
                SessionId = EnemyMessageStamp.SessionId, RoundId = EnemyMessageStamp.RoundId,
                Id = host.Id, Sequence = ++host.Sequence, Alive = false
            });
            Removed.Add(pair.Key);
        }
        foreach (var pointer in Removed) Hosts.Remove(pointer);
        Removed.Clear();
    }

    [NetworkMessageHandler(MessageType.TornadoState)]
    private static void Receive(SteamNetworkMessage message)
    {
        if (SteamNetworkManager.Mode != SteamNetworkMode.Client) return;
        var msg = message.Deserialize<TornadoStateMessage>();
        if (!EnemyMessageStamp.IsCurrent(msg.SessionId, msg.RoundId) || msg.Id == 0 || msg.Sequence == 0
            || Sequences.TryGetValue(msg.Id, out uint last) && msg.Sequence <= last) return;
        if (msg.Alive && (!ExploderSyncPatches.Finite(msg.Position) || !ExploderSyncPatches.Finite(msg.Velocity)
            || !ExploderSyncPatches.Finite(msg.Scale) || !float.IsFinite(msg.Age) || msg.Age < 0f
            || !float.IsFinite(msg.Remaining) || msg.Remaining < 0f || !float.IsFinite(msg.FadeTime) || msg.FadeTime < 0f
            || !float.IsFinite(msg.ScaleMultiplier) || msg.ScaleMultiplier <= 0f
            || !float.IsFinite(msg.Force) || msg.Force < 0f)) return;
        Sequences[msg.Id] = msg.Sequence;
        if (!msg.Alive)
        {
            if (Replicas.Remove(msg.Id, out var removed) && removed.Tornado)
            {
                ByInstance.Remove(removed.Tornado.Pointer);
                UnityEngine.Object.Destroy(removed.Tornado.gameObject);
            }
            return;
        }
        if (!Replicas.TryGetValue(msg.Id, out var replica) || !replica.Tornado)
        {
            var prefab = EffectManager.Instance?.tornado;
            if (!prefab)
            {
                ModLogger.Warning($"[TornadoSync] Cannot create host tornado {msg.Id}: prefab unavailable; round={msg.RoundId}.");
                return;
            }
            var go = UnityEngine.Object.Instantiate(prefab, msg.Position, Quaternion.identity);
            var tornado = go.GetComponent<Tornado>();
            if (!tornado || !tornado.rb)
            {
                UnityEngine.Object.Destroy(go);
                ModLogger.Warning($"[TornadoSync] Host tornado {msg.Id} prefab lacks Tornado/Rigidbody.");
                return;
            }
            tornado.rb.isKinematic = true;
            replica = new Replica { Tornado = tornado, Transform = go.transform,
                Volume = tornado.audio ? tornado.audio.volume : 0f };
            Replicas[msg.Id] = replica;
            ByInstance[tornado.Pointer] = replica;
            if (tornado.audio) tornado.audio.Play();
            ModLogger.Msg($"[TornadoSync] Created host tornado {msg.Id}; position={msg.Position}, scale={msg.ScaleMultiplier}.");
        }
        // A respawn is a teleport, don't slide across the map.
        if (replica.State == null || (msg.Position - replica.Transform.position).sqrMagnitude > 400f)
            replica.Transform.position = msg.Position;
        replica.State = msg;
        replica.ReceivedAt = MyTime.time;
        replica.Tornado.scaleMultiplier = msg.ScaleMultiplier;
        replica.Tornado.force = msg.Force;
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(Tornado), "Update")]
    private static bool Update_Prefix(Tornado __instance)
    {
        if (SteamNetworkManager.Mode != SteamNetworkMode.Client) return true;
        if (!ByInstance.TryGetValue(__instance.Pointer, out var replica)) return false;
        var state = replica.State;
        float elapsed = Mathf.Max(0f, MyTime.time - replica.ReceivedAt);
        // Don't extrapolate too far during a stall. A new state arrives at 10 Hz.
        Vector3 target = state.Position + state.Velocity * Mathf.Min(elapsed, 0.2f);
        replica.Transform.position = Vector3.Lerp(replica.Transform.position, target, 1f - Mathf.Exp(-20f * MyTime.deltaTime));
        float fade = state.FadeTime > 0f
            ? Mathf.Clamp01(Mathf.Min((state.Age + elapsed) / state.FadeTime, (state.Remaining - elapsed) / state.FadeTime))
            : state.Remaining > elapsed ? 1f : 0f;
        replica.Transform.localScale = state.Scale * fade;
        if (__instance.audio) __instance.audio.volume = replica.Volume * fade;
        return false; // clients never pick directions, sizes or respawn positions
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(Tornado), "FixedUpdate")]
    private static bool FixedUpdate_Prefix(Tornado __instance)
    {
        if (SteamNetworkManager.Mode != SteamNetworkMode.Client) return true;
        _fixedChecks++;
        _liftStatus = "paused";
        if (MyTime.paused || MyTime.fixedDeltaTime <= 0f) return false;
        _liftStatus = "unregistered tornado";
        if (!ByInstance.TryGetValue(__instance.Pointer, out var replica)) return false;
        _liftStatus = "expired state";
        if (replica.State.Remaining <= MyTime.time - replica.ReceivedAt) return false;
        var player = MyPlayer.Instance;
        var movement = player ? player.playerMovement : null;
        var rb = movement ? movement.rb : null;
        _liftStatus = "player body unavailable";
        if (!rb) return false;
        _liftStatus = "player body kinematic";
        if (rb.isKinematic) return false;
        // Use the body's own collider and read it every time, since setup and revive can change it.
        var body = movement.playerCollider;
        _liftStatus = "player collider unavailable";
        if (!body || !body.enabled || !body.gameObject.activeInHierarchy) return false;
        // Check the local capsule directly. Scene overlap queries sometimes miss it on clients,
        // even with the player in the middle of the tornado. It also keeps remote avatars from
        // lifting us.
        Vector3 pos = replica.Transform.position;
        var bodyTransform = body.transform;
        Vector3 bodyCenter = bodyTransform.TransformPoint(body.center);
        Vector3 scale = bodyTransform.lossyScale;
        scale = new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
        int direction = body.direction;
        Vector3 axis = direction == 0 ? bodyTransform.right : direction == 1 ? bodyTransform.up : bodyTransform.forward;
        float axisScale = direction == 0 ? scale.x : direction == 1 ? scale.y : scale.z;
        float radiusScale = direction == 0 ? Mathf.Max(scale.y, scale.z)
            : direction == 1 ? Mathf.Max(scale.x, scale.z) : Mathf.Max(scale.x, scale.y);
        float bodyRadius = body.radius * radiusScale;
        float halfAxis = Mathf.Max(0f, body.height * axisScale * 0.5f - bodyRadius);
        Vector3 bodyStart = bodyCenter - axis * halfAxis;
        Vector3 bodyEnd = bodyCenter + axis * halfAxis;
        float radius = replica.State.ScaleMultiplier * 4f;
        Vector3 axisPoint = new Vector3(pos.x, Mathf.Clamp(bodyCenter.y, pos.y, pos.y + 10f), pos.z);
        float axisDistance = Vector3.Distance(axisPoint, bodyCenter);
        _queryChecks++;
        bool touching = TornadoLiftGeometry.Overlaps(ToNumerics(pos), ToNumerics(pos + Vector3.up * 10f), radius,
            ToNumerics(bodyStart), ToNumerics(bodyEnd), bodyRadius);
        _liftStatus = touching ? "applying lift" : "outside capsule";
        if (axisDistance < _lastDistance)
        {
            _lastDistance = axisDistance;
            _nearestId = replica.State.Id;
            _nearestStatus = _liftStatus;
            _nearestRadius = replica.State.ScaleMultiplier * 4f;
            _nearestPosition = pos;
            _nearestBodyPosition = bodyCenter;
            _nearestRbPosition = rb.position;
            _lastForce = replica.State.Force;
            _lastMass = rb.mass;
        }
        if (touching)
        {
            rb.AddForce(Vector3.up * replica.State.Force * rb.mass, ForceMode.Acceleration);
            movement.TouchingTornado();
            _liftSteps++;
        }
        return false;
    }

    private static System.Numerics.Vector3 ToNumerics(Vector3 value) => new(value.x, value.y, value.z);

    internal static void ClearState()
    {
        Hosts.Clear();
        ByInstance.Clear();
        foreach (var replica in Replicas.Values)
            if (replica.Tornado) UnityEngine.Object.Destroy(replica.Tornado.gameObject);
        Replicas.Clear(); Sequences.Clear();
        _nextId = 0;
        _nextCleanup = 0f; Removed.Clear();
        _nextLiftReport = 0f;
        _fixedChecks = _liftSteps = _queryChecks = 0;
        _lastDistance = float.PositiveInfinity;
        _lastForce = _lastMass = _nearestRadius = 0f;
        _nearestId = 0;
        _nearestStatus = "no query";
        _nearestPosition = _nearestBodyPosition = _nearestRbPosition = default;
        _liftStatus = "waiting for FixedUpdate";
    }
}

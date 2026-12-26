using System;
using Assets.Scripts.Actors.Enemies;
using Assets.Scripts.Actors.Player;
using HarmonyLib;
using Megabonk.BonkWithFriends.Managers.Enemies;
using Megabonk.BonkWithFriends.Networking.Messages;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using Megabonk.BonkWithFriends.Networking.Steam;
using UnityEngine;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Items;

[HarmonyPatch]
internal static class ExploderSyncPatches
{
    private static ulong _sequence, _receivedSequence;

    [HarmonyPrefix]
    [HarmonyPatch(typeof(EffectManager), nameof(EffectManager.ExploderEnemy))]
    private static bool Exploder_Prefix(EffectManager __instance, Enemy __0)
    {
        if (SteamNetworkManager.Mode == SteamNetworkMode.Client) return false;
        // Several physics steps can run before DiedNextFrame, so don't start the same explosion
        // twice. StartCoroutine adds this right away.
        return SteamNetworkManager.Mode != SteamNetworkMode.Server || !__0
            || __instance.currentlyExplodingEnemy == null
            || !__instance.currentlyExplodingEnemy.Contains(__0);
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(EffectManager), nameof(EffectManager.ExploderEnemy))]
    private static void Exploder_Postfix(Enemy __0, bool __runOriginal)
    {
        if (!__runOriginal || SteamNetworkManager.Mode != SteamNetworkMode.Server || !__0) return;
        Publish(false, __0.GetFeetPosition(), 8f, 0f, 0f);
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(CombatExplosion), "Start")]
    private static void Explosion_Postfix(CombatExplosion __instance)
    {
        if (SteamNetworkManager.Mode != SteamNetworkMode.Server || !__instance) return;
        var prefab = EffectManager.Instance?.americanExplosionEffect;
        // Only the exploder prefab. Weapon and item explosions are synced by their owner. Read this
        // after the host's coroutine is done winding up, since a time freeze can make it longer.
        if (!prefab || !string.Equals(__instance.gameObject.name, prefab.name + "(Clone)", StringComparison.Ordinal)) return;
        Publish(true, __instance.transform.position, __instance.radius, __instance.playerDamage, __instance.playerKnockback);
    }

    private static void Publish(bool blast, Vector3 position, float radius, float damage, float knockback)
    {
        if (EnemyMessageStamp.SessionId == 0 || EnemyMessageStamp.RoundId <= 0) return;
        SteamNetworkServer.Instance?.BroadcastMessage(new EnemyExplosionMessage
        {
            SessionId = EnemyMessageStamp.SessionId, RoundId = EnemyMessageStamp.RoundId,
            Sequence = ++_sequence, Blast = blast, Position = position,
            Radius = radius, Damage = damage, Knockback = knockback
        });
    }

    [NetworkMessageHandler(MessageType.EnemyExplosion)]
    private static void Receive(SteamNetworkMessage message)
    {
        if (SteamNetworkManager.Mode != SteamNetworkMode.Client) return;
        var msg = message.Deserialize<EnemyExplosionMessage>();
        if (!EnemyMessageStamp.IsCurrent(msg.SessionId, msg.RoundId)
            || msg.Sequence == 0 || msg.Sequence <= _receivedSequence || !Finite(msg.Position)
            || !float.IsFinite(msg.Radius) || msg.Radius <= 0f
            || !float.IsFinite(msg.Damage) || msg.Damage < 0f
            || !float.IsFinite(msg.Knockback) || msg.Knockback < 0f) return;
        _receivedSequence = msg.Sequence;
        var effects = EffectManager.Instance;
        if (!effects)
        {
            ModLogger.Warning($"[ExploderSync] Cannot replay host {(msg.Blast ? "blast" : "warning")}: EffectManager unavailable; round={msg.RoundId}.");
            return;
        }
        if (!msg.Blast)
        {
            if (effects.americanExplosionEffectStart)
                UnityEngine.Object.Instantiate(effects.americanExplosionEffectStart, msg.Position, Quaternion.identity);
            effects.WarningSphere(msg.Position, msg.Radius, 0.75f, null);
            return;
        }
        if (!effects.americanExplosionEffect) return;
        var instance = UnityEngine.Object.Instantiate(effects.americanExplosionEffect, msg.Position, Quaternion.identity);
        var explosion = instance.GetComponent<CombatExplosion>();
        if (!explosion)
        {
            ModLogger.Warning("[ExploderSync] Host blast prefab has no CombatExplosion; local damage replay unavailable.");
            return;
        }
        explosion.radius = msg.Radius;
        explosion.playerDamage = msg.Damage;
        explosion.playerKnockback = msg.Knockback;
        explosion.enemyKnockback = 0f; // the host moves enemies

        // Start checks for any player and then damages MyPlayer. Remote avatars have colliders too,
        // so check for our own body first.
        var player = MyPlayer.Instance;
        var movement = player ? player.playerMovement : null;
        var rb = movement ? movement.rb : null;
        var collider = rb ? rb.GetComponentInChildren<Collider>() : null;
        Vector3 closest = collider ? collider.ClosestPoint(msg.Position) : rb ? rb.worldCenterOfMass : Vector3.positiveInfinity;
        if ((closest - msg.Position).sqrMagnitude > msg.Radius * msg.Radius)
            explosion.playerDamage = explosion.playerKnockback = 0f;
        ModLogger.Msg($"[ExploderSync] Replayed host blast {msg.Sequence}; position={msg.Position}, radius={msg.Radius}, damage={explosion.playerDamage}.");
    }

    internal static bool Finite(Vector3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);
    internal static void ClearState() { _sequence = _receivedSequence = 0; }
}

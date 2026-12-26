using Megabonk.BonkWithFriends.Steam;
using System.Collections.Generic;

using HarmonyLib;

using Assets.Scripts.Actors.Player;
using Assets.Scripts.Inventory__Items__Pickups;
using Assets.Scripts.Managers;
using Megabonk.BonkWithFriends.Managers.Player;
using Megabonk.BonkWithFriends.Managers.Revive;
using Megabonk.BonkWithFriends.Networking.Messages.Client;
using Megabonk.BonkWithFriends.Networking.Steam;
using Steamworks;
using UnityEngine;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Player
{
    [HarmonyPatch(typeof(PlayerHealth))]
    public static class PlayerHealthPatches
    {
        // Behaviours that were enabled when the player died, saved before any death logic runs.
        // Revive only turns these back on. Turning everything on would show things that are off by
        // design, like the white backdrop of the feet health bar.
        private static readonly List<MonoBehaviour> _enabledAtDeath = new();
        private static bool _hasDeathSnapshot;

        // Only die once. While teammates live _isGameOver stays false, so PlayerHealth.Tick would
        // call PlayerDied again every checkDeadInterval. Cleared on revive. Skips the original if
        // already dead (multiplayer only), and saves the enabled behaviours for the revive.
        [HarmonyPrefix]
        [HarmonyPatch(nameof(PlayerHealth.PlayerDied))]
        public static bool PlayerDied_Prefix()
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return true;

            if (Managers.MatchContext.Current?.LocalPlayer.LocalPlayerState.IsDead == true)
                return false;

            CaptureEnabledBehaviours();
            DeathPPPatches.CaptureBeforeDeath();

            // PlayerDied zeroes hp, shield and overheal, then invokes A_Died (IDA). Hide that list
            // for this call while teammates can still revive us.
            DeathSequenceOverride.BeginSuppressedCall();
            return true;
        }

        // Gives the A_Died subscribers back even if vanilla threw. Otherwise the death event would
        // stay empty.
        [HarmonyFinalizer]
        [HarmonyPatch(nameof(PlayerHealth.PlayerDied))]
        public static void PlayerDied_Finalizer()
        {
            DeathSequenceOverride.EndSuppressedCall();
        }

        private static void CaptureEnabledBehaviours()
        {
            _enabledAtDeath.Clear();
            _hasDeathSnapshot = false;

            var localPlayer = GameManager.Instance?.player;
            if (localPlayer == null)
                return;

            foreach (var b in localPlayer.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (b != null && b.enabled)
                    _enabledAtDeath.Add(b);
            }

            _hasDeathSnapshot = true;
        }

        internal static void RestoreBehavioursDisabledByDeath()
        {
            if (!_hasDeathSnapshot)
                return;

            int restored = 0;
            foreach (var b in _enabledAtDeath)
            {
                if (b == null || b.enabled) continue;
                try { b.enabled = true; restored++; } catch { }
            }

            ClearDeathSnapshot();

            if (restored > 0)
                ModLogger.Msg($"[PlayerHealthPatches] Re-enabled {restored} behaviour(s) the death flow disabled");
        }

        internal static void ClearDeathSnapshot()
        {
            _enabledAtDeath.Clear();
            _hasDeathSnapshot = false;
        }

        // Stop fighting as soon as health hits zero, even before IsDead is set. Solo stays vanilla.
        internal static bool IsLocalPlayerDeadForCombat()
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return false;

            if (Managers.MatchContext.Current?.LocalPlayer?.LocalPlayerState.IsDead == true)
                return true;

            var health = GameManager.Instance?.player?.inventory?.playerHealth;
            return health != null && health.hp <= 0f;
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(PlayerHealth.PlayerDied))]
        public static void PlayerDied_Postfix(PlayerHealth __instance, bool __runOriginal)
        {
            // Give the subscribers back first. TryEndGameIfAllPlayersDead below can end the run,
            // and that invokes them.
            DeathSequenceOverride.EndSuppressedCall();

            // Postfixes run even when the prefix skipped the original. Don't broadcast the same
            // death twice.
            if (!__runOriginal)
                return;

            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return;

            DeathSequenceOverride.EnterSpectatorForLocalDeath();

            var localPlayer = GameManager.Instance?.player;
            if (localPlayer == null)
            {
                ModLogger.Error(
                    "[PlayerHealthPatches] Local player not found in PlayerDied!");
                return;
            }

            var steamId = LocalSteamIdentity.UserId;
            var playerName = SteamFriends.GetPersonaName();
            var deathPosition = FindCorpseRestPosition(localPlayer);

            ModLogger.Msg(
                $"[PlayerHealthPatches] Local player died at {localPlayer.transform.position}, corpse rests at {deathPosition}");

            Managers.MatchContext.Current?.LocalPlayer.UpdatePlayerDeath(true);

            // Vanilla's game over didn't run, so turn off input and movement here. Weapons and
            // auras have their own death checks.
            DisableDeadPlayerControl(localPlayer);
            MoveCorpse(localPlayer, deathPosition);

            if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
            {
                SteamNetworkClient.Instance?.SendMessage(new PlayerDiedMessage
                {
                    SteamUserId = steamId.m_SteamID,
                    DeathPosition = deathPosition,
                    PlayerName = playerName
                });

                ModLogger.Msg(
                    "[PlayerHealthPatches] Sent death message to host");
            }
            else if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                // The host decides if the run is over. If everyone else is already dead, end it
                // instead of spawning a revive shrine nobody can use.
                if (HarmonyPatches.Game.GameStatePatches.TryEndGameIfAllPlayersDead())
                    return;

                Managers.MatchContext.Current?.ReviveShrines.OnPlayerDied(steamId.m_SteamID, playerName, deathPosition);
                // Send enemies after someone else. UpdatePlayerDeath already set IsDead, so we
                // won't be picked.
                Managers.MatchContext.Current?.EnemyRetarget.RetargetAwayFrom(steamId.m_SteamID);
            }
        }

        // Fallback height above the feet, same as the remote avatar's offset.
        private const float DefaultPivotHeight = 1.92f;

        // A corpse stuck in the air can't be revived. Drop it to the ground, or to the last
        // grounded spot if there's only a pit below.
        private static Vector3 FindCorpseRestPosition(MyPlayer player)
        {
            var position = player.transform.position;
            try
            {
                var movement = player.playerMovement;
                var lastGrounded = movement != null ? movement.lastGroundedPosition : Vector3.zero;
                bool hasLastGrounded = lastGrounded != Vector3.zero;

                float pivotHeight = DefaultPivotHeight;
                if (hasLastGrounded && ReviveShrineManager.TryFindGround(lastGrounded, 5f, out var groundBelowLast))
                    pivotHeight = lastGrounded.y - groundBelowLast.y;

                if (ReviveShrineManager.TryFindGround(position, ReviveShrineManager.GroundSearchDistance, out var ground))
                    return ground + Vector3.up * pivotHeight;

                if (hasLastGrounded)
                    return lastGrounded;
            }
            catch (System.Exception ex)
            {
                ModLogger.Warning("[PlayerHealthPatches] Could not find a resting spot for the corpse.", ex);
            }
            return position;
        }

        private static void MoveCorpse(MyPlayer player, Vector3 position)
        {
            try
            {
                var rb = player.playerMovement != null ? player.playerMovement.rb : null;
                if (rb != null)
                    rb.position = position;
                player.transform.position = position;
            }
            catch (System.Exception ex)
            {
                ModLogger.Warning("[PlayerHealthPatches] Could not move the corpse to the ground.", ex);
            }
        }

        private static void DisableDeadPlayerControl(MyPlayer localPlayer)
        {
            try
            {
                if (localPlayer.playerInput != null)
                    localPlayer.playerInput.enabled = false;

                if (localPlayer.playerConstantAttacks != null)
                    localPlayer.playerConstantAttacks.enabled = false;

                // Without input the body still slides around from leftover velocity and enemy
                // pushes. Freeze sets PlayerMovement.frozen and rb.isKinematic (IDA) but doesn't
                // check rb for null, so check first. Zero the velocity too, or it drifts again
                // after the revive.
                var movement = localPlayer.playerMovement;
                var rb = movement != null ? movement.rb : null;
                if (rb != null)
                {
                    if (!rb.isKinematic)
                    {
                        rb.velocity = Vector3.zero;
                        rb.angularVelocity = Vector3.zero;
                    }
                    movement.Freeze(true);
                }

                // GetComponentInChildren<AuraAttacks> throws a VerificationException under IL2CPP.
                // AuraSyncPatches stops the auras instead.
                ModLogger.Msg("[PlayerHealthPatches] Froze dead player; disabled input and constant attacks");
            }
            catch (System.Exception ex)
            {
                ModLogger.Error($"[PlayerHealthPatches] Failed to disable dead player control: {ex}");
            }
        }

        // Normally we only check for game over when someone dies. If a death is missed (say it
        // arrived before the avatar existed) the run would hang, so also check every couple of
        // seconds.
        private static float _nextTerminalCheckTime;

        [HarmonyPostfix]
        [HarmonyPatch(nameof(PlayerHealth.Tick))]
        public static void Tick_Postfix()
        {
            if (SteamNetworkManager.Mode != SteamNetworkMode.Server)
                return;

            if (UnityEngine.Time.unscaledTime < _nextTerminalCheckTime)
                return;

            _nextTerminalCheckTime = UnityEngine.Time.unscaledTime + 2f;
            HarmonyPatches.Game.GameStatePatches.TryEndGameIfAllPlayersDead();
        }
    }
}

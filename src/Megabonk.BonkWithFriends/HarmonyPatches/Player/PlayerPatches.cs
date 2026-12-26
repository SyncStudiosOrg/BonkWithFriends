using System;
using System.Collections;
using System.Linq;
using HarmonyLib;

using Assets.Scripts.Actors.Player;
using Inventory__Items__Pickups.Xp_and_Levels;
using Megabonk.BonkWithFriends.Managers.Player;
using Megabonk.BonkWithFriends.Networking.Messages.Client;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Networking.Steam;
using Steamworks;
using UnityEngine;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Player
{
    [HarmonyPatch]
    public static class PlayerPatches
    {
        // Returns the remote player's feet while a RemotePlayerContext is active.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(MyPlayer), nameof(MyPlayer.GetFeetPosition))]
        public static bool GetFeetPosition_Prefix(ref Vector3 __result)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None) return true;

            if (RemotePlayerContext.TryGetCurrent(out ulong steamId)
                && TryGetRemotePlayerPosition(steamId, out __result))
            {
                return false;
            }

            return true;
        }

        private static bool TryGetRemotePlayerPosition(ulong steamId, out Vector3 position)
        {
            position = default;

            var remotePlayer = Managers.MatchContext.Current?.RemotePlayers.GetPlayer(new CSteamID(steamId));
            if (remotePlayer != null)
            {
                position = remotePlayer.transform.position;
                return true;
            }

            return false;
        }

        #region XP & Level Synchronization

        // Everyone sends their XP gain and their new total. Others add the gain, so pickups at the
        // same moment all count, then raise their total if they're still behind. leftOverXp stays
        // local. See PlayerSystem.HandleXpGained.

        private const float XpBatchWindowSeconds = 0.1f;

        private static bool _isAddingXpFromNetwork = false;
        private static long _pendingXpGain;
        private static bool _xpFlushScheduled;
        private static uint _xpBatchGeneration;

        private static PlayerXp LocalPlayerXp =>
            Managers.MatchContext.Current?.LocalPlayer?._myPlayer?.inventory?.playerXp;

        internal static void SetAddingXpFromNetwork(bool value) => _isAddingXpFromNetwork = value;

        internal static void ResetXpSyncBatch()
        {
            _pendingXpGain = 0;
            _xpFlushScheduled = false;
            _xpBatchGeneration++;
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(PlayerXp), nameof(PlayerXp.AddXp))]
        public static void PlayerXp_AddXp_Prefix(PlayerXp __instance, out int __state)
        {
            __state = __instance.xp;
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(PlayerXp), nameof(PlayerXp.AddXp))]
        public static void PlayerXp_AddXp_Postfix(PlayerXp __instance, int __state)
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None) return;

            if (_isAddingXpFromNetwork) return;

            if (__instance == null || __instance != LocalPlayerXp) return;

            // The host can turn sharing off at any time. Clients don't know the setting, so they
            // always report and the host decides.
            if (SteamNetworkManager.Mode == SteamNetworkMode.Server && Preferences.LevelSync?.Value != true)
                return;

            // AddXp adds floor(amount * multiplier) plus any leftover fraction.
            int gain = __instance.xp - __state;
            if (gain <= 0)
                return;

            ScheduleGainBroadcast(gain);
        }

        private static void ScheduleGainBroadcast(int gain)
        {
            _pendingXpGain += gain;

            if (_xpFlushScheduled)
                return;

            _xpFlushScheduled = true;
            CoroutineRunner.Start(FlushXpBatchAfterDelay(_xpBatchGeneration));
        }

        private static IEnumerator FlushXpBatchAfterDelay(uint generation)
        {
            yield return new WaitForSecondsRealtime(XpBatchWindowSeconds);

            if (generation != _xpBatchGeneration)
                yield break;

            _xpFlushScheduled = false;

            long gain = _pendingXpGain;
            _pendingXpGain = 0;
            if (gain <= 0)
                yield break;

            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                yield break;

            var playerXp = LocalPlayerXp;
            if (playerXp == null)
                yield break;

            var message = new XpGainedMessage { Gain = (int)Math.Min(gain, int.MaxValue), Xp = playerXp.xp };

            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
            {
                // The setting may have changed while we waited.
                if (Preferences.LevelSync?.Value != true)
                    yield break;

                SteamNetworkServer.Instance?.BroadcastMessage(message);
                if (ModLogger.IsVerboseEnabled)
                    ModLogger.Msg($"[XpSync] Host broadcasting XP gain {message.Gain}, total {message.Xp}");
            }
            else if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
            {
                SteamNetworkClient.Instance?.SendMessage(message);
                if (ModLogger.IsVerboseEnabled)
                    ModLogger.Msg($"[XpSync] Client sending XP gain {message.Gain}, total {message.Xp}");
            }
        }

        #endregion
    }
}

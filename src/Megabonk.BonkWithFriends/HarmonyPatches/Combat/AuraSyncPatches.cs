using Megabonk.BonkWithFriends.Steam;
using System;
using System.Collections.Generic;
using Assets.Scripts.Actors.Player;
using Assets.Scripts.Game.Combat.ConstantAttacks;
using Assets.Scripts.Inventory__Items__Pickups.Weapons;
using Assets.Scripts.Managers;
using HarmonyLib;
using Megabonk.BonkWithFriends.Managers.Combat;
using Megabonk.BonkWithFriends.Managers.Player;
using Megabonk.BonkWithFriends.MonoBehaviours.Player;
using Megabonk.BonkWithFriends.HarmonyPatches.Player;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Networking.Steam;
using Steamworks;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Combat
{
    [HarmonyPatch]
    public static class AuraSyncPatches
    {
        // AddWeapon fires the global aura callback before its postfix runs, so remember which
        // inventory is being changed. Covers starting weapons, built before MyPlayer.inventory or
        // the remote avatar is set.
        private sealed class WeaponAddedScope
        {
            internal WeaponInventory Inventory;
            internal ulong OwnerId;
            internal WeaponAddedScope Previous;
        }

        private static WeaponAddedScope _weaponAddedScope;

        private static bool ContainsWeapon(WeaponInventory inventory, WeaponBase weapon)
        {
            var data = weapon?.weaponData;
            var weapons = inventory?.weapons;
            return data != null && weapons != null && weapons.ContainsKey(data.eWeapon)
                && weapons[data.eWeapon]?.Pointer == weapon.Pointer;
        }

        private static bool TryResolveWeaponOwner(WeaponBase weapon, out ulong ownerId)
        {
            ownerId = 0;
            if (weapon == null) return false;
            // Visual ticks use the cached owner. The native inventory lookup is only for pickups
            // and unregistered local weapons.
            if (_weaponAddedScope == null && WeaponOwnerRegistry.TryGetWeaponOwner(weapon, out ownerId))
                return ownerId != 0;

            // Being in the local inventory beats a remote context or an earlier wrong stamp.
            // Compare pointers, since two players can hold the same weapon type.
            var localInventory = Managers.MatchContext.Current?.LocalPlayer?
                .GetPlayerInventory()?.weaponInventory;
            if (ContainsWeapon(localInventory, weapon))
                ownerId = LocalSteamIdentity.UserId.m_SteamID;
            else if (_weaponAddedScope != null && ContainsWeapon(_weaponAddedScope.Inventory, weapon))
                ownerId = _weaponAddedScope.OwnerId;
            else
                return WeaponOwnerRegistry.TryGetWeaponOwner(weapon, out ownerId) && ownerId != 0;

            WeaponOwnerRegistry.RegisterWeapon(weapon, ownerId);
            return ownerId != 0;
        }

        private static bool TryGetRemoteOwner(WeaponBase weaponBase, out ulong ownerId)
            => TryResolveWeaponOwner(weaponBase, out ownerId)
                && ownerId != LocalSteamIdentity.UserId.m_SteamID;

        [HarmonyPrefix]
        [HarmonyPatch(typeof(WeaponInventory), nameof(WeaponInventory.AddWeapon))]
        private static void AddWeapon_Prefix(WeaponInventory __instance, out WeaponAddedScope __state)
        {
            __state = null;
            if (SteamNetworkLobbyManager.State != SteamNetworkLobbyState.Joined) return;

            ulong ownerId = LocalSteamIdentity.UserId.m_SteamID;
            var localInventory = Managers.MatchContext.Current?.LocalPlayer?
                .GetPlayerInventory()?.weaponInventory;
            if (localInventory == null || __instance.Pointer != localInventory.Pointer)
                RemotePlayerContext.TryGetCurrent(out ownerId);
            if (ownerId == 0)
                ownerId = LocalSteamIdentity.UserId.m_SteamID;

            __state = new WeaponAddedScope
            {
                Inventory = __instance,
                OwnerId = ownerId,
                Previous = _weaponAddedScope
            };
            _weaponAddedScope = __state;
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(WeaponInventory), nameof(WeaponInventory.AddWeapon))]
        private static void AddWeapon_Postfix(WeaponInventory __instance, WeaponData weaponData,
            ref WeaponAddedScope __state)
        {
            try
            {
                if (__state == null || weaponData == null) return;
                var weapons = __instance.weapons;
                if (weapons == null || !weapons.ContainsKey(weaponData.eWeapon)) return;

                WeaponOwnerRegistry.RegisterWeapon(weapons[weaponData.eWeapon], __state.OwnerId);
                if (__state.OwnerId == LocalSteamIdentity.UserId.m_SteamID)
                    BroadcastLocalWeaponAdded(__instance, weaponData);
            }
            catch (Exception ex)
            {
                ModLogger.Warning("[AuraSync] Failed to register inventory weapon ownership.", ex);
            }
            finally
            {
                EndWeaponAddedScope(ref __state);
            }
        }

        [HarmonyFinalizer]
        [HarmonyPatch(typeof(WeaponInventory), nameof(WeaponInventory.AddWeapon))]
        private static Exception AddWeapon_Finalizer(Exception __exception, ref WeaponAddedScope __state)
        {
            EndWeaponAddedScope(ref __state);
            return __exception;
        }

        private static void EndWeaponAddedScope(ref WeaponAddedScope state)
        {
            if (state == null) return;
            if (ReferenceEquals(_weaponAddedScope, state))
                _weaponAddedScope = state.Previous;
            state = null;
        }

        private static void BroadcastLocalWeaponAdded(WeaponInventory instance, WeaponData weaponData)
        {
            try
            {
                // Only the local player's live inventory publishes pickups. MyPlayer.inventory
                // isn't set yet while StartPlayer builds it, so starting weapons fail this check on
                // purpose. Each peer's avatar build adds those.
                var localWeaponInv = Managers.MatchContext.Current?.LocalPlayer
                    .GetPlayerInventory()?.weaponInventory;
                if (localWeaponInv == null || instance.Pointer != localWeaponInv.Pointer) return;

                _localAuraScales.TryGetValue((int)weaponData.eWeapon, out float scale);
                BroadcastWeaponAdded((int)weaponData.eWeapon, scale);
            }
            catch (Exception ex)
            {
                ModLogger.Warning($"[AuraSync] Failed to broadcast WeaponAdded.", ex);
            }
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(AuraAttacks), nameof(AuraAttacks.OnWeaponAdded))]
        private static bool OnWeaponAdded_Prefix(AuraAttacks __instance, WeaponBase weaponBase)
        {
            if (SteamNetworkLobbyManager.State != SteamNetworkLobbyState.Joined) return true;
            if (weaponBase == null) return true;
            if (!TryGetRemoteOwner(weaponBase, out ulong ownerId))
            {
                // A_WeaponAdded is global. A controller on a remote avatar must ignore our own
                // pickups.
                var receiver = __instance ? __instance.GetComponentInParent<NetworkedPlayer>() : null;
                return !receiver || receiver.IsLocalPlayer;
            }

            try
            {
                if (weaponBase.weaponData?.isAura == true)
                {
                    // Starting weapons fire this while PlayerInventory is being built, before
                    // RemoteCombatState exists. Remember the aura and attach it when the avatar is
                    // ready.
                    if (RegisterRemoteAura(ownerId, (int)weaponBase.weaponData.eWeapon))
                        ModLogger.Diag($"[AuraSync] Registered remote aura from inventory callback; weapon={weaponBase.weaponData.eWeapon}, owner={ownerId}, role={SteamNetworkManager.Mode}.");
                    AttachVisualAura(weaponBase.weaponData, ownerId);
                }
            }
            catch (Exception ex)
            {
                ModLogger.Warning($"[AuraSync] Failed to attach remote aura visual.", ex);
            }

            return false;
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(AuraAttacks), nameof(AuraAttacks.Update))]
        private static bool AuraAttacks_Update_Prefix(AuraAttacks __instance)
        {
            if (!PlayerHealthPatches.IsLocalPlayerDeadForCombat())
                return true;

            var localPlayer = MyPlayer.Instance;
            var localRoot = localPlayer ? localPlayer.transform : null;
            var auraTransform = __instance ? __instance.transform : null;
            return localRoot == null || auraTransform == null
                || (auraTransform != localRoot && !auraTransform.IsChildOf(localRoot));
        }

        private static readonly Dictionary<int, float> _localAuraScales = new();
        private static readonly Dictionary<ulong, Dictionary<int, float>> _remoteAuraScales = new();

        // Aegis max shields: last sent for us, last received per remote player.
        private static int _localShieldCount;
        private static readonly Dictionary<ulong, int> _remoteShieldCounts = new();

        private static void BroadcastWeaponAdded(int weaponType, float auraScale)
        {
            var msg = new WeaponAddedMessage
            {
                WeaponType = weaponType,
                AuraScale = auraScale,
                ShieldCount = weaponType == (int)EWeapon.Aegis ? _localShieldCount : 0
            };
            if (SteamNetworkManager.Mode == SteamNetworkMode.Server)
                SteamNetworkServer.Instance?.BroadcastMessage(msg);
            else if (SteamNetworkManager.Mode == SteamNetworkMode.Client)
            {
                msg.SteamUserId = LocalSteamIdentity.UserId.m_SteamID;
                SteamNetworkClient.Instance?.SendMessage(msg);
            }
        }

        // Set/Init and stat changes all end up in UpdateSize. Send the exact scale vanilla got on
        // the owner's machine.
        [HarmonyPostfix]
        [HarmonyPatch(typeof(CombatAura), nameof(CombatAura.UpdateSize))]
        private static void CombatAura_UpdateSize_Postfix(CombatAura __instance)
            => BroadcastLocalAuraScale(__instance);

        [HarmonyPostfix]
        [HarmonyPatch(typeof(IceAura), nameof(IceAura.UpdateSize))]
        private static void IceAura_UpdateSize_Postfix(IceAura __instance)
            => BroadcastLocalAuraScale(__instance);

        private static void BroadcastLocalAuraScale(ConstantAttack aura)
        {
            // Never publish our own stats from a teammate's aura copy.
            if (aura == null || aura.weaponBase?.weaponData == null
                || !TryResolveWeaponOwner(aura.weaponBase, out ulong ownerId)
                || ownerId != LocalSteamIdentity.UserId.m_SteamID)
                return;

            int weaponType = (int)aura.weaponBase.weaponData.eWeapon;
            float scale = aura.transform.localScale.x;
            if (scale <= 0f || float.IsNaN(scale) || float.IsInfinity(scale)) return;

            _localAuraScales[weaponType] = scale;
            if (SteamNetworkLobbyManager.State == SteamNetworkLobbyState.Joined)
                BroadcastWeaponAdded(weaponType, scale);
        }

        // Starting auras can get their size before the other peer has our avatar for this floor.
        // Send the latest values again after local spawn.
        internal static void BroadcastLocalAuraScales()
        {
            var weapons = Managers.MatchContext.Current?.LocalPlayer
                .GetPlayerInventory()?.weaponInventory?.weapons;
            if (weapons == null) return;

            foreach (var (weaponType, scale) in _localAuraScales)
            {
                if (weapons.ContainsKey((EWeapon)weaponType))
                    BroadcastWeaponAdded(weaponType, scale);
            }

            if (_localShieldCount > 0 && weapons.ContainsKey(EWeapon.Aegis)
                && !_localAuraScales.ContainsKey((int)EWeapon.Aegis))
                BroadcastWeaponAdded((int)EWeapon.Aegis, 0f);
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(CombatAura), nameof(CombatAura.FixedUpdate))]
        private static bool CombatAura_FixedUpdate_Prefix(CombatAura __instance)
            => !ShouldSuppressAura(__instance);

        [HarmonyPrefix]
        [HarmonyPatch(typeof(CombatAura), nameof(CombatAura.Update))]
        private static bool CombatAura_Update_Prefix(CombatAura __instance)
            => !HasAuthoritativeRemoteScale(__instance);

        [HarmonyPrefix]
        [HarmonyPatch(typeof(CombatAura), nameof(CombatAura.UpdateSize))]
        private static bool CombatAura_UpdateSize_Prefix(CombatAura __instance)
            => !HasAuthoritativeRemoteScale(__instance);

        [HarmonyPrefix]
        [HarmonyPatch(typeof(IceAura), nameof(IceAura.FixedUpdate))]
        private static bool IceAura_FixedUpdate_Prefix(IceAura __instance)
            => !ShouldSuppressAura(__instance);

        [HarmonyPrefix]
        [HarmonyPatch(typeof(IceAura), nameof(IceAura.Update))]
        private static bool IceAura_Update_Prefix(IceAura __instance)
            => !HasAuthoritativeRemoteScale(__instance);

        [HarmonyPrefix]
        [HarmonyPatch(typeof(IceAura), nameof(IceAura.UpdateSize))]
        private static bool IceAura_UpdateSize_Prefix(IceAura __instance)
            => !HasAuthoritativeRemoteScale(__instance);

        private static bool HasAuthoritativeRemoteScale(ConstantAttack aura)
        {
            if (aura == null || aura.weaponBase?.weaponData == null
                || !TryGetRemoteOwner(aura.weaponBase, out ulong ownerId)) return false;

            return _remoteAuraScales.TryGetValue(ownerId, out var sizes)
                && sizes.ContainsKey((int)aura.weaponBase.weaponData.eWeapon);
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(AegisAttack), nameof(AegisAttack.FixedUpdate))]
        private static bool AegisAttack_FixedUpdate_Prefix(AegisAttack __instance)
        {
            // AmplifyShield would play a sound and fire A_Regen locally, so just set the count.
            if (TryGetRemoteAuraOwner(__instance, out ulong ownerId))
            {
                ShowRemoteShieldCount(__instance, ownerId);
                return false;
            }

            if (IsLocalPlayerDead()) return false;

            BroadcastLocalShieldCount(__instance);
            return true;
        }

        // GetAttackQuantity reads local stats, so only the owner can work it out.
        private static void BroadcastLocalShieldCount(AegisAttack aegis)
        {
            if (SteamNetworkLobbyManager.State != SteamNetworkLobbyState.Joined) return;

            var weaponBase = aegis.weaponBase;
            if (weaponBase?.weaponData == null || !TryResolveWeaponOwner(weaponBase, out ulong ownerId)
                || ownerId != LocalSteamIdentity.UserId.m_SteamID)
                return;

            int max = WeaponUtility.GetAttackQuantity(weaponBase);
            if (max < 1 || max == _localShieldCount) return;

            _localShieldCount = max;
            BroadcastWeaponAdded((int)EWeapon.Aegis, 0f);
        }

        // Shows the owner's max. Used-up shields aren't synced.
        private static void ShowRemoteShieldCount(AegisAttack aegis, ulong ownerId)
        {
            if (!_remoteShieldCounts.TryGetValue(ownerId, out int max) || aegis.currentAmount == max)
                return;

            var renderer = aegis.aegisRenderer;
            if (renderer == null) return;

            aegis.currentAmount = max;
            renderer.SetAmount(max);
        }

        // True when an aura shouldn't tick: it belongs to another player (they run it and broadcast
        // the result), or the local player is dead. Auras tick from their own FixedUpdate and
        // vanilla has no death check there.
        private static bool ShouldSuppressAura(ConstantAttack aura)
            => IsRemoteOwnedAura(aura) || IsLocalPlayerDead();

        private static bool IsLocalPlayerDead()
            => PlayerHealthPatches.IsLocalPlayerDeadForCombat();

        private static bool IsRemoteOwnedAura(ConstantAttack aura)
            => TryGetRemoteAuraOwner(aura, out _);

        private static bool TryGetRemoteAuraOwner(ConstantAttack aura, out ulong ownerId)
        {
            ownerId = 0;
            if (SteamNetworkManager.Mode == SteamNetworkMode.None) return false;
            if (aura == null) return false;

            if (!WeaponOwnerRegistry.TryGetWeaponOwner(aura.weaponBase, out ownerId))
                return false;

            return ownerId != LocalSteamIdentity.UserId.m_SteamID;
        }

        internal static void AttachVisualAura(WeaponData weaponData, ulong ownerId)
        {
            if (!weaponData) return;
            var player = Managers.MatchContext.Current?.RemotePlayers.GetPlayer(new CSteamID(ownerId));
            // Check for a destroyed object before touching the component. The controller is cached
            // to avoid a native generic lookup.
            if (!player) return;
            var model = player.ModelInstance;
            var combatState = player.CombatState;
            if (!model || !combatState)
            {
                ModLogger.Msg($"[AuraSync] Avatar for {ownerId} is not ready — deferring aura visual ({weaponData.eWeapon})");
                return;
            }

            var prefab = weaponData.attack;
            if (prefab == null) return;

            // ModelInstance is offset below the player root. Vanilla auras are centered on the
            // player, so attach to the root.
            var anchor = player.transform;
            string holderName = $"RemoteAura_{weaponData.eWeapon}";
            if (anchor.Find(holderName) != null) return;

            var weapon = combatState.GetOrCreateWeapon(weaponData);

            var holder = new GameObject(holderName);
            holder.transform.SetParent(anchor, false);
            // The synced root is the body pivot. The feet are 1.92 units lower, and ground auras
            // sit there.
            holder.transform.localPosition = new Vector3(0f, -1.92f, 0f);
            holder.transform.localRotation = Quaternion.identity;
            holder.SetActive(false);

            var aura = Object.Instantiate(prefab, holder.transform);
            aura.transform.localPosition = Vector3.zero;
            aura.transform.localRotation = Quaternion.identity;
            holder.SetActive(true);

            // Vanilla calls Set after instantiating. CombatAura/IceAura set their radius there and
            // animate in Update, so keep the components. The FixedUpdate patches stop their
            // gameplay ticks.
            foreach (var attack in aura.GetComponentsInChildren<ConstantAttack>(true))
                attack.Set(weapon);

            ApplyRemoteAuraScale(ownerId, (int)weaponData.eWeapon, aura.transform);

            ModLogger.Msg($"[AuraSync] Attached visual aura {weaponData.eWeapon} to remote player {ownerId} at {aura.transform.position} (root {anchor.position}, model {model.transform.position})");
        }

        // Auras picked up mid-run, per remote player. Avatars are rebuilt every floor, so
        // RemotePlayerManager.CreatePlayer re-attaches them from here. Cleared in
        // MatchContext.EndMatch.
        private static readonly Dictionary<ulong, HashSet<int>> _remoteAuraWeapons = new();

        internal static bool RegisterRemoteAura(ulong ownerId, int weaponType, float scale = 0f, int shieldCount = 0)
        {
            if (!_remoteAuraWeapons.TryGetValue(ownerId, out var set))
                _remoteAuraWeapons[ownerId] = set = new HashSet<int>();
            bool added = set.Add(weaponType);

            if (weaponType == (int)EWeapon.Aegis && shieldCount > 0)
                _remoteShieldCounts[ownerId] = shieldCount;

            if (scale > 0f && !float.IsNaN(scale) && !float.IsInfinity(scale))
            {
                if (!_remoteAuraScales.TryGetValue(ownerId, out var sizes))
                    _remoteAuraScales[ownerId] = sizes = new Dictionary<int, float>();
                sizes[weaponType] = scale;
            }

            ApplyRemoteAuraScale(ownerId, weaponType);
            return added;
        }

        private static void ApplyRemoteAuraScale(ulong ownerId, int weaponType, Transform aura = null)
        {
            if (!_remoteAuraScales.TryGetValue(ownerId, out var sizes)
                || !sizes.TryGetValue(weaponType, out float scale)) return;

            if (aura == null)
            {
                var player = Managers.MatchContext.Current?.RemotePlayers.GetPlayer(new CSteamID(ownerId));
                var holder = player ? player.transform.Find($"RemoteAura_{(EWeapon)weaponType}") : null;
                if (holder == null || holder.childCount == 0) return;
                aura = holder.GetChild(0);
            }

            foreach (var attack in aura.GetComponentsInChildren<ConstantAttack>(true))
            {
                if (attack is CombatAura || attack is IceAura)
                    attack.transform.localScale = Vector3.one * scale;
            }
        }

        internal static void SetRemoteAuraActive(ulong ownerId, int weaponType, bool active)
        {
            var player = Managers.MatchContext.Current?.RemotePlayers.GetPlayer(new CSteamID(ownerId));
            var holder = player ? player.transform.Find($"RemoteAura_{(EWeapon)weaponType}") : null;
            if (holder == null) return;

            var holderObject = holder.gameObject;
            if (holderObject.activeSelf != active)
                holderObject.SetActive(active);
        }

        internal static void ReattachAurasFor(ulong ownerId)
        {
            if (!_remoteAuraWeapons.TryGetValue(ownerId, out var set)) return;

            foreach (int weaponType in set)
            {
                try
                {
                    var weaponData = AlwaysManager.Instance?.dataManager?.GetWeapon((EWeapon)weaponType);
                    if (weaponData != null)
                        AttachVisualAura(weaponData, ownerId);
                }
                catch (Exception ex)
                {
                    ModLogger.Warning($"[AuraSync] Failed to re-attach aura {weaponType} for {ownerId}.", ex);
                }
            }
        }

        internal static void ClearState()
        {
            _remoteAuraWeapons.Clear();
            _remoteAuraScales.Clear();
            _localAuraScales.Clear();
            _remoteShieldCounts.Clear();
            _localShieldCount = 0;
            _weaponAddedScope = null;
        }

        internal static void RemoveRemoteAurasFor(ulong ownerId)
        {
            _remoteAuraWeapons.Remove(ownerId);
            _remoteAuraScales.Remove(ownerId);
            _remoteShieldCounts.Remove(ownerId);
        }
    }
}

using Megabonk.BonkWithFriends.Steam;
using HarmonyLib;
using Assets.Scripts.Inventory__Items__Pickups.AbilitiesPassive;
using Assets.Scripts.Inventory__Items__Pickups.Weapons.WeaponPassives;
using Megabonk.BonkWithFriends.Managers.Player;
using Megabonk.BonkWithFriends.Networking.Steam;
using Steamworks;
using System;
using System.Collections.Generic;
using System.Reflection;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Combat
{
    [HarmonyPatch]
    internal static class PassiveAbilityOwnershipPatch
    {
        // Passive and weapon-passive Inits subscribe to static events and act on MyPlayer.Instance
        // (Gamba's level-up roll, Blood Magic's kill stat). Skip them for teammates' inventories
        // and weapons, which are built under RemotePlayerContext.
        static IEnumerable<MethodBase> TargetMethods()
        {
            foreach (var init in DeclaredInits(typeof(PassiveAbility)))
                yield return init;
            foreach (var init in DeclaredInits(typeof(WeaponPassive)))
                yield return init;
        }

        // Only types whose Init has its own native body (IDA). The others share code with unrelated
        // methods, and patching that overflowed the stack (Missing) or threw (Floating).
        private static readonly HashSet<string> OwnInitTypes = new()
        {
            "WeaponPassiveBloodMagic", "WeaponPassiveDice",
            "PassiveAbilityBullseye", "PassiveAbilityCritHappens", "PassiveAbilityCurse",
            "PassiveAbilityEnduring", "PassiveAbilityFlex", "PassiveAbilityFlowstate",
            "PassiveAbilityGamba", "PassiveAbilityHoarder", "PassiveAbilityLockIn",
            "PassiveAbilityPlague", "PassiveAbilityQuantumXp", "PassiveAbilityReinforced",
            "PassiveAbilityRngBlessing", "PassiveAbilityShadowstep", "PassiveAbilitySpeedDemon",
            "PassiveAbilityStonks", "PassiveAbilityVampire", "PassiveAbilityWallClimb",
            "PassiveAbilityWarrior", "PassiveAbilityZooma",
        };

        private static IEnumerable<MethodBase> DeclaredInits(Type baseType)
        {
            Type[] types;
            try
            {
                types = baseType.Assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                types = ex.Types;
            }

            foreach (var type in types)
            {
                if (type == null || type.IsAbstract || !type.IsSubclassOf(baseType) || !OwnInitTypes.Contains(type.Name))
                    continue;

                var init = AccessTools.DeclaredMethod(type, "Init", Type.EmptyTypes);
                if (init != null)
                    yield return init;
            }
        }

        [HarmonyPrefix]
        private static bool Prefix()
        {
            return SteamNetworkManager.Mode == SteamNetworkMode.None
                || !RemotePlayerContext.TryGetCurrent(out ulong ownerId)
                || ownerId == LocalSteamIdentity.UserId.m_SteamID;
        }
    }
}

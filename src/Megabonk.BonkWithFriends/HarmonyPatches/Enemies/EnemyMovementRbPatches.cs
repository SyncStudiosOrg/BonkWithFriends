using HarmonyLib;
using Actors.Enemies;
using Megabonk.BonkWithFriends.Networking.Steam;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Enemies
{
    // The host moves enemies. On clients every prefix returns false and EnemyInterpolatedTransform
    // shows the positions the host sends.
    //
    // Installed on clients only (ModeGatedPatches), but keep the mode checks since the patches stay
    // if the player hosts later.
    internal static class EnemyMovementRbPatches
    {
        public static bool MyFixedUpdate_Prefix() => SteamNetworkManager.Mode != SteamNetworkMode.Client;

        public static bool TryClimbWall_Prefix() => SteamNetworkManager.Mode != SteamNetworkMode.Client;

        public static bool CheckGrounded_Prefix() => SteamNetworkManager.Mode != SteamNetworkMode.Client;

        public static bool DashStart_Prefix() => SteamNetworkManager.Mode != SteamNetworkMode.Client;

        public static bool StartMovement_Prefix() => SteamNetworkManager.Mode != SteamNetworkMode.Client;

        public static bool FindNextPosition_Prefix() => SteamNetworkManager.Mode != SteamNetworkMode.Client;
    }
}

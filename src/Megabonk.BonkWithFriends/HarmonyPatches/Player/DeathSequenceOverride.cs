using Assets.Scripts.Inventory__Items__Pickups;
using Assets.Scripts.Managers;
using Megabonk.BonkWithFriends.Networking.Steam;

namespace Megabonk.BonkWithFriends.HarmonyPatches.Player
{
    // Holds back the vanilla death sequence (tint, death cam, animator freeze, music stop,
    // GameManager.OnDied) while a teammate can still revive us, and runs it once the run is really
    // over.
    //
    // PlayerHealth.A_Died is static and its subscribers change all the time (IDA), so never keep a
    // copy across frames. We only hide the list during the one PlayerHealth.PlayerDied call that
    // invokes it.
    internal static class DeathSequenceOverride
    {
        private static bool _suppressed;

        // Only set during one PlayerDied() call.
        private static Il2CppSystem.Action _bracketedSubscribers;
        private static bool _bracketOpen;

        private static bool _invokingVanilla;

        // Set when GameManager.OnDied really runs, so RunVanillaDeathSequence knows if the game
        // over got that far.
        private static bool _vanillaOnDiedRan;

        public static bool IsSuppressed => _suppressed;

        internal static void NotifyVanillaOnDiedRan() => _vanillaOnDiedRan = true;

        public static void PreventDeath()
        {
            if (_suppressed) return;

            _suppressed = true;

            ModLogger.Msg("[DeathSequenceOverride] Vanilla death sequence suppressed for netplay");
        }

        // Pass true for a real game over.
        public static void RestoreDeath(bool invokeVanilla)
        {
            _suppressed = false;

            // A match can end in the middle of a death. Don't leave the list empty for the next
            // run.
            EndSuppressedCall();

            if (invokeVanilla)
                RunVanillaDeathSequence();
            else
                ModLogger.Msg("[DeathSequenceOverride] Vanilla death sequence re-enabled");
        }

        // Runs the game's current death subscribers once. GameManager.OnDied is one of them, so
        // this is the real game over.
        public static void RunVanillaDeathSequence()
        {
            // GameManager.OnDied is patched and calls back in here. Only the outermost call does
            // the work.
            if (_invokingVanilla)
                return;

            _invokingVanilla = true;
            _suppressed = false;
            _vanillaOnDiedRan = false;

            try
            {
                EndSuppressedCall();

                var subscribers = PlayerHealth.A_Died;
                if (subscribers != null)
                    InvokeSubscribersIsolated(subscribers);

                // GameManager.OnDied is the only way to the game over screen (IDA). If it wasn't
                // subscribed or something threw before it, call it here so the run doesn't hang
                // with everyone dead.
                if (!_vanillaOnDiedRan)
                {
                    try
                    {
                        GameManager.Instance?.OnDied();
                    }
                    catch (System.Exception ex)
                    {
                        ModLogger.Error($"[DeathSequenceOverride] GameManager.OnDied fallback threw: {ex}");
                    }
                }

                ModLogger.Msg("[DeathSequenceOverride] Vanilla death sequence invoked");
            }
            finally
            {
                _invokingVanilla = false;
            }
        }

        // Runs each subscriber in its own try/catch. A normal Invoke() stops at the first one that
        // throws. The one that freezes the player animator does throw when we've disabled the
        // corpse's components, and then GameManager.OnDied never ran.
        private static void InvokeSubscribersIsolated(Il2CppSystem.Action subscribers)
        {
            bool invokedIndividually = false;

            try
            {
                var list = subscribers.GetInvocationList();
                if (list != null)
                {
                    for (int i = 0; i < list.Length; i++)
                    {
                        var action = list[i]?.TryCast<Il2CppSystem.Action>();
                        if (action == null)
                            continue;

                        invokedIndividually = true;

                        try
                        {
                            action.Invoke();
                        }
                        catch (System.Exception ex)
                        {
                            ModLogger.Error(
                                $"[DeathSequenceOverride] Death subscriber {i + 1}/{list.Length} threw; continuing: {ex}");
                        }
                    }
                }
            }
            catch (System.Exception ex)
            {
                ModLogger.Error($"[DeathSequenceOverride] Could not split the death subscriber list: {ex}");
            }

            if (invokedIndividually)
                return;

            // Couldn't split the list, so invoke it whole. If one throws, the OnDied check in
            // RunVanillaDeathSequence still ends the run.
            try
            {
                subscribers.Invoke();
            }
            catch (System.Exception ex)
            {
                ModLogger.Error($"[DeathSequenceOverride] Vanilla death sequence threw: {ex}");
            }
        }

        // Hides the subscribers during one PlayerHealth.PlayerDied call. Opened by the prefix in
        // PlayerHealthPatches, closed by its postfix and finalizer.
        internal static void BeginSuppressedCall()
        {
            if (!_suppressed || _bracketOpen)
                return;

            _bracketedSubscribers = PlayerHealth.A_Died;
            PlayerHealth.A_Died = null;
            _bracketOpen = true;
        }

        // Safe to call twice.
        internal static void EndSuppressedCall()
        {
            if (!_bracketOpen)
                return;

            PlayerHealth.A_Died = _bracketedSubscribers;
            _bracketedSubscribers = null;
            _bracketOpen = false;
        }

        // Switches to the spectator camera instead of the tint and death cam, which would leave the
        // screen black. Called by PlayerHealthPatches.PlayerDied_Postfix, which handles the network
        // side.
        internal static void EnterSpectatorForLocalDeath()
        {
            if (SteamNetworkManager.Mode == SteamNetworkMode.None)
                return;

            if (PlayerCameraPatches.IsSpectatorActive)
                return;

            PlayerCameraPatches.ActivateSpectatorMode();
        }
    }
}

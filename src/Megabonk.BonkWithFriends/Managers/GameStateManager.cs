namespace Megabonk.BonkWithFriends.Managers
{
    public enum GameLifecycleState
    {
        None,
        InLobby,         // lobby or character select
        LoadingMap,
        WaitingAtPortal,
        GameStarted,
        GameOver
    }

    public class GameStateManager
    {
        private GameLifecycleState _state = GameLifecycleState.None;

        public GameLifecycleState State => _state;

        // True after the start, including game over.
        public bool HasGameStarted => _state == GameLifecycleState.GameStarted || _state == GameLifecycleState.GameOver;

        public bool IsWaitingAtPortal => _state == GameLifecycleState.WaitingAtPortal;

        public void TransitionTo(GameLifecycleState newState)
        {
            if (_state == newState)
                return;

            ModLogger.Msg($"[GameStateManager] {_state} -> {newState}");
            _state = newState;
        }
    }
}

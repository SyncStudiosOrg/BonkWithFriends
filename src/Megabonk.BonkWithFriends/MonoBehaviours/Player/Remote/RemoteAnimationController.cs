using Megabonk.BonkWithFriends;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using UnityEngine;

namespace Megabonk.BonkWithFriends.MonoBehaviours.Player;

[RegisterTypeInIl2Cpp]
public class RemoteAnimationController : MonoBehaviour
{
    private Animator _animator;

    public void Initialize(Animator animator)
    {
        _animator = animator;
        enabled = _animator != null;

        // RemotePlayerInterpolation moves the root. Root motion would move the model away from it.
        if (_animator != null)
            _animator.applyRootMotion = false;
    }

    public void OnAnimationStateUpdate(byte stateFlags)
    {
        if (_animator == null) return;
        // Apply repeats too, a respawn can reset the animator while the sender's state stays the
        // same.
        AnimatorParameterState.Apply(_animator, stateFlags);
    }
}

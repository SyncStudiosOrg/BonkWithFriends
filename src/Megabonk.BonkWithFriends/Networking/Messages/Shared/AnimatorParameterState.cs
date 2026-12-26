using Assets.Scripts.Movement;
using UnityEngine;

namespace Megabonk.BonkWithFriends.Networking.Messages.Shared;

internal static class AnimatorParameterState
{
    // The old EMovementState uses bits 0-5. Bit 7 means these are animator bools.
    internal const byte Parameters = 0x80;
    private const byte Grounded = 1 << 0;
    private const byte Moving = 1 << 1;
    private const byte Idle = 1 << 2;
    private const byte Grinding = 1 << 3;
    private const byte Jumping = 1 << 4;

    private static readonly int GroundedHash = Animator.StringToHash("grounded");
    private static readonly int MovingHash = Animator.StringToHash("moving");
    private static readonly int IdleHash = Animator.StringToHash("idle");
    private static readonly int GrindingHash = Animator.StringToHash("grinding");
    private static readonly int JumpingHash = Animator.StringToHash("jumping");

    internal static byte Capture(Animator animator)
    {
        byte flags = Parameters;
        if (animator.GetBool(GroundedHash)) flags |= Grounded;
        if (animator.GetBool(MovingHash)) flags |= Moving;
        if (animator.GetBool(IdleHash)) flags |= Idle;
        if (animator.GetBool(GrindingHash)) flags |= Grinding;
        if (animator.GetBool(JumpingHash)) flags |= Jumping;
        return flags;
    }

    internal static void Apply(Animator animator, byte flags)
    {
        if ((flags & Parameters) == 0) flags = FromLegacyMovement((EMovementState)flags);

        animator.SetBool(GroundedHash, (flags & Grounded) != 0);
        animator.SetBool(MovingHash, (flags & Moving) != 0);
        animator.SetBool(IdleHash, (flags & Idle) != 0);
        animator.SetBool(GrindingHash, (flags & Grinding) != 0);
        animator.SetBool(JumpingHash, (flags & Jumping) != 0);
    }

    private static byte FromLegacyMovement(EMovementState state)
    {
        bool idle = state == EMovementState.Idle;
        bool walking = state.HasFlag(EMovementState.Walking);
        bool sliding = state.HasFlag(EMovementState.Sliding);
        bool wallrunning = state.HasFlag(EMovementState.Wallrunning);

        byte flags = Parameters;
        if (idle || walking || sliding || wallrunning) flags |= Grounded;
        if (walking) flags |= Moving;
        if (idle) flags |= Idle;
        if (sliding) flags |= Grinding;
        if (state.HasFlag(EMovementState.Airborne)) flags |= Jumping;
        return flags;
    }
}

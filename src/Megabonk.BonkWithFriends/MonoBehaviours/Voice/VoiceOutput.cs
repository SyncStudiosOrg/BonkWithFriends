using System;

using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

using UnityEngine;

namespace Megabonk.BonkWithFriends.MonoBehaviours.Voice;

// Sits on the AudioListener and mixes the other players' voices into the game's audio, on the audio
// thread.
//
// AudioClip.Create doesn't work here: its wrapper needs
// Il2CppSystem.ReadOnlySpan.GetPinnableReference(), which is missing, and throws
// MissingMethodException. OnAudioFilterRead doesn't need a clip. VoiceChatManager does the panning.
[RegisterTypeInIl2Cpp]
internal sealed class VoiceOutput : MonoBehaviour {
    public VoiceOutput(IntPtr ptr) : base(ptr) { }
    public VoiceOutput()
        : base(ClassInjector.DerivedConstructorPointer<VoiceOutput>())
        => ClassInjector.DerivedConstructorBody(this);

    // Called by Unity on the audio thread, so keep it short. The manager has the buffers and does
    // the locking.
    private void OnAudioFilterRead(Il2CppStructArray<float> data, int channels) {
        try {
            Managers.Voice.VoiceChatManager.Instance?.MixAudio(data, channels);
        } catch {
            // Exceptions must not escape on the audio thread.
        }
    }
}

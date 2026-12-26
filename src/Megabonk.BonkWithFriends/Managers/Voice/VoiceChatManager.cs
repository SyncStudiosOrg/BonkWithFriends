using Megabonk.BonkWithFriends.Steam;
using System;
using System.Collections.Generic;
using System.Threading;

using Il2CppInterop.Runtime.InteropTypes.Arrays;

using Megabonk.BonkWithFriends.MonoBehaviours.Voice;
using Megabonk.BonkWithFriends.Networking.Messages.Shared;
using Megabonk.BonkWithFriends.Networking.Steam;

using Steamworks;

using Rewired;

using UnityEngine;

namespace Megabonk.BonkWithFriends.Managers.Voice;

// Voice chat for the lobby and matches, so it isn't part of MatchContext. Uses Steam's codec and
// goes client -> host -> everyone. VoiceOutput mixes the speakers on the audio thread.
//
// We do proximity ourselves because AudioClip.Create doesn't work under Il2CppInterop. The main
// thread sets pan and volume, the audio thread only reads them.
internal sealed class VoiceChatManager {
    internal static VoiceChatManager Instance { get; private set; }

    internal enum MicState {
        Off,
        Muted,
        PushToTalkIdle,
        Open,
        Speaking
    }

    // Read the mic at a fixed rate, so packets hold a useful amount of audio.
    private const float CaptureInterval = 0.05f;
    private const float JitterPrebufferSeconds = 0.12f;
    private const float TargetLatencySeconds = 0.25f;
    private const float DeClickDurationSeconds = 0.005f;
    private const long SpeakingIndicatorDurationMs = 200;

    // Makes voice louder than the game. VoiceVolume is applied on top.
    private const float VoiceGainBoost = 1.8f;
    private const float Sqrt2 = 1.41421356f; // so a centered speaker plays at normal volume

    private readonly GameObject _parent; // survives scene loads

    // One mono buffer per speaker, at Unity's output rate. _mixLock guards them, since the main
    // thread writes and the audio thread reads.
    private readonly Dictionary<ulong, VoiceRingBuffer> _buffers = new();
    private readonly object _mixLock = new();
    private readonly Dictionary<ulong, long> _lastSpeakerWriteTicks = new(); // main thread only
    private readonly List<ulong> _spatialSpeakerIds = new();                  // main thread only
    private readonly List<SpeakerGain> _spatialGains = new();                 // main thread only

    private readonly byte[] _captureBuffer = new byte[VoiceDataMessage.MaxDataBytes];
    private readonly byte[] _decompressBuffer = new byte[192000]; // 16-bit PCM, about 2s at 48kHz mono
    private readonly float[] _floatScratch = new float[96000];

    private VoiceOutput _output;          // on the current AudioListener
    private Transform _listenerTransform; // the AudioListener's transform (camera), for panning

    private bool _recording;
    private bool _transmitAllowed;
    private long _lastTransmitTick;
    private bool _loopbackEnabled;
    private bool _wasSessionActive;
    private float _captureTimer;
    private int _outputRate;             // Unity's output rate, read when first needed

    private float _statsTimer;
    private int _txPackets;
    private int _txBytes;
    private int _rxPackets;
    private int _rxSamples;
    private int _mixCalls;
    private long _nextVoiceWarnTick;

    private VoiceChatManager(GameObject parent) {
        _parent = parent;
    }

    internal static void Init(GameObject parent) {
        if (Instance != null)
            return;

        Instance = new VoiceChatManager(parent);
        ModLogger.Msg("[VoiceChat] Initialized");
    }

    // Local chat commands. They use the normal record and decode code, but send nothing.
    internal static bool TryHandleChatCommand(string text, out string response) {
        response = null;
        if (!string.Equals(text, "/voice loopback", StringComparison.OrdinalIgnoreCase))
            return false;

        if (Instance == null) {
            response = "Voice chat is not initialized.";
            return true;
        }

        return Instance.ToggleLoopback(out response);
    }

    private bool SessionActive => SteamNetworkManager.Mode != SteamNetworkMode.None;

    private VoiceChatMode CurrentVoiceMode => Preferences.VoiceMode != null
        ? Preferences.VoiceMode.Value
        : VoiceChatMode.OpenMic;

    private bool VoiceCaptureEnabled =>
        (Preferences.VoiceChatEnabled?.Value ?? true) && CurrentVoiceMode != VoiceChatMode.Disabled;

    private int OutputRate {
        get {
            if (_outputRate <= 0) {
                _outputRate = AudioSettings.outputSampleRate;
                if (_outputRate <= 0)
                    _outputRate = 48000;
            }
            return _outputRate;
        }
    }

    internal void Tick(float deltaTime) {
        bool sessionActive = SessionActive;
        if (!sessionActive && _wasSessionActive) {
            // Do this even if recording is off, we may still have heard others.
            ClearBuffers();
            DestroyOutput();
            _loopbackEnabled = false;
        }
        _wasSessionActive = sessionActive;

        ProcessMuteHotkey();
        UpdateRecordingState();

        if (_recording)
            CaptureAndSend(deltaTime);

        if (sessionActive)
            EnsureOutput();

        UpdateSpatialGains();

        LogStats(deltaTime);
    }

    private void UpdateRecordingState() {
        bool shouldRecord = VoiceCaptureEnabled && SessionActive;

        if (shouldRecord && !_recording) {
            SteamUser.StartVoiceRecording();
            _recording = true;
            _captureTimer = 0f;
            ModLogger.Msg("[VoiceChat] Started recording");
        } else if (!shouldRecord && _recording) {
            SteamUser.StopVoiceRecording();
            _recording = false;
            ModLogger.Msg("[VoiceChat] Stopped recording");

        }
    }

    private bool ToggleLoopback(out string response) {
        if (!SessionActive) {
            response = "Join or host a lobby before starting a voice loopback test.";
            return true;
        }

        if (!VoiceCaptureEnabled) {
            response = "Set VoiceMode to OpenMic or PushToTalk before starting a loopback test.";
            return true;
        }

        _loopbackEnabled = !_loopbackEnabled;
        response = _loopbackEnabled
            ? "Loopback enabled. Use headphones to avoid feedback; send /voice loopback again to stop it."
            : "Loopback disabled.";
        return true;
    }

    private void ProcessMuteHotkey() {
        if (!SessionActive || Preferences.VoiceMuteSelfKey == null)
            return;

        if (!GetConfiguredKeyDown(Preferences.VoiceMuteSelfKey.Value))
            return;

        bool muted = !(Preferences.VoiceSelfMuted?.Value ?? false);
        if (Preferences.VoiceSelfMuted != null)
            Preferences.VoiceSelfMuted.Value = muted;

        ModLogger.Msg($"[VoiceChat] Outgoing microphone {(muted ? "muted" : "unmuted")}");
    }

    private bool ShouldTransmitVoice() {
        if (!VoiceCaptureEnabled || (Preferences.VoiceSelfMuted?.Value ?? false))
            return false;

        return CurrentVoiceMode != VoiceChatMode.PushToTalk ||
            (Preferences.VoicePushToTalkKey != null && GetConfiguredKey(Preferences.VoicePushToTalkKey.Value)) ||
            IsGamepadPushToTalkHeld();
    }

    // Rewired's gamepad template gives every controller the same button ids, so one setting works
    // for all of them.
    private static bool IsGamepadPushToTalkHeld() {
        var button = Preferences.VoicePushToTalkButton?.Value ?? VoiceGamepadButton.None;
        if (button == VoiceGamepadButton.None)
            return false;

        try {
            int elementId = GamepadElementId(button);
            var controllers = MyInputManager.GetPlayer()?.controllers;
            if (controllers == null)
                return false;

            var joysticks = controllers.Joysticks;
            int count = controllers.joystickCount;
            for (int i = 0; i < count; i++) {
                var joystick = joysticks[i];
                if (joystick == null || !joystick.isConnected)
                    continue;

                var template = joystick.GetTemplate(GamepadTemplate.typeGuid);
                var element = template?.GetElement(elementId);
                var templateButton = element?.TryCast<IControllerTemplateButton>();
                if (templateButton != null && templateButton.value)
                    return true;
            }
        } catch {
            // Rewired isn't ready during some scene changes. Count it as released.
        }
        return false;
    }

    // Rewired's button ids. GamepadTemplate has them as constants, which interop can't read
    // reliably, so they're copied from IDA (actionBottomRow1 = 4, leftShoulder1 = 10, center1 = 14,
    // leftStick = 23, dPad = 25).
    private static int GamepadElementId(VoiceGamepadButton button) => button switch {
        VoiceGamepadButton.LeftBumper => 10,
        VoiceGamepadButton.RightBumper => 12,
        VoiceGamepadButton.Back => 14,
        VoiceGamepadButton.LeftStickClick => 17,
        VoiceGamepadButton.RightStickClick => 18,
        VoiceGamepadButton.DPadUp => 19,
        VoiceGamepadButton.DPadRight => 20,
        VoiceGamepadButton.DPadDown => 21,
        VoiceGamepadButton.DPadLeft => 22,
        _ => -1
    };

    // The game reads the keyboard through Rewired, so do the same. It also works while the game has
    // input focus.
    private static bool GetConfiguredKey(KeyCode key) => GetConfiguredKey(key, keyDown: false);

    private static bool GetConfiguredKeyDown(KeyCode key) => GetConfiguredKey(key, keyDown: true);

    private static bool GetConfiguredKey(KeyCode key, bool keyDown) {
        if (key == KeyCode.None)
            return false;

        try {
            var playerHelper = ReInput.players;
            if (playerHelper == null)
                return false;

            var allPlayers = playerHelper.AllPlayers;
            if (allPlayers == null)
                return false;

            var player = allPlayers[1]; // same player SteamManager.CheckInputs uses
            var keyboard = player?.controllers?.Keyboard;
            return keyboard != null && (keyDown ? keyboard.GetKeyDown(key) : keyboard.GetKey(key));
        } catch {
            // Rewired isn't ready during some scene changes. Count it as not pressed.
            return false;
        }
    }

    internal MicState LocalMicState {
        get {
            if (!SessionActive || !VoiceCaptureEnabled)
                return MicState.Off;
            if (Preferences.VoiceSelfMuted?.Value ?? false)
                return MicState.Muted;
            if (!_transmitAllowed)
                return MicState.PushToTalkIdle;
            long sinceSend = Environment.TickCount64 - _lastTransmitTick;
            return sinceSend >= 0 && sinceSend <= SpeakingIndicatorDurationMs ? MicState.Speaking : MicState.Open;
        }
    }

    private void CaptureAndSend(float deltaTime) {
        _captureTimer -= deltaTime;
        if (_captureTimer > 0f)
            return;
        _captureTimer = CaptureInterval;

        // Saved here so the icon doesn't have to read input.
        _transmitAllowed = ShouldTransmitVoice();

        var result = SteamUser.GetVoice(true, _captureBuffer, (uint)_captureBuffer.Length, out uint written);
        if (result == EVoiceResult.k_EVoiceResultNoData)
            return; // nobody is talking, that's normal
        if (result != EVoiceResult.k_EVoiceResultOK || written == 0) {
            if (result != EVoiceResult.k_EVoiceResultOK)
                LogVoiceResultThrottled(nameof(SteamUser.GetVoice), result);
            return;
        }

        var localSteamId = LocalSteamIdentity.UserId.m_SteamID;
        if (_loopbackEnabled)
            EnqueuePlayback(localSteamId, _captureBuffer, (int)written, allowSelf: true);

        // Steam keeps recording in push-to-talk mode. Always empty its buffer, but only send while
        // the key is held.
        if (!_transmitAllowed)
            return;

        var msg = new VoiceDataMessage { Data = _captureBuffer, DataLength = (int)written };

        switch (SteamNetworkManager.Mode) {
            case SteamNetworkMode.Client:
                // SendMessage copies the data right away, so _captureBuffer can be reused.
                SteamNetworkClient.Instance?.SendMessage(msg);
                break;
            case SteamNetworkMode.Server:
                msg.SenderSteamId = localSteamId;
                SteamNetworkServer.Instance?.BroadcastMessage(msg);
                break;
        }

        _lastTransmitTick = Environment.TickCount64;
        _txPackets++;
        _txBytes += (int)written;
    }

    // Decodes a voice packet into the speaker's buffer. Main thread, called by VoiceChatSystem on
    // host and clients.
    internal void EnqueuePlayback(ulong speakerId, byte[] data, int length, bool allowSelf = false) {
        if (data == null || length <= 0 || length > VoiceDataMessage.MaxDataBytes || length > data.Length)
            return;

        // Never play our own voice. The host shouldn't send it back, but check anyway.
        if (!allowSelf && speakerId == LocalSteamIdentity.UserId.m_SteamID)
            return;

        // Decode at Unity's output rate, so we don't have to resample.
        var result = SteamUser.DecompressVoice(
            data, (uint)length,
            _decompressBuffer, (uint)_decompressBuffer.Length,
            out uint bytesWritten,
            (uint)OutputRate);

        if (result == EVoiceResult.k_EVoiceResultNoData)
            return;
        if (result != EVoiceResult.k_EVoiceResultOK || bytesWritten == 0) {
            if (result != EVoiceResult.k_EVoiceResultOK)
                LogVoiceResultThrottled(nameof(SteamUser.DecompressVoice), result);
            return;
        }

        int sampleCount = (int)(bytesWritten / 2);
        if (sampleCount > _floatScratch.Length)
            sampleCount = _floatScratch.Length;

        for (int i = 0; i < sampleCount; i++) {
            short sample = (short)(_decompressBuffer[i * 2] | (_decompressBuffer[i * 2 + 1] << 8));
            _floatScratch[i] = sample / 32768f;
        }

        lock (_mixLock) {
            if (!_buffers.TryGetValue(speakerId, out var buffer)) {
                buffer = new VoiceRingBuffer(
                    OutputRate * 2,
                    OutputRate,
                    JitterPrebufferSeconds,
                    TargetLatencySeconds,
                    DeClickDurationSeconds); // holds 2s, aims for 250ms
                _buffers[speakerId] = buffer;
                ModLogger.Msg($"[VoiceChat] Created ring buffer for {speakerId}");
            }
            buffer.Write(_floatScratch, sampleCount);
        }

        _lastSpeakerWriteTicks[speakerId] = Environment.TickCount64;

        EnsureOutput();

        _rxPackets++;
        _rxSamples += sampleCount;
    }

    // Audio thread: adds every speaker on top of the game's audio in data. Called by VoiceOutput.
    internal void MixAudio(Il2CppStructArray<float> data, int channels) {
        if (channels <= 0 || data == null)
            return;

        int frames = data.Length / channels;
        if (frames <= 0)
            return;

        lock (_mixLock) {
            foreach (var buffer in _buffers.Values)
                buffer.MixInto(data, frames, channels);
        }

        Interlocked.Increment(ref _mixCalls);
    }

    // Main thread: volume from the distance to the player, pan from the camera. Without a match, a
    // local player or an avatar it's just centered.
    private void UpdateSpatialGains() {
        float master = Preferences.VoiceVolume != null ? Preferences.VoiceVolume.Value : 1f;
        master = Mathf.Clamp(master, 0f, 4f) * VoiceGainBoost;

        float minDist = Preferences.VoiceProximityMinDistance != null ? Preferences.VoiceProximityMinDistance.Value : 5f;
        float maxDist = Preferences.VoiceProximityMaxDistance != null ? Preferences.VoiceProximityMaxDistance.Value : 45f;
        if (maxDist <= minDist)
            maxDist = minDist + 1f;

        // Only copy the ids inside the lock. Looking up players is slow, and holding the lock for
        // that would make all game audio stutter.
        lock (_mixLock) {
            _spatialSpeakerIds.Clear();
            foreach (var speakerId in _buffers.Keys)
                _spatialSpeakerIds.Add(speakerId);
        }

        if (_spatialSpeakerIds.Count == 0)
            return;

        var match = MatchContext.Current;
        Transform localTransform = null;
        if (match != null && match.LocalPlayer != null && match.LocalPlayer.IsInitialized && match.LocalPlayer.LocalPlayer != null)
            localTransform = match.LocalPlayer.LocalPlayer.transform;

        // Where we listen from. When dead we're spectating someone, so use the camera. The body may
        // be too far away to hear them.
        bool hasListenPoint = localTransform != null;
        Vector3 listenPoint = hasListenPoint ? localTransform.position : Vector3.zero;
        if (hasListenPoint && _listenerTransform != null &&
            HarmonyPatches.Player.PlayerHealthPatches.IsLocalPlayerDeadForCombat())
            listenPoint = _listenerTransform.position;

        Vector3 camRight = _listenerTransform != null ? _listenerTransform.right : Vector3.right;
        _spatialGains.Clear();

        foreach (var speakerId in _spatialSpeakerIds) {
            Transform speakerTransform = null;
            if (hasListenPoint && match.RemotePlayers != null) {
                try {
                    var networkedPlayer = match.RemotePlayers.GetPlayer(new CSteamID(speakerId));
                    // Dead speakers are heard at full volume everywhere, since their body stays
                    // where they died.
                    if (networkedPlayer != null && networkedPlayer.gameObject != null && !networkedPlayer.State.IsDead)
                        speakerTransform = networkedPlayer.transform;
                } catch {
                    speakerTransform = null;
                }
            }

            float gainL = master;
            float gainR = master;
            if (speakerTransform != null) {
                Vector3 toSpeaker = speakerTransform.position - listenPoint;
                float distance = toSpeaker.magnitude;

                float attenuation;
                if (distance <= minDist) attenuation = 1f;
                else if (distance >= maxDist) attenuation = 0f;
                else attenuation = 1f - (distance - minDist) / (maxDist - minDist);

                float pan = 0f;
                if (distance > 0.001f)
                    pan = Mathf.Clamp(Vector3.Dot(toSpeaker / distance, camRight), -1f, 1f);

                // Constant-power pan. Sqrt2 keeps the center at normal volume.
                float angle = (pan + 1f) * 0.5f * (Mathf.PI * 0.5f);
                float scale = master * attenuation;
                gainL = scale * Mathf.Cos(angle) * Sqrt2;
                gainR = scale * Mathf.Sin(angle) * Sqrt2;
            }

            _spatialGains.Add(new SpeakerGain(speakerId, gainL, gainR));
        }

        // Only a few lookups and writes in this lock, so the audio thread never waits long.
        lock (_mixLock) {
            foreach (var gain in _spatialGains) {
                if (_buffers.TryGetValue(gain.SpeakerId, out var buffer)) {
                    buffer.GainL = gain.GainL;
                    buffer.GainR = gain.GainR;
                }
            }
        }
    }

    private void EnsureOutput() {
        if (_output != null)
            return;

        var listener = UnityEngine.Object.FindObjectOfType<AudioListener>();
        if (listener == null)
            return;

        _output = listener.gameObject.AddComponent<VoiceOutput>();
        _listenerTransform = listener.transform;
        ModLogger.Msg($"[VoiceChat] Attached VoiceOutput to AudioListener '{listener.gameObject.name}'");
    }

    private void DestroyOutput() {
        if (_output != null) {
            UnityEngine.Object.Destroy(_output);
            _output = null;
        }
        _listenerTransform = null;
    }

    // Avatars are being destroyed, so drop the buffered audio and the listener. Voice keeps working
    // in the lobby.
    internal void OnMatchEnd() {
        ClearBuffers();
    }

    internal void RemoveSpeaker(ulong speakerId) {
        lock (_mixLock) {
            _buffers.Remove(speakerId);
        }
        _lastSpeakerWriteTicks.Remove(speakerId);
    }

    private void ClearBuffers() {
        lock (_mixLock) {
            _buffers.Clear();
        }
        _lastSpeakerWriteTicks.Clear();
    }

    internal bool IsSpeakerSpeaking(ulong speakerId) {
        if (!_lastSpeakerWriteTicks.TryGetValue(speakerId, out var lastWriteTick))
            return false;

        long elapsed = Environment.TickCount64 - lastWriteTick;
        return elapsed >= 0 && elapsed <= SpeakingIndicatorDurationMs;
    }

    // Resets the counters every second. Doesn't log, or it would fill the log while nobody talks.
    private void LogStats(float deltaTime) {
        _statsTimer += deltaTime;
        if (_statsTimer < 1f)
            return;
        _statsTimer = 0f;

        Interlocked.Exchange(ref _mixCalls, 0);
        _txPackets = 0;
        _txBytes = 0;
        _rxPackets = 0;
        _rxSamples = 0;
    }

    // Neither OK nor NoData, so something is really wrong. Always logged, but at most once per
    // second.
    private void LogVoiceResultThrottled(string where, EVoiceResult result) {
        var now = System.Environment.TickCount64;
        if (now < _nextVoiceWarnTick)
            return;
        _nextVoiceWarnTick = now + 1000;

        ModLogger.Error($"[VoiceChat] {where} returned {result}");
    }

    private readonly struct SpeakerGain {
        internal readonly ulong SpeakerId;
        internal readonly float GainL;
        internal readonly float GainR;

        internal SpeakerGain(ulong speakerId, float gainL, float gainR) {
            SpeakerId = speakerId;
            GainL = gainL;
            GainR = gainR;
        }
    }

    // Mono ring buffer for one speaker, with its left/right volume. Waits for a bit of audio before
    // it starts, drops audio when it falls behind, and fades at the edges so gaps don't click.
    private sealed class VoiceRingBuffer {
        private const float SoftLimitThreshold = 0.92f;

        private readonly float[] _buf;
        private readonly int _prebufferSamples;
        private readonly int _targetLatencySamples;
        private readonly int _fadeSamples;
        private readonly float _fadeStep;
        private int _read;
        private int _write;
        private int _count;
        private bool _draining;
        private float _fadeGain;

        internal float GainL = 1f;
        internal float GainR = 1f;

        internal VoiceRingBuffer(
            int capacity,
            int sampleRate,
            float prebufferSeconds,
            float targetLatencySeconds,
            float deClickDurationSeconds) {
            int safeCapacity = capacity < 1 ? 1 : capacity;
            _buf = new float[safeCapacity];

            int prebuffer = Math.Max(1, (int)(sampleRate * prebufferSeconds));
            int targetLatency = Math.Max(prebuffer, (int)(sampleRate * targetLatencySeconds));
            _targetLatencySamples = Math.Min(safeCapacity, targetLatency);
            _prebufferSamples = Math.Min(_targetLatencySamples, prebuffer);
            _fadeSamples = Math.Max(1, (int)(sampleRate * deClickDurationSeconds));
            _fadeStep = 1f / _fadeSamples;
        }

        internal void Write(float[] src, int count) {
            if (src == null || count <= 0)
                return;

            if (count > src.Length)
                count = src.Length;

            for (int i = 0; i < count; i++) {
                _buf[_write] = src[i];
                if (++_write >= _buf.Length)
                    _write = 0;

                if (_count < _buf.Length) {
                    _count++;
                } else {
                    // Full, so drop the oldest sample.
                    if (++_read >= _buf.Length)
                        _read = 0;
                }
            }

            // After a loading hitch we could stay seconds behind. Skip to the newest audio.
            int excess = _count - _targetLatencySamples;
            if (excess > 0)
                DropOldest(excess);
        }

        internal void MixInto(Il2CppStructArray<float> output, int frames, int channels) {
            if (!_draining) {
                if (_count < _prebufferSamples)
                    return;

                _draining = true;
                _fadeGain = 0f;
            }

            float gainL = GainL;
            float gainR = GainR;
            float gainMono = (gainL + gainR) * 0.5f;

            int available = _count < frames ? _count : frames;
            if (available <= 0) {
                _draining = false;
                _fadeGain = 0f;
                return;
            }

            // This read empties the buffer, so fade out and wait for enough audio again.
            bool rebufferAfterThisCallback = _count <= frames;
            int fadeOutStart = rebufferAfterThisCallback ? Math.Max(0, available - _fadeSamples) : available;
            int fadeOutSpan = Math.Max(1, available - fadeOutStart);

            for (int f = 0; f < available; f++) {
                float sample = _buf[_read];
                if (++_read >= _buf.Length)
                    _read = 0;

                if (_fadeGain < 1f)
                    _fadeGain = Math.Min(1f, _fadeGain + _fadeStep);

                float envelope = _fadeGain;
                if (rebufferAfterThisCallback && f >= fadeOutStart) {
                    // Ends at exactly zero, so the silence after it doesn't click.
                    envelope *= (float)(available - f - 1) / fadeOutSpan;
                }

                int baseIndex = f * channels;
                if (channels == 1) {
                    MixSample(output, baseIndex, sample * gainMono * envelope);
                } else {
                    MixSample(output, baseIndex, sample * gainL * envelope);
                    MixSample(output, baseIndex + 1, sample * gainR * envelope);
                    for (int c = 2; c < channels; c++)
                        MixSample(output, baseIndex + c, sample * gainMono * envelope);
                }
            }
            _count -= available;

            if (rebufferAfterThisCallback) {
                _draining = false;
                _fadeGain = 0f;
            }
        }

        private void DropOldest(int sampleCount) {
            int dropped = Math.Min(sampleCount, _count);
            _read += dropped;
            if (_read >= _buf.Length)
                _read %= _buf.Length;
            _count -= dropped;
        }

        private static void MixSample(Il2CppStructArray<float> output, int index, float contribution) {
            if (contribution == 0f)
                return;

            output[index] = SoftLimit(output[index] + contribution);
        }

        // Quiet samples stay the same, loud ones are squeezed towards +/-1 instead of clipping.
        private static float SoftLimit(float sample) {
            if (sample > SoftLimitThreshold) {
                float over = sample - SoftLimitThreshold;
                return SoftLimitThreshold + (1f - SoftLimitThreshold) * over / (over + 1f - SoftLimitThreshold);
            }

            if (sample < -SoftLimitThreshold) {
                float over = -sample - SoftLimitThreshold;
                return -(SoftLimitThreshold + (1f - SoftLimitThreshold) * over / (over + 1f - SoftLimitThreshold));
            }

            return sample;
        }
    }
}

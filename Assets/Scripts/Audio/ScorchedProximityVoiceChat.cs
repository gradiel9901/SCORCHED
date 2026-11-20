using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Scorched.Survival;
using Scorched.UI;

namespace Scorched.Audio
{
    /// <summary>
    /// 100% Free, Zero-Step Setup, Hyper-Realistic 3D Proximity Voice Chat & Acoustic Physics System.
    /// - [Y] Key: Toggles Proximity Voice Chat completely ON or OFF (mutes/deafens incoming & outgoing voice).
    /// - [T] Key (Hold): Push-to-Talk microphone capture at 16 kHz wideband speech with soft-knee pre-amp & noise gate.
    /// - ITU-T G.711 mu-Law 8-bit logarithmic audio compression (640 bytes per 40ms packet = 16 KB/sec).
    /// - Server-culled Unreliable RPC streaming strictly to listeners within 32.0m.
    /// - 4-Component 3D DSP Chain on VoiceEmitter_3D:
    ///   1. AudioSource (Custom 3D spatial rolloff, min 2m, max 28m)
    ///   2. AudioHighPassFilter (110 Hz rumble/plosive cut)
    ///   3. AudioLowPassFilter (Raycast wall/ceiling occlusion: 0 walls 22kHz->7.5kHz, 1 wall 1650Hz, 2+ walls 820Hz, underwater 380Hz)
    ///   4. AudioReverbFilter (Hyper-realistic "Empty Room Without Furniture" concrete/brick acoustics with +350mB early slapback reflections)
    /// </summary>
    [DisallowMultipleComponent]
    public class ScorchedProximityVoiceChat : NetworkBehaviour
    {
        #region Constants & Static Registry
        public const int SampleRate = 16000;
        public const int ChunkSamples = 640; // 40ms @ 16000 Hz
        public const int JitterCushionSamples = 960; // 60ms cushion
        public const int RingBufferCapacity = SampleRate * 2; // 2.0 seconds capacity
        public const float MinVoiceDistance = 2.0f;
        public const float MaxVoiceDistance = 28.0f;
        public const float ServerCullDistance = 32.0f;
        public const float AcousticsUpdateInterval = 0.066f; // 15 Hz

        private static readonly List<ScorchedProximityVoiceChat> _allInstances = new List<ScorchedProximityVoiceChat>(16);
        public static IReadOnlyList<ScorchedProximityVoiceChat> AllInstances => _allInstances;
        public static ScorchedProximityVoiceChat LocalInstance { get; private set; }

        /// <summary>
        /// Global master proximity chat state controlled by the [Y] key.
        /// </summary>
        public static bool IsProximityChatEnabled { get; private set; } = true;

        private static readonly float[] MuLawDecodeTable = BuildMuLawDecodeTable();
        private static Sprite _cachedTransmittingSprite;
        #endregion

        #region NetworkVariables
        public readonly NetworkVariable<bool> IsSpeakingNetVar = new NetworkVariable<bool>(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Owner);

        public readonly NetworkVariable<bool> IsVoiceDeafenedNetVar = new NetworkVariable<bool>(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Owner);

        public readonly NetworkVariable<byte> VoiceLevelByteNetVar = new NetworkVariable<byte>(
            0,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Owner);
        #endregion

        #region Serialized & DSP Component References
        [Header("3D Voice Emitter & DSP Chain")]
        [SerializeField] private Transform _voiceEmitterTransform;
        [SerializeField] private AudioSource _voiceAudioSource;
        [SerializeField] private AudioHighPassFilter _highPassFilter;
        [SerializeField] private AudioLowPassFilter _lowPassFilter;
        [SerializeField] private AudioReverbFilter _reverbFilter;

        [Header("Microphone & Pre-Amp Settings")]
        [SerializeField] private float _preAmpGain = 1.65f;
        [SerializeField] private float _noiseGateThreshold = 0.011f;
        #endregion

        #region Runtime State
        public bool IsTransmitting { get; private set; }
        public float CurrentMicLevel01 { get; private set; }
        public float CurrentIndoorEnclosure01 { get; private set; }
        public int CurrentWallOcclusionCount { get; private set; }
        public bool IsSubmergedMuffled { get; private set; }
        public float CurrentLowPassCutoffHz { get; private set; } = 22000f;
        public float CurrentOcclusionVolumeMultiplier { get; private set; } = 1.0f;

        private string _activeMicDevice;
        private AudioClip _micCaptureClip;
        private bool _isMicRecording;
        private int _lastMicSamplePos;
        private float _fallbackSpeechPhase;
        private float _fallbackChunkTimer;
        private bool _simulatedHoldT;

        private readonly float[] _captureFloatScratch = new float[ChunkSamples];
        private readonly byte[] _ulawPacketScratch = new byte[ChunkSamples];
        private readonly ulong[] _targetClientIdsScratch = new ulong[16];

        // Lock-free playback circular ring buffer
        private readonly float[] _playbackRingBuffer = new float[RingBufferCapacity];
        private volatile int _ringWriteIndex;
        private volatile int _ringReadIndex;
        private volatile int _ringBufferedCount;
        private bool _jitterCushionPrimed;
        private float _lastPacketReceiveTime = -99f;
        private AudioClip _streamingPlaybackClip;

        // Acoustic raycast state
        private float _acousticsTimer;
        private float _lastZombieVoiceNoiseTime = -10f;
        private readonly RaycastHit[] _occlusionHitsScratch = new RaycastHit[8];

        // 3D Overhead Speaking Indicator
        private GameObject _overheadCanvasRoot;
        private Image _overheadMicIcon;
        private Image _overheadPulseRing;

        // Tactical UI click audio
        private AudioSource _uiClickSource;
        private AudioClip _clickOnClip;
        private AudioClip _clickOffClip;
        #endregion

        #region Static Queries (Scoreboard & HUD)
        public static ScorchedProximityVoiceChat GetByClientId(ulong clientId)
        {
            for (int i = 0; i < _allInstances.Count; i++)
            {
                var inst = _allInstances[i];
                if (inst != null && inst.IsSpawned && inst.OwnerClientId == clientId)
                {
                    return inst;
                }
            }
            return null;
        }

        public static bool IsClientSpeaking(ulong clientId)
        {
            var inst = GetByClientId(clientId);
            if (inst != null)
            {
                return inst.IsSpeakingNetVar.Value || inst.IsTransmitting;
            }
            if (LocalInstance != null && (!LocalInstance.IsSpawned || LocalInstance.OwnerClientId == clientId))
            {
                return LocalInstance.IsTransmitting;
            }
            return false;
        }

        public static bool IsClientDeafened(ulong clientId)
        {
            var inst = GetByClientId(clientId);
            if (inst != null)
            {
                return inst.IsVoiceDeafenedNetVar.Value;
            }
            return !IsProximityChatEnabled;
        }
        #endregion

        #region Unity & Network Lifecycle
        private void Awake()
        {
            if (!_allInstances.Contains(this))
            {
                _allInstances.Add(this);
            }

            EnsureVoiceEmitterAndDspChain();
            EnsureOverheadSpeakingIndicator();
            EnsureTacticalClickAudio();
        }

        private void Start()
        {
            // Support offline/singleplayer test scenes before NGO spawn
            if (LocalInstance == null && (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsListening))
            {
                LocalInstance = this;
                if (IsProximityChatEnabled)
                {
                    StartMicrophoneCaptureSafe();
                }
            }
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            if (!_allInstances.Contains(this))
            {
                _allInstances.Add(this);
            }

            EnsureVoiceEmitterAndDspChain();
            EnsureOverheadSpeakingIndicator();

            if (IsOwner)
            {
                LocalInstance = this;
                IsVoiceDeafenedNetVar.Value = !IsProximityChatEnabled;
                if (IsProximityChatEnabled)
                {
                    StartMicrophoneCaptureSafe();
                }
            }
            else
            {
                StartRemoteStreamingPlayback();
            }
        }

        public override void OnNetworkDespawn()
        {
            if (IsOwner)
            {
                StopMicrophoneCaptureSafe();
                if (LocalInstance == this)
                {
                    LocalInstance = null;
                }
            }

            if (_voiceAudioSource != null && _voiceAudioSource.isPlaying)
            {
                _voiceAudioSource.Stop();
            }

            base.OnNetworkDespawn();
        }

        public override void OnDestroy()
        {
            _allInstances.Remove(this);
            if (LocalInstance == this)
            {
                LocalInstance = null;
            }
            StopMicrophoneCaptureSafe();
            base.OnDestroy();
        }
        #endregion

        #region DSP Chain & 3D Emitter Setup
        public void EnsureVoiceEmitterAndDspChain()
        {
            if (_voiceEmitterTransform == null)
            {
                Transform existing = transform.Find("VoiceEmitter_3D");
                if (existing != null)
                {
                    _voiceEmitterTransform = existing;
                }
                else
                {
                    var emitterGo = new GameObject("VoiceEmitter_3D");
                    emitterGo.transform.SetParent(transform, false);
                    _voiceEmitterTransform = emitterGo.transform;
                }
            }

            _voiceEmitterTransform.localPosition = new Vector3(0f, 1.62f, 0.10f);
            _voiceEmitterTransform.localRotation = Quaternion.identity;

            GameObject go = _voiceEmitterTransform.gameObject;

            // 1. AudioSource (3D Spatializer)
            _voiceAudioSource = go.GetComponent<AudioSource>();
            if (_voiceAudioSource == null) _voiceAudioSource = go.AddComponent<AudioSource>();
            _voiceAudioSource.playOnAwake = false;
            _voiceAudioSource.loop = true;
            _voiceAudioSource.spatialBlend = 1.0f;
            _voiceAudioSource.dopplerLevel = 0.0f;
            _voiceAudioSource.spread = 18.0f;
            _voiceAudioSource.rolloffMode = AudioRolloffMode.Custom;
            _voiceAudioSource.minDistance = MinVoiceDistance;
            _voiceAudioSource.maxDistance = MaxVoiceDistance;

            var rolloffCurve = new AnimationCurve(
                new Keyframe(0.0f, 1.0f, 0f, 0f),
                new Keyframe(MinVoiceDistance / MaxVoiceDistance, 1.0f, 0f, -1.8f),
                new Keyframe(8.0f / MaxVoiceDistance, 0.54f, -1.2f, -1.0f),
                new Keyframe(16.0f / MaxVoiceDistance, 0.22f, -0.6f, -0.5f),
                new Keyframe(1.0f, 0.0f, -0.3f, 0f));
            _voiceAudioSource.SetCustomCurve(AudioSourceCurveType.CustomRolloff, rolloffCurve);

            // 2. AudioHighPassFilter (Removes low-end mic rumble / plosives below 110 Hz)
            _highPassFilter = go.GetComponent<AudioHighPassFilter>();
            if (_highPassFilter == null) _highPassFilter = go.AddComponent<AudioHighPassFilter>();
            _highPassFilter.cutoffFrequency = 110f;
            _highPassFilter.highpassResonanceQ = 1.0f;

            // 3. AudioLowPassFilter (Wall Occlusion, 2nd-Floor Ceiling Muffling, Distance Air-Absorption & Floodwater Submersion)
            _lowPassFilter = go.GetComponent<AudioLowPassFilter>();
            if (_lowPassFilter == null) _lowPassFilter = go.AddComponent<AudioLowPassFilter>();
            _lowPassFilter.cutoffFrequency = 22000f;
            _lowPassFilter.lowpassResonanceQ = 1.0f;

            // 4. AudioReverbFilter (Dynamic Unfurnished Concrete/Brick Room vs. Outdoor Open Air)
            _reverbFilter = go.GetComponent<AudioReverbFilter>();
            if (_reverbFilter == null) _reverbFilter = go.AddComponent<AudioReverbFilter>();
            _reverbFilter.reverbPreset = AudioReverbPreset.User;
            ApplyIndoorReverbParameters(0f);
        }

        private void StartRemoteStreamingPlayback()
        {
            EnsureVoiceEmitterAndDspChain();
            if (_streamingPlaybackClip == null)
            {
                _streamingPlaybackClip = AudioClip.Create(
                    $"ProximityVoiceStream_{OwnerClientId}",
                    SampleRate,
                    1,
                    SampleRate,
                    true,
                    OnVoiceStreamPcmRead);
            }

            _voiceAudioSource.clip = _streamingPlaybackClip;
            _voiceAudioSource.mute = !IsProximityChatEnabled;
            if (!_voiceAudioSource.isPlaying)
            {
                _voiceAudioSource.Play();
            }
        }

        private void OnVoiceStreamPcmRead(float[] data)
        {
            if (!IsProximityChatEnabled)
            {
                Array.Clear(data, 0, data.Length);
                return;
            }

            int buffered = _ringBufferedCount;
            if (!_jitterCushionPrimed)
            {
                if (buffered >= JitterCushionSamples)
                {
                    _jitterCushionPrimed = true;
                }
                else
                {
                    Array.Clear(data, 0, data.Length);
                    return;
                }
            }

            int readIdx = _ringReadIndex;
            int consumed = 0;
            for (int i = 0; i < data.Length; i++)
            {
                if (consumed < buffered)
                {
                    data[i] = _playbackRingBuffer[readIdx];
                    readIdx = (readIdx + 1) % RingBufferCapacity;
                    consumed++;
                }
                else
                {
                    data[i] = 0f;
                    _jitterCushionPrimed = false;
                }
            }

            _ringReadIndex = readIdx;
            System.Threading.Interlocked.Add(ref _ringBufferedCount, -consumed);
        }

        private void EnqueueDecodedSamples(byte[] ulawPayload, int length)
        {
            int writeIdx = _ringWriteIndex;
            int added = 0;
            for (int i = 0; i < length; i++)
            {
                _playbackRingBuffer[writeIdx] = MuLawDecodeTable[ulawPayload[i]];
                writeIdx = (writeIdx + 1) % RingBufferCapacity;
                added++;
            }

            _ringWriteIndex = writeIdx;
            int newCount = System.Threading.Interlocked.Add(ref _ringBufferedCount, added);
            if (newCount > RingBufferCapacity)
            {
                int overflow = newCount - RingBufferCapacity;
                _ringReadIndex = (_ringReadIndex + overflow) % RingBufferCapacity;
                System.Threading.Interlocked.Exchange(ref _ringBufferedCount, RingBufferCapacity);
            }
        }
        #endregion

        #region Controls ([Y] Toggle & [T] Push-To-Talk) & Update Loop
        private void Update()
        {
            bool isLocalOwner = IsOwner || (!IsSpawned && LocalInstance == this);
            if (isLocalOwner)
            {
                if (LocalInstance == null) LocalInstance = this;
                UpdateOwnerControlsAndCapture();
            }
            else
            {
                // Expire speaking indicator if packets stop arriving
                float remoteLevel = VoiceLevelByteNetVar.Value / 255f;
                CurrentMicLevel01 = IsSpeakingNetVar.Value
                    ? Mathf.Lerp(CurrentMicLevel01, Mathf.Max(0.18f, remoteLevel), Time.unscaledDeltaTime * 16f)
                    : Mathf.MoveTowards(CurrentMicLevel01, 0f, Time.unscaledDeltaTime * 10f);
            }

            _acousticsTimer -= Time.unscaledDeltaTime;
            if (_acousticsTimer <= 0f)
            {
                _acousticsTimer = AcousticsUpdateInterval;
                UpdateVoiceAcoustics();
            }
        }

        private void LateUpdate()
        {
            UpdateOverheadSpeakingIndicator();
        }

        private static bool IsTypingInInputField()
        {
            if (EventSystem.current == null) return false;
            GameObject selected = EventSystem.current.currentSelectedGameObject;
            if (selected == null) return false;
            if (selected.GetComponent<InputField>() != null) return true;
            if (selected.GetComponent<TMPro.TMP_InputField>() != null) return true;
            return false;
        }

        private void UpdateOwnerControlsAndCapture()
        {
            var kb = Keyboard.current;
            bool canAcceptHotkeys = kb != null && !MainMenuUIManager.IsMenuOpen && !IsTypingInInputField();

            // Toggle Proximity Voice Chat completely ON or OFF (customizable keybind)
            if (canAcceptHotkeys && Scorched.Settings.ScorchedSettingsManager.WasActionPressedThisFrame(kb, Scorched.Settings.ScorchedKeyAction.VoiceToggle))
            {
                ToggleProximityVoiceChat();
            }

            // Hold Push-to-Talk while Proximity Voice Chat is ON (customizable keybind)
            bool holdT = _simulatedHoldT || (canAcceptHotkeys && Scorched.Settings.ScorchedSettingsManager.IsActionPressed(kb, Scorched.Settings.ScorchedKeyAction.PushToTalk));
            bool shouldTransmit = IsProximityChatEnabled && holdT;

            if (shouldTransmit)
            {
                if (!IsTransmitting)
                {
                    IsTransmitting = true;
                    if (IsSpawned && IsOwner)
                    {
                        IsSpeakingNetVar.Value = true;
                    }
                    if (!_isMicRecording)
                    {
                        StartMicrophoneCaptureSafe();
                    }
                }

                CaptureAndStreamMicrophoneChunks();
            }
            else
            {
                if (IsTransmitting)
                {
                    IsTransmitting = false;
                    if (IsSpawned && IsOwner)
                    {
                        IsSpeakingNetVar.Value = false;
                        VoiceLevelByteNetVar.Value = 0;
                    }
                }
                CurrentMicLevel01 = Mathf.MoveTowards(CurrentMicLevel01, 0f, Time.unscaledDeltaTime * 12f);
            }
        }

        public void ToggleProximityVoiceChat()
        {
            SetProximityChatEnabled(!IsProximityChatEnabled);
        }

        public void SetProximityChatEnabled(bool enabled)
        {
            IsProximityChatEnabled = enabled;
            PlayTacticalToggleClick(enabled);

            if (IsSpawned && IsOwner)
            {
                IsVoiceDeafenedNetVar.Value = !enabled;
            }

            if (!enabled)
            {
                IsTransmitting = false;
                CurrentMicLevel01 = 0f;
                if (IsSpawned && IsOwner)
                {
                    IsSpeakingNetVar.Value = false;
                    VoiceLevelByteNetVar.Value = 0;
                }
                StopMicrophoneCaptureSafe();
            }
            else
            {
                StartMicrophoneCaptureSafe();
            }

            // Mute or unmute all remote player voice AudioSources immediately
            for (int i = 0; i < _allInstances.Count; i++)
            {
                var inst = _allInstances[i];
                if (inst == null || inst == this) continue;
                if (inst._voiceAudioSource != null)
                {
                    inst._voiceAudioSource.mute = !enabled;
                }
                if (!enabled)
                {
                    inst._ringBufferedCount = 0;
                    inst._jitterCushionPrimed = false;
                }
            }

            if (ScorchedHUDController.Instance != null)
            {
                ScorchedHUDController.Instance.ShowAlertBanner(
                    enabled ? "[Y] PROXIMITY VOICE: ON" : "[Y] PROXIMITY VOICE: OFF (DEAFENED)",
                    1.6f);
            }
        }

        public void SetSimulatedPushToTalk(bool holdT)
        {
            _simulatedHoldT = holdT;
            if (LocalInstance == null) LocalInstance = this;
            if (LocalInstance == this)
            {
                UpdateOwnerControlsAndCapture();
            }
        }
        #endregion

        #region Microphone Capture, Soft-Knee Pre-Amp, Noise Gate & G.711 mu-Law Streaming
        private void StartMicrophoneCaptureSafe()
        {
            if (_isMicRecording) return;

            try
            {
                string[] devices = Microphone.devices;
                if (devices != null && devices.Length > 0 && !string.IsNullOrEmpty(devices[0]))
                {
                    _activeMicDevice = devices[0];
                    _micCaptureClip = Microphone.Start(_activeMicDevice, true, 1, SampleRate);
                    _lastMicSamplePos = 0;
                    _isMicRecording = _micCaptureClip != null;
                }
                else
                {
                    _activeMicDevice = null;
                    _micCaptureClip = null;
                    _isMicRecording = false;
                }
            }
            catch (Exception)
            {
                // Gracefully handle PCs or headless runners without a microphone
                _activeMicDevice = null;
                _micCaptureClip = null;
                _isMicRecording = false;
            }
        }

        private void StopMicrophoneCaptureSafe()
        {
            if (!_isMicRecording) return;
            try
            {
                if (!string.IsNullOrEmpty(_activeMicDevice) && Microphone.IsRecording(_activeMicDevice))
                {
                    Microphone.End(_activeMicDevice);
                }
            }
            catch (Exception)
            {
                // Ignore device release exceptions
            }
            _isMicRecording = false;
            _lastMicSamplePos = 0;
        }

        private void CaptureAndStreamMicrophoneChunks()
        {
            bool capturedHardwareSamples = false;

            if (_isMicRecording && _micCaptureClip != null && !string.IsNullOrEmpty(_activeMicDevice))
            {
                try
                {
                    int currentPos = Microphone.GetPosition(_activeMicDevice);
                    if (currentPos >= 0)
                    {
                        int available = currentPos - _lastMicSamplePos;
                        if (available < 0)
                        {
                            available += SampleRate;
                        }

                        int chunksProcessed = 0;
                        while (available >= ChunkSamples && chunksProcessed < 3)
                        {
                            ReadHardwareMicChunk(_lastMicSamplePos, _captureFloatScratch);
                            _lastMicSamplePos = (_lastMicSamplePos + ChunkSamples) % SampleRate;
                            available -= ChunkSamples;
                            chunksProcessed++;
                            ProcessAndSendPcmChunk(_captureFloatScratch);
                            capturedHardwareSamples = true;
                        }
                    }
                }
                catch (Exception)
                {
                    _isMicRecording = false;
                }
            }

            // If no physical microphone is attached (or hardware mic returned 0 pos), generate a realistic 40ms speech-formant test signal while holding [T]
            if (!capturedHardwareSamples && (!_isMicRecording || _micCaptureClip == null))
            {
                _fallbackChunkTimer += Time.unscaledDeltaTime;
                while (_fallbackChunkTimer >= 0.040f)
                {
                    _fallbackChunkTimer -= 0.040f;
                    GenerateSyntheticVoiceFormantChunk(_captureFloatScratch);
                    ProcessAndSendPcmChunk(_captureFloatScratch);
                }
            }
        }

        private void ReadHardwareMicChunk(int startPos, float[] dest)
        {
            if (startPos + ChunkSamples <= SampleRate)
            {
                _micCaptureClip.GetData(dest, startPos);
            }
            else
            {
                int firstPart = SampleRate - startPos;
                int secondPart = ChunkSamples - firstPart;
                float[] temp1 = new float[firstPart];
                float[] temp2 = new float[secondPart];
                _micCaptureClip.GetData(temp1, startPos);
                _micCaptureClip.GetData(temp2, 0);
                Array.Copy(temp1, 0, dest, 0, firstPart);
                Array.Copy(temp2, 0, dest, firstPart, secondPart);
            }
        }

        private void GenerateSyntheticVoiceFormantChunk(float[] dest)
        {
            float dt = 1.0f / SampleRate;
            float cadence = 0.55f + 0.45f * Mathf.Sin(Time.unscaledTime * 6.5f);
            for (int i = 0; i < ChunkSamples; i++)
            {
                _fallbackSpeechPhase += dt;
                float f0 = 135f + 18f * Mathf.Sin(_fallbackSpeechPhase * 4.2f);
                float s = 0.45f * Mathf.Sin(_fallbackSpeechPhase * f0 * Mathf.PI * 2f)
                        + 0.30f * Mathf.Sin(_fallbackSpeechPhase * f0 * 2f * Mathf.PI * 2f)
                        + 0.15f * Mathf.Sin(_fallbackSpeechPhase * 880f * Mathf.PI * 2f);
                dest[i] = s * cadence * 0.38f;
            }
        }

        private void ProcessAndSendPcmChunk(float[] pcmSamples)
        {
            float sumSq = 0f;
            float peak = 0f;

            for (int i = 0; i < ChunkSamples; i++)
            {
                float raw = pcmSamples[i];
                float absRaw = Mathf.Abs(raw);

                // Soft-knee noise gate to strip wind/hiss below threshold
                float gateFactor = absRaw < _noiseGateThreshold
                    ? (absRaw / Mathf.Max(0.0001f, _noiseGateThreshold)) * 0.25f
                    : 1.0f;

                float amplified = raw * gateFactor * _preAmpGain;

                // Soft-knee saturation clipper: x / (1 + |x|) * 1.25 clamped to [-1, 1]
                float shaped = Mathf.Clamp((amplified / (1f + Mathf.Abs(amplified) * 0.45f)), -1.0f, 1.0f);
                pcmSamples[i] = shaped;

                float absShaped = Mathf.Abs(shaped);
                sumSq += shaped * shaped;
                if (absShaped > peak) peak = absShaped;

                // ITU-T G.711 mu-Law 8-bit encoding
                _ulawPacketScratch[i] = EncodeMuLawSample(shaped);
            }

            float rms = Mathf.Sqrt(sumSq / ChunkSamples);
            float level01 = Mathf.Clamp01(Mathf.Max(rms * 3.2f, peak * 1.15f));
            CurrentMicLevel01 = Mathf.Lerp(CurrentMicLevel01, Mathf.Max(0.14f, level01), 0.55f);

            if (IsSpawned && IsOwner)
            {
                VoiceLevelByteNetVar.Value = (byte)Mathf.Clamp(Mathf.RoundToInt(CurrentMicLevel01 * 255f), 0, 255);
                SubmitVoicePacketServerRpc(_ulawPacketScratch);
            }
            else if (!IsSpawned)
            {
                EmitProximityVoiceStimulusToZombies(GetMouthWorldPosition(), level01);
            }
        }

        private void EmitProximityVoiceStimulusToZombies(Vector3 speakerPos, float strength01)
        {
            if (strength01 < 0.08f) return;
            float now = Time.unscaledTime;
            if (now - _lastZombieVoiceNoiseTime < 0.25f) return;
            _lastZombieVoiceNoiseTime = now;

            float radius = Mathf.Lerp(16.0f, 34.0f, Mathf.Clamp01(strength01));
            Scorched.AI.PveZombieNoiseBus.EmitNoise(speakerPos, radius);
        }

        /// <summary>
        /// Standard ITU-T G.711 mu-Law encoder: compresses a 32-bit float [-1.0..+1.0] into 1 byte.
        /// </summary>
        public static byte EncodeMuLawSample(float sample)
        {
            const int BIAS = 0x84; // 132
            const int CLIP = 32635;

            int pcm = Mathf.RoundToInt(Mathf.Clamp(sample, -1.0f, 1.0f) * 32767f);
            int sign = (pcm >> 8) & 0x80;
            if (sign != 0)
            {
                pcm = -pcm;
            }
            if (pcm > CLIP)
            {
                pcm = CLIP;
            }
            pcm += BIAS;

            int exponent = 7;
            for (int expMask = 0x4000; (pcm & expMask) == 0 && exponent > 0; exponent--, expMask >>= 1)
            {
            }

            int mantissa = (pcm >> (exponent + 3)) & 0x0F;
            byte ulawByte = (byte)(~(sign | (exponent << 4) | mantissa));
            return ulawByte;
        }

        /// <summary>
        /// Standard ITU-T G.711 mu-Law decoder: expands 1 byte back to normalized float [-1.0..+1.0].
        /// </summary>
        public static float DecodeMuLawSample(byte ulawByte)
        {
            return MuLawDecodeTable[ulawByte];
        }

        private static float[] BuildMuLawDecodeTable()
        {
            var table = new float[256];
            for (int i = 0; i < 256; i++)
            {
                int ulaw = ~i;
                int sign = ulaw & 0x80;
                int exponent = (ulaw >> 4) & 0x07;
                int mantissa = ulaw & 0x0F;
                int sample = (((mantissa << 3) + 0x84) << exponent) - 0x84;
                if (sign != 0) sample = -sample;
                table[i] = Mathf.Clamp(sample / 32768f, -1.0f, 1.0f);
            }
            return table;
        }

        [Rpc(SendTo.Server, Delivery = RpcDelivery.Unreliable)]
        private void SubmitVoicePacketServerRpc(byte[] ulawPayload)
        {
            if (ulawPayload == null || ulawPayload.Length == 0 || NetworkManager == null)
            {
                return;
            }

            Vector3 speakerPos = GetMouthWorldPosition();

            // Zombies hear live proximity voice speech on the authoritative server (even in Solo play or when teammates are far)
            float peakSample = 0f;
            for (int i = 0; i < ulawPayload.Length; i++)
            {
                float s = Mathf.Abs(DecodeMuLawSample(ulawPayload[i]));
                if (s > peakSample) peakSample = s;
            }
            EmitProximityVoiceStimulusToZombies(speakerPos, peakSample);

            float maxDistSq = ServerCullDistance * ServerCullDistance;
            int targetCount = 0;

            for (int i = 0; i < _allInstances.Count; i++)
            {
                var listener = _allInstances[i];
                if (listener == null || !listener.IsSpawned) continue;
                if (listener.OwnerClientId == OwnerClientId) continue;
                if (listener.IsVoiceDeafenedNetVar.Value) continue;

                float distSq = (listener.GetMouthWorldPosition() - speakerPos).sqrMagnitude;
                if (distSq <= maxDistSq && targetCount < _targetClientIdsScratch.Length)
                {
                    _targetClientIdsScratch[targetCount++] = listener.OwnerClientId;
                }
            }

            if (targetCount == 0)
            {
                return;
            }

            ulong[] targets = new ulong[targetCount];
            Array.Copy(_targetClientIdsScratch, targets, targetCount);

            ReceiveVoicePacketClientRpc(
                ulawPayload,
                RpcTarget.Group(targets, RpcTargetUse.Temp));
        }

        [Rpc(SendTo.SpecifiedInParams, Delivery = RpcDelivery.Unreliable)]
        private void ReceiveVoicePacketClientRpc(byte[] ulawPayload, RpcParams rpcParams = default)
        {
            if (!IsProximityChatEnabled || IsOwner || ulawPayload == null || ulawPayload.Length == 0)
            {
                return;
            }

            if (_streamingPlaybackClip == null || _voiceAudioSource == null || !_voiceAudioSource.isPlaying)
            {
                StartRemoteStreamingPlayback();
            }

            _lastPacketReceiveTime = Time.unscaledTime;
            EnqueueDecodedSamples(ulawPayload, ulawPayload.Length);
        }
        #endregion

        #region Phase 3: Real-Time "Empty Room Without Furniture" Acoustic Physics & Wall Occlusion
        public Vector3 GetMouthWorldPosition()
        {
            if (_voiceEmitterTransform != null)
            {
                return _voiceEmitterTransform.position;
            }
            return transform.position + new Vector3(0f, 1.62f, 0.10f);
        }

        /// <summary>
        /// Runs at 15 Hz (0.066s interval) to update:
        /// 1. Indoor Enclosure Probe (ShadeZoneBuilding containment + 5 architectural raycast probes).
        /// 2. Custom "Empty Room Without Furniture" AudioReverbFilter parameters (+350 mB early wall slapback).
        /// 3. Raycast Wall / 2nd-Floor Ceiling Slab Occlusion & Monsoon Floodwater Submersion on AudioLowPassFilter.
        /// </summary>
        public void UpdateVoiceAcoustics()
        {
            EnsureVoiceEmitterAndDspChain();

            Vector3 speakerMouthPos = GetMouthWorldPosition();
            Transform listenerTransform = ResolveListenerTransform();
            Vector3 listenerPos = listenerTransform != null ? listenerTransform.position : speakerMouthPos;

            float distToListener = Vector3.Distance(speakerMouthPos, listenerPos);

            // Only run raycast acoustics for the local player or remote speakers within 30m
            bool isLocalOwner = IsOwner || (!IsSpawned && LocalInstance == this);
            if (!isLocalOwner && distToListener > 30.0f)
            {
                return;
            }

            // 1. Indoor Enclosure Probe (0.0 = Open Outdoor Street, 1.0 = Enclosed Concrete/Brick Room)
            float targetEnclosure = MeasureIndoorEnclosureFactor(speakerMouthPos);
            CurrentIndoorEnclosure01 = Mathf.MoveTowards(CurrentIndoorEnclosure01, targetEnclosure, 0.35f);

            // 2. Apply "Empty Room Without Furniture" AudioReverbFilter parameters
            ApplyIndoorReverbParameters(CurrentIndoorEnclosure01);

            // 3. Real-Time Wall, 2nd-Floor Ceiling & Floodwater Occlusion (AudioLowPassFilter)
            ComputeAndApplyWallAndWaterOcclusion(speakerMouthPos, listenerPos, distToListener);
        }

        public float MeasureIndoorEnclosureFactor(Vector3 probeWorldPos)
        {
            return ProbeIndoorEnclosureFactor(probeWorldPos);
        }

        /// <summary>
        /// Evaluates how enclosed a world-space point is inside an architectural structure
        /// (0.0 = open outdoor terrain/sky, 1.0 = enclosed interior with ceiling and concrete/brick walls).
        /// </summary>
        public static float ProbeIndoorEnclosureFactor(Vector3 probeWorldPos)
        {
            if (!Physics.queriesHitBackfaces)
            {
                Physics.queriesHitBackfaces = true;
            }

            float shadeEnclosure = 0f;
            var shades = ShadeZoneBuilding.AllShades;
            for (int i = 0; i < shades.Count; i++)
            {
                ShadeZoneBuilding b = shades[i];
                if (b != null && !b.IsDestroyed && b.ContainsWorldPoint(probeWorldPos))
                {
                    shadeEnclosure = b.VerifyOverheadCover(probeWorldPos) ? 0.92f : 0.65f;
                    break;
                }
            }

            // 5 short architectural probe raycasts: Up (9m) and 4 horizontal cardinal directions (7m)
            int envMask = ~((1 << 2) | (1 << 3) | (1 << 8) | (1 << 9));
            int wallHits = 0;
            bool hasCeiling = false;

            if (Physics.Raycast(probeWorldPos, Vector3.up, out RaycastHit upHit, 9.0f, envMask, QueryTriggerInteraction.Ignore))
            {
                if (!(upHit.collider is TerrainCollider) && !IsCharacterCollider(upHit.collider))
                {
                    hasCeiling = true;
                }
            }

            Vector3[] horizDirs = { Vector3.forward, Vector3.back, Vector3.left, Vector3.right };
            for (int i = 0; i < horizDirs.Length; i++)
            {
                if (Physics.Raycast(probeWorldPos, horizDirs[i], out RaycastHit hHit, 7.0f, envMask, QueryTriggerInteraction.Ignore))
                {
                    if (!(hHit.collider is TerrainCollider) && !IsCharacterCollider(hHit.collider))
                    {
                        wallHits++;
                    }
                }
            }

            float rayEnclosure = 0f;
            if (hasCeiling)
            {
                rayEnclosure = 0.45f + (wallHits * 0.1375f);
            }
            else if (wallHits >= 3)
            {
                rayEnclosure = 0.42f;
            }

            return Mathf.Clamp01(Mathf.Max(shadeEnclosure, rayEnclosure));
        }

        public void ApplyIndoorReverbParameters(float indoorEnclosureFactor)
        {
            ApplyConcreteRoomReverb(_reverbFilter, indoorEnclosureFactor, false);
        }

        /// <summary>
        /// Configures concrete/brick interior room reverb proportionally to structural enclosure.
        /// When disableWhenOutdoor is true, completely disables the filter outside for zero dry coloration.
        /// When preserveDialogueClarity is true, tightens decay and tail levels so chest walkie-talkie lore stays crisp indoors.
        /// </summary>
        public static void ApplyConcreteRoomReverb(
            AudioReverbFilter reverbFilter,
            float indoorEnclosureFactor,
            bool disableWhenOutdoor = false,
            bool preserveDialogueClarity = false)
        {
            if (reverbFilter == null) return;

            float f = Mathf.Clamp01(indoorEnclosureFactor);
            reverbFilter.reverbPreset = AudioReverbPreset.User;

            if (f > 0.1f)
            {
                if (!reverbFilter.enabled) reverbFilter.enabled = true;
                if (preserveDialogueClarity)
                {
                    reverbFilter.dryLevel = 0f;
                    reverbFilter.room = Mathf.Lerp(-10000f, -1100f, f);
                    reverbFilter.roomHF = Mathf.Lerp(-4000f, -200f, f);
                    reverbFilter.decayTime = Mathf.Lerp(0.12f, 0.52f, f);
                    reverbFilter.decayHFRatio = Mathf.Lerp(0.50f, 0.92f, f);
                    reverbFilter.reflectionsLevel = Mathf.Lerp(-10000f, -180f, f);
                    reverbFilter.reflectionsDelay = 0.009f;
                    reverbFilter.reverbLevel = Mathf.Lerp(-10000f, -260f, f);
                    reverbFilter.reverbDelay = 0.020f;
                }
                else
                {
                    reverbFilter.dryLevel = Mathf.Lerp(0f, -150f, f);
                    reverbFilter.room = Mathf.Lerp(-10000f, -350f, f);
                    reverbFilter.roomHF = Mathf.Lerp(-4000f, -100f, f);
                    reverbFilter.decayTime = Mathf.Lerp(0.15f, 1.85f, f);
                    reverbFilter.decayHFRatio = Mathf.Lerp(0.50f, 1.25f, f);
                    reverbFilter.reflectionsLevel = Mathf.Lerp(-10000f, 350f, f);
                    reverbFilter.reflectionsDelay = 0.011f;
                    reverbFilter.reverbLevel = Mathf.Lerp(-10000f, 420f, f);
                    reverbFilter.reverbDelay = 0.028f;
                }
                reverbFilter.diffusion = 78.0f;
                reverbFilter.density = 100.0f;
            }
            else
            {
                reverbFilter.dryLevel = 0f;
                reverbFilter.room = -10000f;
                reverbFilter.roomHF = -4000f;
                reverbFilter.decayTime = 0.15f;
                reverbFilter.decayHFRatio = 0.50f;
                reverbFilter.reflectionsLevel = -10000f;
                reverbFilter.reflectionsDelay = 0.011f;
                reverbFilter.reverbLevel = -10000f;
                reverbFilter.reverbDelay = 0.028f;
                reverbFilter.diffusion = 78.0f;
                reverbFilter.density = 100.0f;
                if (disableWhenOutdoor && reverbFilter.enabled) reverbFilter.enabled = false;
            }
        }

        private void ComputeAndApplyWallAndWaterOcclusion(Vector3 speakerMouthPos, Vector3 listenerPos, float distance)
        {
            if (_lowPassFilter == null || _voiceAudioSource == null) return;

            int wallHits = 0;
            Vector3 delta = listenerPos - speakerMouthPos;
            float rayLen = delta.magnitude;

            if (rayLen > 0.25f)
            {
                int envMask = ~((1 << 2) | (1 << 3) | (1 << 8) | (1 << 9));
                int hitCount = Physics.RaycastNonAlloc(
                    speakerMouthPos,
                    delta / rayLen,
                    _occlusionHitsScratch,
                    rayLen,
                    envMask,
                    QueryTriggerInteraction.Ignore);

                for (int i = 0; i < hitCount; i++)
                {
                    Collider col = _occlusionHitsScratch[i].collider;
                    if (col == null || col.isTrigger) continue;
                    if (IsCharacterCollider(col)) continue;
                    wallHits++;
                }
            }

            CurrentWallOcclusionCount = wallHits;

            float targetCutoff;
            float volumeMult;

            if (wallHits == 0)
            {
                // 0 Walls (Direct Line of Sight): natural air absorption over distance
                targetCutoff = Mathf.Lerp(22000f, 7500f, Mathf.Clamp01(distance / MaxVoiceDistance));
                volumeMult = 1.0f;
            }
            else if (wallHits == 1)
            {
                // 1 Wall / 2nd-Floor Slab Between Players
                targetCutoff = 1650f;
                volumeMult = 0.68f;
            }
            else
            {
                // 2+ Walls Between Players
                targetCutoff = 820f;
                volumeMult = 0.42f;
            }

            // Monsoon Deluge Floodwater Submersion Check
            float floodY = MonsoonDelugeController.CurrentFloodWaterY;
            bool submerged = floodY > speakerMouthPos.y || floodY > listenerPos.y;
            IsSubmergedMuffled = submerged;
            if (submerged)
            {
                targetCutoff = 380f;
                volumeMult = Mathf.Min(volumeMult, 0.48f);
            }

            CurrentLowPassCutoffHz = targetCutoff;
            CurrentOcclusionVolumeMultiplier = volumeMult;

            _lowPassFilter.cutoffFrequency = targetCutoff;
            _voiceAudioSource.volume = IsProximityChatEnabled ? (volumeMult * Scorched.Settings.ScorchedSettingsManager.VoiceVolume) : 0f;
        }

        private static Transform ResolveListenerTransform()
        {
            if (Camera.main != null) return Camera.main.transform;
            var listener = FindFirstObjectByType<AudioListener>();
            if (listener != null) return listener.transform;
            if (LocalInstance != null) return LocalInstance.transform;
            return null;
        }

        private static bool IsCharacterCollider(Collider col)
        {
            if (col == null) return false;
            if (col is CharacterController) return true;
            if (col.GetComponentInParent<ScorchedProximityVoiceChat>() != null) return true;
            return false;
        }
        #endregion

        #region Phase 4: 3D Overhead Speaking Indicator Billboard
        private void EnsureOverheadSpeakingIndicator()
        {
            if (_overheadCanvasRoot != null) return;

            Transform existing = transform.Find("OverheadVoiceIndicatorCanvas");
            if (existing != null)
            {
                _overheadCanvasRoot = existing.gameObject;
                _overheadMicIcon = existing.Find("MicIcon")?.GetComponent<Image>();
                _overheadPulseRing = existing.Find("PulseRing")?.GetComponent<Image>();
                return;
            }

            _overheadCanvasRoot = new GameObject("OverheadVoiceIndicatorCanvas", typeof(RectTransform), typeof(Canvas));
            _overheadCanvasRoot.transform.SetParent(transform, false);
            _overheadCanvasRoot.transform.localPosition = new Vector3(0f, 2.24f, 0f);
            _overheadCanvasRoot.transform.localScale = Vector3.one * 0.0085f;

            var canvas = _overheadCanvasRoot.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 25;

            var rootRect = _overheadCanvasRoot.GetComponent<RectTransform>();
            rootRect.sizeDelta = new Vector2(44f, 44f);

            var pulseGo = new GameObject("PulseRing", typeof(RectTransform), typeof(Image));
            pulseGo.transform.SetParent(_overheadCanvasRoot.transform, false);
            var pulseRect = pulseGo.GetComponent<RectTransform>();
            pulseRect.anchorMin = new Vector2(0.5f, 0.5f);
            pulseRect.anchorMax = new Vector2(0.5f, 0.5f);
            pulseRect.sizeDelta = new Vector2(40f, 40f);
            _overheadPulseRing = pulseGo.GetComponent<Image>();
            _overheadPulseRing.color = new Color(0.08f, 0.10f, 0.13f, 0.82f);
            _overheadPulseRing.raycastTarget = false;

            var iconGo = new GameObject("MicIcon", typeof(RectTransform), typeof(Image));
            iconGo.transform.SetParent(_overheadCanvasRoot.transform, false);
            var iconRect = iconGo.GetComponent<RectTransform>();
            iconRect.anchorMin = new Vector2(0.5f, 0.5f);
            iconRect.anchorMax = new Vector2(0.5f, 0.5f);
            iconRect.sizeDelta = new Vector2(30f, 30f);
            _overheadMicIcon = iconGo.GetComponent<Image>();
            _overheadMicIcon.sprite = LoadVoiceHudSprite("icon_mic_transmitting");
            _overheadMicIcon.preserveAspect = true;
            _overheadMicIcon.color = new Color(1.0f, 0.72f, 0.18f, 1f);
            _overheadMicIcon.raycastTarget = false;

            _overheadCanvasRoot.SetActive(false);
        }

        private void UpdateOverheadSpeakingIndicator()
        {
            if (_overheadCanvasRoot == null) return;

            bool isRemote = !IsOwner && LocalInstance != this;
            bool isSpeaking = IsSpeakingNetVar.Value || IsTransmitting;
            Transform cam = ResolveListenerTransform();
            float dist = cam != null ? Vector3.Distance(transform.position, cam.position) : 0f;

            bool show = isRemote && IsProximityChatEnabled && isSpeaking && dist <= MaxVoiceDistance;
            if (_overheadCanvasRoot.activeSelf != show)
            {
                _overheadCanvasRoot.SetActive(show);
            }

            if (!show) return;

            if (cam != null)
            {
                Vector3 lookDir = _overheadCanvasRoot.transform.position - cam.position;
                if (lookDir.sqrMagnitude > 0.001f)
                {
                    _overheadCanvasRoot.transform.rotation = Quaternion.LookRotation(lookDir.normalized, Vector3.up);
                }
            }

            if (_overheadMicIcon != null)
            {
                if (_overheadMicIcon.sprite == null)
                {
                    _overheadMicIcon.sprite = LoadVoiceHudSprite("icon_mic_transmitting");
                }
                float pulse = 1.0f + 0.16f * Mathf.Sin(Time.unscaledTime * 11f) + CurrentMicLevel01 * 0.22f;
                _overheadMicIcon.rectTransform.localScale = Vector3.one * pulse;
                _overheadMicIcon.color = CurrentIndoorEnclosure01 > 0.25f
                    ? new Color(0.36f, 0.88f, 0.90f, 1f)
                    : new Color(1.00f, 0.72f, 0.18f, 1f);
            }
        }

        public static Sprite LoadVoiceHudSprite(string iconName)
        {
            Sprite s = Resources.Load<Sprite>($"UI/ScorchedVoiceHUD/{iconName}");
            if (s != null) return s;
#if UNITY_EDITOR
            s = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>($"Assets/UI/ScorchedVoiceHUD/{iconName}.png");
#endif
            return s;
        }
        #endregion

        #region Tactical Radio Click Synthesis
        private void EnsureTacticalClickAudio()
        {
            if (_uiClickSource != null) return;
            _uiClickSource = gameObject.AddComponent<AudioSource>();
            _uiClickSource.playOnAwake = false;
            _uiClickSource.spatialBlend = 0f;
            _uiClickSource.volume = 0.28f;

            _clickOnClip = CreateTacticalClickClip(true);
            _clickOffClip = CreateTacticalClickClip(false);
        }

        private void PlayTacticalToggleClick(bool enabled)
        {
            EnsureTacticalClickAudio();
            if (_uiClickSource == null) return;
            AudioClip clip = enabled ? _clickOnClip : _clickOffClip;
            if (clip != null)
            {
                _uiClickSource.PlayOneShot(clip, 0.28f);
            }
        }

        private static AudioClip CreateTacticalClickClip(bool highPitch)
        {
            const int sr = 16000;
            const int samples = 960; // 60ms tactical double-pip
            float[] buf = new float[samples];
            float f1 = highPitch ? 1180f : 720f;
            float f2 = highPitch ? 1640f : 520f;

            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)sr;
                float env = i < 420
                    ? Mathf.Exp(-t * 65f)
                    : Mathf.Exp(-(t - 0.026f) * 65f);
                float freq = i < 420 ? f1 : f2;
                buf[i] = Mathf.Sin(t * freq * Mathf.PI * 2f) * env * 0.45f;
            }

            AudioClip clip = AudioClip.Create(highPitch ? "VoiceToggleOn" : "VoiceToggleOff", samples, 1, sr, false);
            clip.SetData(buf, 0);
            return clip;
        }
        #endregion
    }
}

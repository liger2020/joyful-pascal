using System;
using System.Collections.Generic;
using System.Text;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using UnityEngine;
using UnityEngine.Networking;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Voice
{
    /// <summary>
    /// Coordinates desktop TTS playback and real-time avatar lip-sync across local loopback
    /// Kokoro (EN), VOICEVOX (JA with mora phoneme timeline), and pitch-tuned Windows SAPI 5 fallback,
    /// honoring Fullscreen DND suppression.
    /// </summary>
    public sealed class DesktopVoiceManager : ICompanionModule
    {
        private enum NeuralPipelineStage
        {
            None = 0,
            KokoroSpeech = 1,
            VoiceVoxSpeakers = 2,
            VoiceVoxAudioQuery = 3,
            VoiceVoxSynthesis = 4
        }

        private sealed class NullVoiceProvider : IVoiceProvider
        {
            public bool IsSpeaking => false;
            public string ActiveVoiceName => string.Empty;
            public void Speak(string text, float rate, float volume) { }
            public void Stop() { }
            public void Dispose() { }
        }

        private const string TestVoiceSampleText =
            "Hello! My voice settings are active and ready to assist you.";
        private const string TestVoiceSampleJapanese =
            "こんにちは。司波深雪です。本日もよろしくお願いいたします。";
        private const float SapiCadenceStepSeconds = 0.115f;
        private const int NeuralRequestTimeoutSeconds = 15;
        public const float PreUtteranceBreathSeconds = 0.18f;

        private static readonly string[] VisemeCycle = { "aa", "ih", "ou", "ee", "oh" };

        private readonly IVoiceProvider _voiceProvider;
        private readonly bool _ownsVoiceProvider;
        private readonly AudioSource _injectedAudioSource;
        private IVoiceSidecarManager _sidecarManager;

        private CompanionEventBus _eventBus;
        private MiyukiUnityBridge _bridge;
        private AudioSource _audioSource;
        private bool _initialized;

        private bool _ttsEnabled = true;
        private float _speechRate = 1.04f;
        private float _volume = 0.90f;
        private bool _neuralTtsEnabled;
        private string _neuralTtsUrl = DesktopSettingsDto.DefaultNeuralTtsUrl;
        private VoiceLanguage _voiceLanguage = VoiceLanguage.English;
        private string _englishVoicePreset = VoiceProsodyMapper.DefaultEnglishPreset;
        private string _japaneseVoicePreset = VoiceProsodyMapper.DefaultJapanesePreset;
        private bool _emotionProsodyEnabled = true;
        private bool _autoManageVoiceEngines = true;
        private string _voiceVoxUrl = DesktopSettingsDto.DefaultVoiceVoxUrl;
        private bool _isDndSuppressed;

        private bool _isSapiActive;
        private bool _isNeuralAudioActive;
        private bool _currentSpeechIsAmbient;
        private bool _isSpatialAsmrMode;
        private GameObject _voiceEmitterGo;
        private MiyukiBinauralAsmrFilter _binauralFilter;
        private MiyukiRoomAcousticsFilter _roomAcousticsFilter;
        private RoomAcousticProfile _activeRoomAcousticsProfile = RoomAcousticProfile.DryOff;
        private float _cadenceTimer;
        private float _sapiElapsed;
        private float _preUtteranceBreathRemaining;
        private bool _preUtteranceStartedAudio;
        private bool _ownsActiveAudioClip;
        private bool _lastPlaybackUsedBundledClip;
        private bool _lastPlaybackUsedSapiFallback;
        private string _lastBundledLineId = string.Empty;
        private readonly List<string> _vowelCadence = new List<string>(32);
        private readonly List<CoarticulationCue> _coarticulationCues = new List<CoarticulationCue>(160);
        private readonly Queue<SpeechQueueItem> _speechQueue = new Queue<SpeechQueueItem>();
        private PrefetchedSpeechClip _prefetch;
        private long _queueGeneration;

        private sealed class SpeechQueueItem
        {
            public string Text;
            public string Emotion;
            public bool IsAmbient;
            public string SpokenJapaneseText;
            public string CuratedLineId;
            public string VoicePresetOverride;
            public VoiceLanguage? LanguageOverride;
            public bool HasRateOverride;
            public float ArticulationBoost = 1.0f;
            public float Rate;
            public float Volume;
        }

        private float _activeArticulationBoost = 1.0f;

        private sealed class PrefetchedSpeechClip
        {
            public SpeechQueueItem Item;
            public UnityWebRequest Request;
            public UnityWebRequestAsyncOperation Op;
            public NeuralPipelineStage Stage;
            public int SpeakerId;
            public PhonemeVisemeTimeline PhonemeTimeline;
            public AudioClip Clip;
            public float[] Samples;
            public int Channels;
            public bool IsReady;
            public bool Failed;
            public bool IsVoiceVox;
            public long QueueGeneration;
        }

        private NeuralPipelineStage _pendingStage;
        private UnityWebRequest _pendingWebRequest;
        private UnityWebRequestAsyncOperation _pendingOp;
        private long _requestGeneration;
        private long _pendingGeneration;
        private string _pendingSpokenText;
        private string _pendingSapiFallbackText;
        private string _pendingEmotion = "neutral";
        private string _pendingVoicePreset;
        private float _pendingRate;
        private float _pendingVolume;
        private int _pendingSpeakerId;
        private PhonemeVisemeTimeline _pendingPhonemeTimeline;
        public string LastKokoroPayloadJson { get; private set; }

        private IReadOnlyList<VoiceVoxSpeakerEntry> _cachedSpeakers;
        private string _cachedSpeakersBaseUrl;

        private AudioClip _activeAudioClip;
        private float[] _activeClipSamples;
        private int _activeChannels;
        private int _activeSampleRate = 24000;
        private float _prevAcousticRms;
        private string _activeSpeechEmotion = "neutral";
        private bool _sawNonZeroSapiViseme;
        private PhonemeVisemeTimeline _activePhonemeTimeline;

        private bool _hasCompanionMoodProsody;
        private float _companionMoodRateMultiplier = 1.0f;
        private float _companionMoodPitchMultiplier = 1.0f;
        private string _companionMoodEmotionHint = "neutral";

        public string ModuleId => nameof(DesktopVoiceManager);
        public float ActiveMoodRateMultiplier => _hasCompanionMoodProsody ? _companionMoodRateMultiplier : 1.0f;
        public float ActiveMoodPitchMultiplier => _hasCompanionMoodProsody ? _companionMoodPitchMultiplier : 1.0f;
        public string ActiveMoodEmotionHint => _hasCompanionMoodProsody ? _companionMoodEmotionHint : "neutral";

        /// <summary>
        /// Routes living companion Mood + Energy into subtle voice prosody modulation,
        /// strictly clamped to [0.90, 1.08] rate and [0.95, 1.06] pitch multipliers.
        /// </summary>
        public void SetCompanionMoodProsody(CompanionMoodKind mood, float energy01)
        {
            CompanionVoiceProsodyModifiers mod = VoiceProsodyMapper.ComputeCompanionMoodProsody(mood, energy01);
            _companionMoodRateMultiplier = Mathf.Clamp(
                mod.RateMultiplier,
                CircadianRoutineSchedule.MinProsodyRateMultiplier,
                CircadianRoutineSchedule.MaxProsodyRateMultiplier);
            _companionMoodPitchMultiplier = Mathf.Clamp(
                mod.PitchMultiplier,
                CircadianRoutineSchedule.MinProsodyPitchMultiplier,
                CircadianRoutineSchedule.MaxProsodyPitchMultiplier);
            _companionMoodEmotionHint = EmotionGestureParser.NormalizeEmotion(mod.EmotionHint);
            _hasCompanionMoodProsody = true;
        }

        public bool IsSpeaking => _isSapiActive || _isNeuralAudioActive || _pendingWebRequest != null || _speechQueue.Count > 0;
        public bool IsTtsEnabled => _ttsEnabled;
        public bool IsNeuralTtsEnabled => _neuralTtsEnabled;
        public VoiceLanguage ActiveLanguage => _voiceLanguage;
        public float SpeechRate => _speechRate;
        public float Volume => _volume;
        public string ActiveVoiceName => _voiceProvider != null ? _voiceProvider.ActiveVoiceName : string.Empty;
        public AudioClip ActiveAudioClip => _activeAudioClip;
        public AudioSource VoiceAudioSource => _audioSource;
        public bool IsSpatialAsmrMode => _isSpatialAsmrMode;
        public PhonemeVisemeTimeline ActivePhonemeTimeline => _activePhonemeTimeline;
        public MiyukiBinauralAsmrFilter BinauralFilter => _binauralFilter;
        public bool IsInPreUtteranceBreath => _isNeuralAudioActive && _preUtteranceBreathRemaining > 0f;
        public float PreUtteranceBreathRemaining => _preUtteranceBreathRemaining;
        public bool LastPlaybackUsedBundledClip => _lastPlaybackUsedBundledClip;
        public bool LastPlaybackUsedSapiFallback => _lastPlaybackUsedSapiFallback;
        public string LastBundledLineId => _lastBundledLineId;

        public DesktopVoiceManager(
            IVoiceProvider voiceProvider = null,
            AudioSource audioSource = null,
            CompanionSettingsDto companionSettings = null,
            DesktopSettingsDto desktopSettings = null,
            IVoiceSidecarManager sidecarManager = null)
        {
            _ownsVoiceProvider = voiceProvider == null;
            _voiceProvider = voiceProvider ?? new NullVoiceProvider();
            _injectedAudioSource = audioSource;
            _audioSource = audioSource;
            _sidecarManager = sidecarManager;

            UpdateSettings(companionSettings, desktopSettings);
        }

        public void Initialize(CompanionContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            _eventBus = context.EventBus;
            _bridge = context.Bridge;

            if (_sidecarManager == null)
            {
                context.TryGetService(out _sidecarManager);
            }

            EnsureAudioSource();
            ConfigureSidecarIfPresent();
            CuratedVoiceCatalog.EnsureManifestLoaded();
            if (Application.isPlaying)
            {
                CuratedVoiceCatalog.PrewarmLanguage(_voiceLanguage);
            }

            _eventBus.Subscribe<CompanionSpeechRequestedEvent>(HandleSpeechRequested);
            _eventBus.Subscribe<FullscreenDndChangedEvent>(HandleFullscreenDndChanged);
            _eventBus.Subscribe<SettingsUpdatedEvent>(HandleSettingsUpdated);
            _initialized = true;

            if (_activeRoomAcousticsProfile.IsActive)
            {
                EnsureBinauralFilterComponent();
                EnsureRoomAcousticsFilterComponent();
                if (_roomAcousticsFilter != null)
                {
                    _roomAcousticsFilter.ApplyProfile(in _activeRoomAcousticsProfile, _isSpatialAsmrMode);
                    _roomAcousticsFilter.enabled = _roomAcousticsFilter.FilterEnabled;
                }
            }
        }

        public void Tick(float deltaTime)
        {
            if (!_initialized) return;
            float dt = Math.Max(0f, deltaTime);

            SyncSpatialAsmrWithCamera();

            if (_pendingWebRequest != null)
            {
                PollPendingNeuralRequest();
            }

            if (_prefetch != null && !_prefetch.IsReady && !_prefetch.Failed)
            {
                PollPrefetchRequest();
            }

            if (_isNeuralAudioActive)
            {
                TickNeuralLipSync(dt);
                return;
            }

            if (_isSapiActive)
            {
                TickSapiLipSync(dt);
            }
        }

        public void Shutdown()
        {
            if (!_initialized) return;
            _initialized = false;

            if (_eventBus != null)
            {
                _eventBus.Unsubscribe<CompanionSpeechRequestedEvent>(HandleSpeechRequested);
                _eventBus.Unsubscribe<FullscreenDndChangedEvent>(HandleFullscreenDndChanged);
                _eventBus.Unsubscribe<SettingsUpdatedEvent>(HandleSettingsUpdated);
            }

            Stop();
            if (_voiceEmitterGo != null)
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(_voiceEmitterGo);
                else UnityEngine.Object.DestroyImmediate(_voiceEmitterGo);
                _voiceEmitterGo = null;
                _binauralFilter = null;
                _roomAcousticsFilter = null;
                if (_injectedAudioSource == null) _audioSource = null;
            }
            if (_ownsVoiceProvider)
            {
                _voiceProvider?.Dispose();
            }
        }

        /// <summary>
        /// Toggles close-mic 3D spatial ASMR audio mode (head-bone anchored 3D AudioSource + breathy prosody).
        /// </summary>
        public void SetSpatialAsmrMode(bool enabled)
        {
            bool changed = _isSpatialAsmrMode != enabled;
            _isSpatialAsmrMode = enabled;
            EnsureAudioSource();
            ApplySpatialAudioSourceSettings();
            if (changed && enabled && _binauralFilter != null)
            {
                _binauralFilter.ResetDspState();
            }

            if (changed)
            {
                _eventBus?.Publish(new AsmrSpatialModeChangedEvent(enabled));
            }
        }

        private void SyncSpatialAsmrWithCamera()
        {
            if (_bridge == null) return;
            bool inAsmrCam = (_bridge.CameraDirector != null && _bridge.CameraDirector.CurrentView == CameraViewAngle.DeskHeadRestAsmr) ||
                             string.Equals(_bridge.CurrentCameraPreset, "Desk Head-Rest ASMR Close-Up", StringComparison.OrdinalIgnoreCase);
            if (inAsmrCam != _isSpatialAsmrMode)
            {
                SetSpatialAsmrMode(inAsmrCam);
            }
        }

        private void ApplySpatialAudioSourceSettings()
        {
            if (_audioSource == null) return;

            if (_voiceEmitterGo != null && _bridge != null)
            {
                Transform anchor = _bridge.HeadBone != null
                    ? _bridge.HeadBone
                    : (_bridge.AvatarRoot != null ? _bridge.AvatarRoot.transform : _bridge.transform);
                if (anchor != null && _voiceEmitterGo.transform.parent != anchor)
                {
                    _voiceEmitterGo.transform.SetParent(anchor, false);
                }
                _voiceEmitterGo.transform.localPosition = _bridge.HeadBone != null
                    ? new Vector3(0f, -0.02f, 0.05f)
                    : new Vector3(0f, 1.38f, 0.05f);
            }

            if (_isSpatialAsmrMode)
            {
                _audioSource.spatialBlend = 1.0f;
                _audioSource.rolloffMode = AudioRolloffMode.Linear;
                _audioSource.minDistance = 0.25f;
                _audioSource.maxDistance = 3.5f;
                _audioSource.spread = 28f;
                _audioSource.dopplerLevel = 0f;
                _audioSource.volume = _volume * 0.78f;
            }
            else
            {
                _audioSource.spatialBlend = 0f;
                _audioSource.spread = 0f;
                _audioSource.volume = _volume;
            }

            EnsureBinauralFilterComponent();
            if (_binauralFilter != null)
            {
                _binauralFilter.FilterEnabled = _isSpatialAsmrMode;
                _binauralFilter.enabled = _isSpatialAsmrMode;
            }
            if (_roomAcousticsFilter != null)
            {
                _roomAcousticsFilter.ApplyProfile(in _activeRoomAcousticsProfile, _isSpatialAsmrMode);
                _roomAcousticsFilter.enabled = _roomAcousticsFilter.FilterEnabled;
            }
        }

        /// <summary>
        /// Feature #16 (C5) / Wave 3.1 Whisper-to-Room Acoustics: configures the managed room-acoustics
        /// DSP filter downstream of MiyukiBinauralAsmrFilter, strictly enforcing the Option 1 ASMR
        /// intimate ceiling so binaural ITD/head-shadow cues remain sharp.
        /// </summary>
        public void ApplyRoomAcousticsProfile(in RoomAcousticProfile profile, bool isAsmrActive)
        {
            _activeRoomAcousticsProfile = profile;
            if (!profile.IsActive)
            {
                if (_roomAcousticsFilter != null)
                {
                    _roomAcousticsFilter.DisableAndClear();
                    _roomAcousticsFilter.enabled = false;
                }
                return;
            }
            if (!_initialized && _injectedAudioSource == null) return;
            EnsureAudioSource();
            EnsureBinauralFilterComponent();
            EnsureRoomAcousticsFilterComponent();
            if (_roomAcousticsFilter != null)
            {
                bool asmr = isAsmrActive || _isSpatialAsmrMode;
                _roomAcousticsFilter.ApplyProfile(in profile, asmr);
                _roomAcousticsFilter.enabled = _roomAcousticsFilter.FilterEnabled;
            }
        }

        public void ClearRoomAcousticsProfile()
        {
            _activeRoomAcousticsProfile = RoomAcousticProfile.DryOff;
            if (_roomAcousticsFilter != null)
            {
                _roomAcousticsFilter.DisableAndClear();
                _roomAcousticsFilter.enabled = false;
            }
        }

        public MiyukiRoomAcousticsFilter RoomAcousticsFilter => _roomAcousticsFilter;

        private void EnsureRoomAcousticsFilterComponent()
        {
            if (_audioSource == null) return;
            if (_roomAcousticsFilter == null || _roomAcousticsFilter.gameObject != _audioSource.gameObject)
            {
                _roomAcousticsFilter = _audioSource.gameObject.GetComponent<MiyukiRoomAcousticsFilter>();
                if (_roomAcousticsFilter == null)
                {
                    _roomAcousticsFilter = _audioSource.gameObject.AddComponent<MiyukiRoomAcousticsFilter>();
                }
            }
        }

        /// <summary>
        /// Feature #17 (C6): Entrains the binaural ASMR filter's breathing-coupled panning rate (Hz).
        /// Values &lt;= 0 restore the default 0.22 Hz breathing rate without spawning an AudioSource during teardown.
        /// </summary>
        public void SetAsmrBreathRateHz(float hz)
        {
            bool resetToDefault = float.IsNaN(hz) || float.IsInfinity(hz) || hz <= 0f;
            if (resetToDefault)
            {
                if (_binauralFilter != null)
                {
                    _binauralFilter.BreathRateHz = MiyukiBinauralAsmrFilter.DefaultBreathRateHz;
                }
                return;
            }

            if (!_initialized && _injectedAudioSource == null) return;
            EnsureAudioSource();
            EnsureBinauralFilterComponent();
            if (_binauralFilter == null) return;
            _binauralFilter.BreathRateHz = Mathf.Clamp(hz, 0.05f, 1.5f);
        }

        private void EnsureBinauralFilterComponent()
        {
            if (_audioSource == null) return;
            if (_binauralFilter == null || _binauralFilter.gameObject != _audioSource.gameObject)
            {
                _binauralFilter = _audioSource.gameObject.GetComponent<MiyukiBinauralAsmrFilter>();
                if (_binauralFilter == null)
                {
                    _binauralFilter = _audioSource.gameObject.AddComponent<MiyukiBinauralAsmrFilter>();
                }
            }
        }

        /// <summary>
        /// Applies updated companion voice settings and desktop bilingual/neural TTS settings.
        /// </summary>
        public void UpdateSettings(CompanionSettingsDto companionSettings, DesktopSettingsDto desktopSettings)
        {
            bool prevTtsEnabled = _ttsEnabled;
            VoiceLanguage prevLanguage = _voiceLanguage;
            string prevNeuralUrl = _neuralTtsUrl;
            string prevVoiceVoxUrl = _voiceVoxUrl;

            if (companionSettings != null)
            {
                _ttsEnabled = companionSettings.ttsEnabled;
                _speechRate = SanitizeFloat(companionSettings.speechRate, 1.04f, 0.5f, 2.0f);
            }

            if (desktopSettings != null)
            {
                _neuralTtsEnabled = desktopSettings.neuralTtsEnabled;
                _neuralTtsUrl = string.IsNullOrWhiteSpace(desktopSettings.neuralTtsUrl)
                    ? DesktopSettingsDto.DefaultNeuralTtsUrl
                    : desktopSettings.neuralTtsUrl.Trim();

                _voiceLanguage = VoiceProsodyMapper.ParseLanguage(desktopSettings.voiceLanguage);
                _englishVoicePreset = VoiceProsodyMapper.NormalizePresetId(VoiceLanguage.English, desktopSettings.englishVoicePreset);
                _japaneseVoicePreset = VoiceProsodyMapper.NormalizePresetId(VoiceLanguage.Japanese, desktopSettings.japaneseVoicePreset);
                _emotionProsodyEnabled = desktopSettings.emotionProsodyEnabled;
                _autoManageVoiceEngines = desktopSettings.autoManageVoiceEngines;

                string nextVoiceVoxUrl = string.IsNullOrWhiteSpace(desktopSettings.voiceVoxUrl)
                    ? DesktopSettingsDto.DefaultVoiceVoxUrl
                    : desktopSettings.voiceVoxUrl.Trim();
                if (!string.Equals(_voiceVoxUrl, nextVoiceVoxUrl, StringComparison.Ordinal))
                {
                    _voiceVoxUrl = nextVoiceVoxUrl;
                    _cachedSpeakers = null;
                    _cachedSpeakersBaseUrl = null;
                }
            }

            if (_audioSource != null)
            {
                _audioSource.volume = _isSpatialAsmrMode ? _volume * 0.78f : _volume;
            }

            bool ttsDisabled = !_ttsEnabled && (prevTtsEnabled || IsSpeaking);
            bool endpointOrLanguageChanged =
                prevLanguage != _voiceLanguage ||
                !string.Equals(prevNeuralUrl, _neuralTtsUrl, StringComparison.Ordinal) ||
                !string.Equals(prevVoiceVoxUrl, _voiceVoxUrl, StringComparison.Ordinal);

            if (ttsDisabled || endpointOrLanguageChanged)
            {
                Stop();
            }

            if (_initialized)
            {
                ConfigureSidecarIfPresent();
            }
        }

        /// <summary>
        /// Sets master speech output volume in [0, 1].
        /// </summary>
        public void SetVolume(float volume01)
        {
            _volume = SanitizeFloat(volume01, 0.90f, 0f, 1f);
            if (_audioSource != null)
            {
                _audioSource.volume = _isSpatialAsmrMode ? _volume * 0.78f : _volume;
            }
        }

        /// <summary>
        /// Plays a short preview phrase using explicit rate and volume parameters.
        /// </summary>
        public void TestVoice(float rate, float volume)
        {
            TestVoice(rate, volume, null);
        }

        /// <summary>
        /// Plays a custom or default preview phrase using explicit rate and volume parameters.
        /// </summary>
        public void TestVoice(float rate, float volume, string customSampleText)
        {
            float safeRate = SanitizeFloat(rate, _speechRate, 0.5f, 2.0f);
            float safeVol = SanitizeFloat(volume, _volume, 0f, 1f);
            bool hasCustom = !string.IsNullOrWhiteSpace(customSampleText);
            string text = hasCustom ? customSampleText.Trim() : TestVoiceSampleText;
            string jpSample = (!hasCustom && _voiceLanguage == VoiceLanguage.Japanese) ? TestVoiceSampleJapanese : null;
            SpeakInternal(text, safeRate, safeVol, isAmbient: false, bypassTtsToggle: true, emotion: "happy", spokenJapaneseText: jpSample);
        }

        /// <summary>
        /// Speaks <paramref name="text"/> using the active bilingual neural TTS engine (when ready/enabled) or Windows SAPI 5.
        /// </summary>
        public void Speak(string text, bool isAmbient = false)
        {
            SpeakInternal(text, _speechRate, _volume, isAmbient, bypassTtsToggle: false, emotion: "neutral", spokenJapaneseText: null);
        }

        /// <summary>
        /// Speaks <paramref name="text"/> (or <paramref name="spokenJapaneseText"/> in Japanese mode) with emotion prosody.
        /// </summary>
        public void Speak(string text, bool isAmbient, string emotion, string spokenJapaneseText = null)
        {
            SpeakInternal(text, _speechRate, _volume, isAmbient, bypassTtsToggle: false, emotion: emotion, spokenJapaneseText: spokenJapaneseText);
        }

        /// <summary>
        /// Queues a speech chunk (sentence/clause) for continuous gapless playback without stopping the
        /// currently playing utterance unless <paramref name="flushExisting"/> is true.
        /// </summary>
        public bool ShouldBypassCuratedCatalog(string voicePresetOverride)
        {
            if (string.IsNullOrWhiteSpace(voicePresetOverride)) return false;
            string activePreset = _voiceLanguage == VoiceLanguage.Japanese ? _japaneseVoicePreset : _englishVoicePreset;
            return !string.Equals(voicePresetOverride.Trim(), activePreset ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        }

        public string ResolveEffectiveVoicePreset(VoiceLanguage language, string voicePresetOverride)
        {
            if (!string.IsNullOrWhiteSpace(voicePresetOverride)) return voicePresetOverride.Trim();
            return language == VoiceLanguage.Japanese ? _japaneseVoicePreset : _englishVoicePreset;
        }

        public void EnqueueUtterance(
            string text,
            string emotion = "neutral",
            bool isAmbient = false,
            string spokenJapaneseText = null,
            bool flushExisting = false,
            string curatedLineId = null,
            string voicePresetOverride = null,
            VoiceLanguage? languageOverride = null,
            float? rateOverride = null,
            float articulationBoost = 1.0f)
        {
            EnqueueSpeechChunk(
                text, emotion, isAmbient, spokenJapaneseText, flushExisting, curatedLineId, voicePresetOverride,
                languageOverride, rateOverride, articulationBoost);
        }

        public void EnqueueSpeechChunk(
            string text,
            string emotion = "neutral",
            bool isAmbient = false,
            string spokenJapaneseText = null,
            bool flushExisting = false,
            string curatedLineId = null,
            string voicePresetOverride = null,
            VoiceLanguage? languageOverride = null,
            float? rateOverride = null,
            float articulationBoost = 1.0f)
        {
            if (!_ttsEnabled) return;
            if (_isDndSuppressed && isAmbient) return;

            ParsedCompanionReply parsedRaw = EmotionGestureParser.Parse(text ?? string.Empty);
            string cleanEnglish = parsedRaw.CleanText.Trim();
            string rawJp = !string.IsNullOrWhiteSpace(spokenJapaneseText)
                ? spokenJapaneseText
                : parsedRaw.SpokenJapaneseText;
            string cleanJapanese = NormalizeSpokenText(rawJp);

            VoiceLanguage effectiveLang = languageOverride ?? _voiceLanguage;
            string targetSpeechText = (effectiveLang == VoiceLanguage.Japanese && !string.IsNullOrEmpty(cleanJapanese))
                ? cleanJapanese
                : cleanEnglish;

            if (string.IsNullOrEmpty(targetSpeechText) && string.IsNullOrWhiteSpace(curatedLineId))
            {
                return;
            }

            if (flushExisting)
            {
                Stop();
            }

            string safeEmotion = ResolveEmotionWithMoodFallback(emotion, parsedRaw.Emotion);
            float effectiveItemRate = rateOverride.HasValue
                ? SanitizeFloat(rateOverride.Value, _speechRate, 0.5f, 2.0f)
                : _speechRate;
            float safeBoost = float.IsFinite(articulationBoost) ? Mathf.Clamp(articulationBoost, 1.0f, 1.35f) : 1.0f;

            var item = new SpeechQueueItem
            {
                Text = !string.IsNullOrEmpty(cleanEnglish) ? cleanEnglish : targetSpeechText,
                Emotion = safeEmotion,
                IsAmbient = isAmbient,
                SpokenJapaneseText = cleanJapanese,
                CuratedLineId = curatedLineId,
                VoicePresetOverride = string.IsNullOrWhiteSpace(voicePresetOverride) ? null : voicePresetOverride.Trim(),
                LanguageOverride = languageOverride,
                HasRateOverride = rateOverride.HasValue,
                ArticulationBoost = safeBoost,
                Rate = effectiveItemRate,
                Volume = _volume
            };

            bool idle = !_isSapiActive && !_isNeuralAudioActive && _pendingWebRequest == null && _speechQueue.Count == 0;
            if (idle)
            {
                SyncSpatialAsmrWithCamera();
                StartUtteranceInternal(
                    item.Text,
                    item.Rate,
                    item.Volume,
                    item.IsAmbient,
                    bypassTtsToggle: false,
                    item.Emotion,
                    item.SpokenJapaneseText,
                    keepSpeakingChain: false,
                    curatedLineId: item.CuratedLineId,
                    voicePresetOverride: item.VoicePresetOverride,
                    languageOverride: item.LanguageOverride,
                    hasRateOverride: item.HasRateOverride,
                    articulationBoost: item.ArticulationBoost);
                return;
            }

            _speechQueue.Enqueue(item);
            TryStartNextPrefetch();
        }

        /// <summary>
        /// Clears any pending queued speech chunks and aborts lookahead prefetching.
        /// </summary>
        public void ClearSpeechQueue()
        {
            _queueGeneration++;
            _speechQueue.Clear();
            AbortPrefetch();
        }

        /// <summary>
        /// Immediately cancels pending neural HTTP synthesis, queued chunks, audio playback, SAPI speech, and mouth visemes.
        /// </summary>
        public void Stop()
        {
            _requestGeneration++;
            ClearSpeechQueue();
            StopCurrentUtteranceOnly(keepSpeakingChain: false);
        }

        private void StopCurrentUtteranceOnly(bool keepSpeakingChain)
        {
            AbortPendingWebRequest();

            if (_audioSource != null)
            {
                _audioSource.Stop();
            }

            DestroyActiveAudioClip();
            _activePhonemeTimeline = null;
            _isNeuralAudioActive = false;
            _preUtteranceBreathRemaining = 0f;
            _preUtteranceStartedAudio = false;
            _isSapiActive = false;
            _sawNonZeroSapiViseme = false;
            _currentSpeechIsAmbient = false;
            _activeArticulationBoost = 1.0f;

            _voiceProvider?.Stop();
            if (keepSpeakingChain)
            {
                _bridge?.SetSpeechArticulationTarget(SpeechArticulationFrame.Zero);
                _bridge?.SetSpeaking(true);
            }
            else
            {
                _bridge?.SetViseme(null, 0f);
                _bridge?.SetSpeaking(false);
            }
        }

        private void SpeakInternal(
            string rawText,
            float rate,
            float volume,
            bool isAmbient,
            bool bypassTtsToggle,
            string emotion,
            string spokenJapaneseText,
            string curatedLineId = null)
        {
            if (!bypassTtsToggle && !_ttsEnabled)
            {
                return;
            }

            if (_isDndSuppressed && isAmbient)
            {
                return;
            }

            Stop();
            SyncSpatialAsmrWithCamera();
            StartUtteranceInternal(
                rawText, rate, volume, isAmbient, bypassTtsToggle, emotion, spokenJapaneseText, keepSpeakingChain: false, curatedLineId: curatedLineId);
        }

        /// <summary>
        /// Immediately plays a pre-baked curated voice line by ID at 0 ms latency with zero SAPI fallback.
        /// </summary>
        public bool SpeakCuratedLine(string lineId, bool isAmbient = false)
        {
            if (!_ttsEnabled) return false;
            if (_isDndSuppressed && isAmbient) return false;
            if (!CuratedVoiceCatalog.TryFindByLineId(lineId, out CuratedVoiceEntry entry)) return false;

            Stop();
            SyncSpatialAsmrWithCamera();
            return TryStartBundledCuratedPlayback(entry, _isSpatialAsmrMode ? Mathf.Clamp01(_volume * 0.78f) : _volume, isAmbient, keepSpeakingChain: false);
        }

        private void StartUtteranceInternal(
            string rawText,
            float rate,
            float volume,
            bool isAmbient,
            bool bypassTtsToggle,
            string emotion,
            string spokenJapaneseText,
            bool keepSpeakingChain = false,
            string curatedLineId = null,
            string voicePresetOverride = null,
            VoiceLanguage? languageOverride = null,
            bool hasRateOverride = false,
            float articulationBoost = 1.0f)
        {
            if (!bypassTtsToggle && !_ttsEnabled)
            {
                return;
            }

            if (_isDndSuppressed && isAmbient)
            {
                return;
            }

            ParsedCompanionReply parsedRaw = EmotionGestureParser.Parse(rawText ?? string.Empty);
            string cleanEnglish = parsedRaw.CleanText.Trim();
            string rawJp = !string.IsNullOrWhiteSpace(spokenJapaneseText)
                ? spokenJapaneseText
                : parsedRaw.SpokenJapaneseText;
            string cleanJapanese = NormalizeSpokenText(rawJp);

            VoiceLanguage effectiveLang = languageOverride ?? _voiceLanguage;
            string targetSpeechText = (effectiveLang == VoiceLanguage.Japanese && !string.IsNullOrEmpty(cleanJapanese))
                ? cleanJapanese
                : cleanEnglish;

            if (string.IsNullOrEmpty(targetSpeechText) && string.IsNullOrWhiteSpace(curatedLineId))
            {
                if (!AdvanceSpeechQueue())
                {
                    _activeArticulationBoost = 1.0f;
                    _bridge?.SetSpeechArticulationTarget(SpeechArticulationFrame.Zero);
                    _bridge?.SetSpeaking(false);
                }
                return;
            }

            string sapiFallbackText = (languageOverride == VoiceLanguage.Japanese && !string.IsNullOrEmpty(cleanJapanese))
                ? cleanJapanese
                : (!string.IsNullOrEmpty(cleanEnglish) ? cleanEnglish : targetSpeechText);
            string safeEmotion = ResolveEmotionWithMoodFallback(emotion, parsedRaw.Emotion);
            VoiceProsodyTuning tuning = ApplyCompanionMoodProsodyToTuning(
                VoiceProsodyMapper.GetProsodyTuning(safeEmotion, _emotionProsodyEnabled, _isSpatialAsmrMode));
            float effectiveRate = hasRateOverride
                ? Mathf.Clamp(rate, 0.5f, 2.0f)
                : ComputeEffectiveSpeechRate(rate);
            float effectiveVolume = _isSpatialAsmrMode ? Mathf.Clamp01(volume * 0.78f) : volume;
            float effectiveSapiPitch = tuning.SapiPitch;

            StopCurrentUtteranceOnly(keepSpeakingChain);
            _activeArticulationBoost = float.IsFinite(articulationBoost) ? Mathf.Clamp(articulationBoost, 1.0f, 1.35f) : 1.0f;
            BuildVowelCadence(targetSpeechText);
            _currentSpeechIsAmbient = isAmbient;

            // Zero-latency pre-baked Kokoro (EN) / VOICEVOX (JA) stems for all curated lines when using primary preset
            // Bypass fixed-1.0x curated stems when C9 per-turn language/rate override or slow-replay boost is requested!
            bool bypassCurated = ShouldBypassCuratedCatalog(voicePresetOverride) ||
                                 languageOverride.HasValue ||
                                 hasRateOverride ||
                                 _activeArticulationBoost > 1.01f;
            if (!bypassCurated &&
                (CuratedVoiceCatalog.TryFindByLineId(curatedLineId, out CuratedVoiceEntry byIdCurated) ||
                 CuratedVoiceCatalog.TryMatchText(cleanEnglish, cleanJapanese, out byIdCurated)))
            {
                TryStartBundledCuratedPlayback(byIdCurated, effectiveVolume, isAmbient, keepSpeakingChain, safeEmotion);
                return;
            }

            bool shouldAttemptNeural = ShouldAttemptNeuralSynthesis(effectiveLang);
            if (shouldAttemptNeural)
            {
                if (effectiveLang == VoiceLanguage.Japanese)
                {
                    if (LoopbackUrlValidator.TryValidate(_voiceVoxUrl, out _, out string vvErr))
                    {
                        StartVoiceVoxPipeline(targetSpeechText, sapiFallbackText, safeEmotion, effectiveRate, effectiveVolume, voicePresetOverride);
                        return;
                    }

                    Debug.LogWarning($"[DesktopVoiceManager] Rejected non-loopback VOICEVOX URL '{_voiceVoxUrl}': {vvErr}. Falling back to SAPI.");
                }
                else
                {
                    if (LoopbackUrlValidator.TryValidate(_neuralTtsUrl, out Uri validatedUri, out string urlErr))
                    {
                        StartKokoroSpeechRequest(validatedUri, targetSpeechText, sapiFallbackText, safeEmotion, effectiveRate, effectiveVolume, voicePresetOverride, hasRateOverride);
                        return;
                    }

                    Debug.LogWarning($"[DesktopVoiceManager] Rejected non-loopback neural TTS URL '{_neuralTtsUrl}': {urlErr}. Falling back to SAPI.");
                }
            }
            else if (_neuralTtsEnabled && effectiveLang == VoiceLanguage.English &&
                     !LoopbackUrlValidator.TryValidate(_neuralTtsUrl, out _, out string badUrlErr))
            {
                Debug.LogWarning($"[DesktopVoiceManager] Rejected non-loopback neural TTS URL '{_neuralTtsUrl}': {badUrlErr}. Falling back to SAPI.");
            }
            else if (_neuralTtsEnabled && effectiveLang == VoiceLanguage.Japanese &&
                     !LoopbackUrlValidator.TryValidate(_voiceVoxUrl, out _, out string badVvErr))
            {
                Debug.LogWarning($"[DesktopVoiceManager] Rejected non-loopback VOICEVOX URL '{_voiceVoxUrl}': {badVvErr}. Falling back to SAPI.");
            }

            SpeakWithSapi(sapiFallbackText, effectiveRate, effectiveVolume, effectiveSapiPitch);
        }

        private string ResolveEmotionWithMoodFallback(string explicitEmotion, string parsedEmotion)
        {
            if (!string.IsNullOrWhiteSpace(explicitEmotion) &&
                !string.Equals(explicitEmotion.Trim(), "neutral", StringComparison.OrdinalIgnoreCase))
            {
                return EmotionGestureParser.NormalizeEmotion(explicitEmotion);
            }
            if (!string.IsNullOrWhiteSpace(parsedEmotion) &&
                !string.Equals(parsedEmotion.Trim(), "neutral", StringComparison.OrdinalIgnoreCase))
            {
                return EmotionGestureParser.NormalizeEmotion(parsedEmotion);
            }
            return _hasCompanionMoodProsody
                ? EmotionGestureParser.NormalizeEmotion(_companionMoodEmotionHint)
                : EmotionGestureParser.NormalizeEmotion(explicitEmotion);
        }

        private float ComputeEffectiveSpeechRate(float baseRate)
        {
            float moodRateMult = _hasCompanionMoodProsody ? _companionMoodRateMultiplier : 1.0f;
            float modulatedRate = Mathf.Clamp(baseRate * moodRateMult, 0.5f, 1.6f);
            return _isSpatialAsmrMode ? Mathf.Clamp(modulatedRate * 0.88f, 0.5f, 1.5f) : modulatedRate;
        }

        private VoiceProsodyTuning ApplyCompanionMoodProsodyToTuning(VoiceProsodyTuning tuning)
        {
            if (!_hasCompanionMoodProsody) return tuning;
            float pitchDelta = Mathf.Clamp(_companionMoodPitchMultiplier - 1.0f, -0.05f, 0.06f);
            return new VoiceProsodyTuning(
                speedScale: tuning.SpeedScale,
                pitchScale: Mathf.Clamp(tuning.PitchScale + pitchDelta, -0.08f, 0.08f),
                intonationScale: tuning.IntonationScale,
                kokoroSpeedDelta: tuning.KokoroSpeedDelta,
                sapiPitch: Mathf.Clamp(tuning.SapiPitch * _companionMoodPitchMultiplier, 0.80f, 1.25f));
        }

        private bool ShouldAttemptNeuralSynthesis(VoiceLanguage? languageOverride = null)
        {
            VoiceLanguage targetLang = languageOverride ?? _voiceLanguage;
            if (_sidecarManager != null)
            {
                bool sidecarReady = _sidecarManager.ActiveStatus == VoiceEngineStatus.Ready &&
                                    _sidecarManager.ActiveLanguage == targetLang;
                return sidecarReady || (_neuralTtsEnabled && !_autoManageVoiceEngines);
            }

            return _neuralTtsEnabled;
        }

        private void ConfigureSidecarIfPresent()
        {
            _sidecarManager?.Configure(_voiceLanguage, _autoManageVoiceEngines, _neuralTtsUrl, _voiceVoxUrl);
        }

        /// <summary>
        /// Serializes the Kokoro POST /v1/audio/speech JSON payload with pre-computed prosody speed
        /// and apply_emotion_prosody=false so the Python server never double-applies emotion speed deltas.
        /// </summary>
        public static string BuildKokoroRequestPayloadJson(
            string text,
            string voicePreset,
            string emotion,
            float baseRate,
            bool emotionProsodyEnabled)
        {
            return BuildKokoroRequestPayloadJson(text, voicePreset, emotion, baseRate, emotionProsodyEnabled, asmrMode: false);
        }

        public static string BuildKokoroRequestPayloadJson(
            string text,
            string voicePreset,
            string emotion,
            float baseRate,
            bool emotionProsodyEnabled,
            bool asmrMode)
        {
            string safePreset = VoiceProsodyMapper.NormalizePresetId(VoiceLanguage.English, voicePreset);
            string safeEmotion = emotionProsodyEnabled
                ? EmotionGestureParser.NormalizeEmotion(emotion)
                : EmotionGestureParser.DefaultEmotion;
            float effectiveSpeed = VoiceProsodyMapper.ComputeKokoroSpeed(baseRate, emotion, emotionProsodyEnabled, asmrMode);

            var payload = new Dictionary<string, object>
            {
                { "model", "kokoro" },
                { "input", text ?? string.Empty },
                { "voice", safePreset },
                { "emotion", safeEmotion },
                { "apply_emotion_prosody", false },
                { "response_format", "wav" },
                { "speed", Math.Round(effectiveSpeed, 4, MidpointRounding.AwayFromZero) }
            };

            return MiniJson.Serialize(payload, prettyPrint: false);
        }

        private void StartKokoroSpeechRequest(
            Uri endpointUri,
            string text,
            string sapiFallbackText,
            string emotion,
            float rate,
            float volume,
            string voicePresetOverride = null,
            bool hasRateOverride = false)
        {
            string effectivePreset = ResolveEffectiveVoicePreset(VoiceLanguage.English, voicePresetOverride);
            _pendingVoicePreset = voicePresetOverride;
            string json = BuildKokoroRequestPayloadJson(
                text, effectivePreset, emotion, rate,
                emotionProsodyEnabled: !hasRateOverride && _emotionProsodyEnabled,
                asmrMode: _isSpatialAsmrMode);
            LastKokoroPayloadJson = json;
            byte[] bodyBytes = Encoding.UTF8.GetBytes(json);
            var request = new UnityWebRequest(endpointUri.AbsoluteUri, UnityWebRequest.kHttpVerbPOST)
            {
                uploadHandler = new UploadHandlerRaw(bodyBytes),
                downloadHandler = new DownloadHandlerBuffer(),
                redirectLimit = 0,
                timeout = NeuralRequestTimeoutSeconds
            };
            request.SetRequestHeader("Content-Type", "application/json");
            ApplyKokoroAuthHeader(request, _sidecarManager?.ActiveKokoroAuthToken);

            BeginPendingRequest(NeuralPipelineStage.KokoroSpeech, request, text, sapiFallbackText, emotion, rate, volume);
        }

        public static void ApplyKokoroAuthHeader(UnityWebRequest request, string authToken)
        {
            if (request == null || string.IsNullOrWhiteSpace(authToken)) return;
            request.SetRequestHeader("Authorization", "Bearer " + authToken.Trim());
        }

        private void StartVoiceVoxPipeline(
            string text,
            string sapiFallbackText,
            string emotion,
            float rate,
            float volume,
            string voicePresetOverride = null)
        {
            _pendingSpokenText = text;
            _pendingSapiFallbackText = sapiFallbackText;
            _pendingEmotion = emotion;
            _pendingVoicePreset = voicePresetOverride;
            _pendingRate = rate;
            _pendingVolume = volume;
            _pendingPhonemeTimeline = null;

            if (_cachedSpeakers != null &&
                _cachedSpeakers.Count > 0 &&
                string.Equals(_cachedSpeakersBaseUrl, _voiceVoxUrl, StringComparison.Ordinal))
            {
                StartVoiceVoxAudioQueryRequest();
                return;
            }

            if (!VoiceVoxClient.TryBuildSpeakersUri(_voiceVoxUrl, out Uri speakersUri, out string err))
            {
                FallbackFromPendingNeural($"Invalid VOICEVOX /speakers URI: {err}");
                return;
            }

            var request = UnityWebRequest.Get(speakersUri.AbsoluteUri);
            request.redirectLimit = 0;
            request.timeout = NeuralRequestTimeoutSeconds;
            BeginPendingRequest(NeuralPipelineStage.VoiceVoxSpeakers, request, text, sapiFallbackText, emotion, rate, volume);
        }

        private void StartVoiceVoxAudioQueryRequest()
        {
            string effectivePreset = ResolveEffectiveVoicePreset(VoiceLanguage.Japanese, _pendingVoicePreset);
            int speakerId = VoiceProsodyMapper.ResolveVoiceVoxStyleId(
                _cachedSpeakers,
                effectivePreset,
                _pendingEmotion,
                _emotionProsodyEnabled,
                fallbackStyleId: 0,
                asmrMode: _isSpatialAsmrMode);
            _pendingSpeakerId = speakerId;

            if (!VoiceVoxClient.TryBuildAudioQueryUri(_voiceVoxUrl, _pendingSpokenText, speakerId, out Uri aqUri, out string err))
            {
                FallbackFromPendingNeural($"Invalid VOICEVOX /audio_query URI: {err}");
                return;
            }

            var request = new UnityWebRequest(aqUri.AbsoluteUri, UnityWebRequest.kHttpVerbPOST)
            {
                uploadHandler = new UploadHandlerRaw(Array.Empty<byte>()),
                downloadHandler = new DownloadHandlerBuffer(),
                redirectLimit = 0,
                timeout = NeuralRequestTimeoutSeconds
            };
            BeginPendingRequest(
                NeuralPipelineStage.VoiceVoxAudioQuery,
                request,
                _pendingSpokenText,
                _pendingSapiFallbackText,
                _pendingEmotion,
                _pendingRate,
                _pendingVolume);
        }

        private void StartVoiceVoxSynthesisRequest(string tunedAudioQueryJson)
        {
            if (!VoiceVoxClient.TryBuildSynthesisUri(_voiceVoxUrl, _pendingSpeakerId, out Uri synUri, out string err))
            {
                FallbackFromPendingNeural($"Invalid VOICEVOX /synthesis URI: {err}");
                return;
            }

            byte[] bodyBytes = Encoding.UTF8.GetBytes(tunedAudioQueryJson ?? string.Empty);
            var request = new UnityWebRequest(synUri.AbsoluteUri, UnityWebRequest.kHttpVerbPOST)
            {
                uploadHandler = new UploadHandlerRaw(bodyBytes),
                downloadHandler = new DownloadHandlerBuffer(),
                redirectLimit = 0,
                timeout = NeuralRequestTimeoutSeconds
            };
            request.SetRequestHeader("Content-Type", "application/json");
            BeginPendingRequest(
                NeuralPipelineStage.VoiceVoxSynthesis,
                request,
                _pendingSpokenText,
                _pendingSapiFallbackText,
                _pendingEmotion,
                _pendingRate,
                _pendingVolume);
        }

        private void BeginPendingRequest(
            NeuralPipelineStage stage,
            UnityWebRequest request,
            string spokenText,
            string sapiFallbackText,
            string emotion,
            float rate,
            float volume)
        {
            _pendingStage = stage;
            _pendingGeneration = _requestGeneration;
            _pendingSpokenText = spokenText;
            _pendingSapiFallbackText = sapiFallbackText;
            _pendingEmotion = emotion;
            _pendingRate = rate;
            _pendingVolume = volume;
            _pendingWebRequest = request;
            _pendingOp = request.SendWebRequest();
        }

        private void PollPendingNeuralRequest()
        {
            if (_pendingOp == null || !_pendingOp.isDone)
            {
                return;
            }

            long reqGeneration = _pendingGeneration;
            NeuralPipelineStage stage = _pendingStage;
            UnityWebRequest request = _pendingWebRequest;
            _pendingStage = NeuralPipelineStage.None;
            _pendingWebRequest = null;
            _pendingOp = null;

            bool success = request.result == UnityWebRequest.Result.Success &&
                           request.responseCode >= 200 &&
                           request.responseCode < 300;
            byte[] responseBytes = success ? request.downloadHandler?.data : null;
            string responseText = success ? request.downloadHandler?.text : null;
            string errMessage = request.error;
            long statusCode = request.responseCode;
            request.Dispose();

            if (reqGeneration != _requestGeneration)
            {
                ClearPendingMetadata();
                return;
            }

            if (!success)
            {
                FallbackFromPendingNeural($"Neural TTS request failed (HTTP {statusCode}: {errMessage}).");
                return;
            }

            switch (stage)
            {
                case NeuralPipelineStage.VoiceVoxSpeakers:
                    HandleVoiceVoxSpeakersResponse(responseText);
                    break;
                case NeuralPipelineStage.VoiceVoxAudioQuery:
                    HandleVoiceVoxAudioQueryResponse(responseText);
                    break;
                case NeuralPipelineStage.KokoroSpeech:
                case NeuralPipelineStage.VoiceVoxSynthesis:
                    HandleSynthesizedWavResponse(responseBytes, stage == NeuralPipelineStage.VoiceVoxSynthesis);
                    break;
                default:
                    FallbackFromPendingNeural("Unexpected neural TTS pipeline state.");
                    break;
            }
        }

        private void HandleVoiceVoxSpeakersResponse(string speakersJson)
        {
            IReadOnlyList<VoiceVoxSpeakerEntry> speakers = VoiceVoxClient.ParseSpeakersJson(speakersJson);
            if (speakers.Count == 0)
            {
                FallbackFromPendingNeural("Neural TTS request failed (VOICEVOX /speakers returned 0 valid speakers).");
                return;
            }

            _cachedSpeakers = speakers;
            _cachedSpeakersBaseUrl = _voiceVoxUrl;
            StartVoiceVoxAudioQueryRequest();
        }

        private void HandleVoiceVoxAudioQueryResponse(string audioQueryJson)
        {
            if (string.IsNullOrWhiteSpace(audioQueryJson))
            {
                FallbackFromPendingNeural("Neural TTS request failed (empty VOICEVOX /audio_query response).");
                return;
            }

            VoiceProsodyTuning tuning = ApplyCompanionMoodProsodyToTuning(
                VoiceProsodyMapper.GetProsodyTuning(_pendingEmotion, _emotionProsodyEnabled, _isSpatialAsmrMode));
            string tunedJson = VoiceVoxClient.ApplyProsodyToAudioQueryJson(audioQueryJson, _pendingRate, tuning);
            _pendingPhonemeTimeline = VoiceVoxClient.BuildTimelineFromAudioQueryJson(tunedJson);
            StartVoiceVoxSynthesisRequest(tunedJson);
        }

        private void HandleSynthesizedWavResponse(byte[] wavBytes, bool attachPhonemeTimeline)
        {
            if (wavBytes == null || wavBytes.Length == 0)
            {
                FallbackFromPendingNeural("Neural TTS request failed (empty WAV payload).");
                return;
            }

            if (!WavPcmParser.TryParseWavPcm16(wavBytes, out float[] samples, out int channels, out int sampleRate, out string parseError))
            {
                FallbackFromPendingNeural($"Neural TTS WAV parse failed: {parseError}");
                return;
            }

            EnsureAudioSource();
            if (_audioSource == null)
            {
                FallbackFromPendingNeural("No AudioSource available for neural TTS playback.");
                return;
            }

            int frameCount = samples.Length / channels;
            AudioClip clip = AudioClip.Create("MiyukiNeuralTts", frameCount, channels, sampleRate, stream: false);
            clip.SetData(samples, 0);

            DestroyActiveAudioClip();
            _activeAudioClip = clip;
            _ownsActiveAudioClip = true;
            _activeClipSamples = samples;
            _activeChannels = channels;
            _activeSampleRate = Math.Max(8000, sampleRate);
            _prevAcousticRms = 0f;
            _activeSpeechEmotion = string.IsNullOrWhiteSpace(_pendingEmotion) ? "neutral" : _pendingEmotion;
            _activePhonemeTimeline = attachPhonemeTimeline ? _pendingPhonemeTimeline : null;
            _lastPlaybackUsedBundledClip = false;
            _lastPlaybackUsedSapiFallback = false;
            _lastBundledLineId = string.Empty;

            _audioSource.clip = clip;
            _audioSource.pitch = 1.0f;
            _audioSource.volume = _pendingVolume;
            _preUtteranceBreathRemaining = PreUtteranceBreathSeconds;
            _preUtteranceStartedAudio = false;
            if (Application.isPlaying)
            {
                _audioSource.PlayDelayed(PreUtteranceBreathSeconds);
            }

            _isNeuralAudioActive = true;
            _cadenceTimer = 0f;
            _bridge?.SetSpeaking(true);
            _bridge?.SetSpeechArticulationTarget(SpeechArticulationFrame.CreateBreathInhale(0.45f));

            ClearPendingMetadata();
            TryStartNextPrefetch();
        }

        private bool TryStartBundledCuratedPlayback(
            CuratedVoiceEntry curated,
            float effectiveVolume,
            bool isAmbient,
            bool keepSpeakingChain,
            string emotion = "neutral")
        {
            if (curated == null) return false;

            EnsureAudioSource();
            AudioClip clip = CuratedVoiceCatalog.LoadAudioClip(curated, _voiceLanguage);
            if (_audioSource == null || clip == null)
            {
                Debug.LogWarning($"[DesktopVoiceManager] Missing bundled curated audio stem for '{curated.LineId}' ({_voiceLanguage}); skipping SAPI fallback.");
                _lastPlaybackUsedBundledClip = false;
                _lastPlaybackUsedSapiFallback = false;
                _lastBundledLineId = string.Empty;
                HandleUtteranceFinished();
                return false;
            }

            PhonemeVisemeTimeline timeline = CuratedVoiceCatalog.LoadTimeline(curated, _voiceLanguage);
            string spoken = _voiceLanguage == VoiceLanguage.Japanese && !string.IsNullOrEmpty(curated.JaText)
                ? curated.JaText
                : curated.EnText;
            BuildVowelCadence(spoken);

            DestroyActiveAudioClip();
            _currentSpeechIsAmbient = isAmbient;
            _activeAudioClip = clip;
            _ownsActiveAudioClip = false;
            _activeClipSamples = TryExtractReadableClipSamples(clip);
            _activeChannels = Math.Max(1, clip.channels);
            _activeSampleRate = Math.Max(8000, clip.frequency);
            _prevAcousticRms = 0f;
            _activeSpeechEmotion = !string.IsNullOrWhiteSpace(emotion)
                ? emotion
                : (string.IsNullOrWhiteSpace(_pendingEmotion) ? "neutral" : _pendingEmotion);
            _activePhonemeTimeline = timeline;
            _lastPlaybackUsedBundledClip = true;
            _lastPlaybackUsedSapiFallback = false;
            _lastBundledLineId = curated.LineId;

            _audioSource.clip = clip;
            _audioSource.pitch = 1.0f;
            _audioSource.volume = effectiveVolume;
            _preUtteranceBreathRemaining = keepSpeakingChain ? 0.04f : PreUtteranceBreathSeconds;
            _preUtteranceStartedAudio = false;
            if (Application.isPlaying)
            {
                _audioSource.PlayDelayed(_preUtteranceBreathRemaining);
            }

            _isNeuralAudioActive = true;
            _cadenceTimer = 0f;
            _bridge?.SetSpeaking(true);
            _bridge?.SetSpeechArticulationTarget(SpeechArticulationFrame.CreateBreathInhale(0.45f));
            ClearPendingMetadata();
            return true;
        }

        private void FallbackFromPendingNeural(string warningReason)
        {
            string fallbackText = !string.IsNullOrEmpty(_pendingSapiFallbackText) ? _pendingSapiFallbackText : _pendingSpokenText;
            float fallbackRate = _pendingRate;
            float fallbackVol = _pendingVolume;
            VoiceProsodyTuning tuning = VoiceProsodyMapper.GetProsodyTuning(_pendingEmotion, _emotionProsodyEnabled, _isSpatialAsmrMode);
            ClearPendingMetadata();

            float moodPitchMult = _hasCompanionMoodProsody ? _companionMoodPitchMultiplier : 1.0f;
            Debug.LogWarning($"[DesktopVoiceManager] {warningReason} Falling back to SAPI.");
            SpeakWithSapi(fallbackText, fallbackRate, fallbackVol, Mathf.Clamp(tuning.SapiPitch * moodPitchMult, 0.80f, 1.25f));
        }

        private void SpeakWithSapi(string text, float rate, float volume, float pitch = 1.0f)
        {
            if (_voiceProvider == null || string.IsNullOrEmpty(text))
            {
                HandleUtteranceFinished();
                return;
            }

            BuildVowelCadence(text);
            _cadenceTimer = 0f;
            _sapiElapsed = 0f;
            _sawNonZeroSapiViseme = false;
            _lastPlaybackUsedBundledClip = false;
            _lastPlaybackUsedSapiFallback = true;
            _lastBundledLineId = string.Empty;

            if (_voiceProvider is IPitchVoiceProvider pitchProvider)
            {
                pitchProvider.Speak(text, rate, volume, pitch);
            }
            else
            {
                _voiceProvider.Speak(text, rate, volume);
            }

            if (_voiceProvider.IsSpeaking)
            {
                _isSapiActive = true;
                _bridge?.SetSpeaking(true);
            }
            else
            {
                _isSapiActive = false;
                HandleUtteranceFinished();
            }
        }

        private void TickSapiLipSync(float dt)
        {
            if (_voiceProvider == null || !_voiceProvider.IsSpeaking)
            {
                _isSapiActive = false;
                HandleUtteranceFinished();
                return;
            }

            _sapiElapsed += dt;
            _cadenceTimer += dt;

            if (_voiceProvider is IVisemeVoiceProvider visemeProvider && visemeProvider.CurrentVisemeId >= 0)
            {
                int visId = visemeProvider.CurrentVisemeId;
                if (visId > 0) _sawNonZeroSapiViseme = true;
                if (_sawNonZeroSapiViseme)
                {
                    ArticulationPhonemeClass sapiCls = SpeechPhonemeCoarticulator.MapSapiVisemeId(visId);
                    if (sapiCls == ArticulationPhonemeClass.Silence)
                    {
                        _bridge?.SetSpeechArticulationTarget(SpeechArticulationFrame.Zero);
                        return;
                    }
                    float env = 0.72f + 0.24f * Mathf.Abs(Mathf.Sin(_sapiElapsed * 12f));
                    bool cueQuestion = false;
                    bool cueExclaim = false;
                    float prosody = 0f;
                    if (_coarticulationCues.Count > 0)
                    {
                        int pIdx = Mathf.FloorToInt(_cadenceTimer / (SapiCadenceStepSeconds * 0.85f)) % _coarticulationCues.Count;
                        CoarticulationCue pc = _coarticulationCues[pIdx];
                        cueQuestion = pc.IsQuestion;
                        cueExclaim = pc.IsExclamation;
                        prosody = pc.ProsodyBoost;
                    }
                    SpeechArticulationFrame sapiFrame = SpeechPhonemeCoarticulator.BuildFrameForPhoneme(
                        sapiCls, env, 0f, 0f, prosody, cueQuestion, cueExclaim);
                    PushSpeechArticulation(in sapiFrame);
                    return;
                }
            }

            if (_coarticulationCues.Count > 0)
            {
                int cueIdx = Mathf.FloorToInt(_cadenceTimer / (SapiCadenceStepSeconds * 0.85f)) % _coarticulationCues.Count;
                CoarticulationCue cue = _coarticulationCues[cueIdx];
                if (cue.Class == ArticulationPhonemeClass.Silence)
                {
                    _bridge?.SetSpeechArticulationTarget(SpeechArticulationFrame.Zero);
                    return;
                }
                float nextRound = 0f;
                float nextOpen = 0f;
                if (cueIdx + 1 < _coarticulationCues.Count)
                {
                    ArticulationPhonemeClass nextCls = _coarticulationCues[cueIdx + 1].Class;
                    nextRound = SpeechPhonemeCoarticulator.GetClassRoundness(nextCls);
                    nextOpen = SpeechPhonemeCoarticulator.GetClassOpenness(nextCls);
                }
                float envelope = 0.62f + 0.30f * Mathf.Abs(Mathf.Sin(_sapiElapsed * 14f));
                SpeechArticulationFrame cueFrame = SpeechPhonemeCoarticulator.BuildFrameForPhoneme(
                    cue.Class,
                    cue.Intensity * envelope,
                    nextRound,
                    nextOpen,
                    cue.ProsodyBoost,
                    cue.IsQuestion,
                    cue.IsExclamation);
                PushSpeechArticulation(in cueFrame);
                return;
            }

            int index = _vowelCadence.Count > 0
                ? Mathf.FloorToInt(_cadenceTimer / SapiCadenceStepSeconds) % _vowelCadence.Count
                : 0;
            string vowel = _vowelCadence.Count > 0 ? _vowelCadence[index] : VisemeCycle[0];

            if (string.IsNullOrEmpty(vowel))
            {
                _bridge?.SetSpeechArticulationTarget(SpeechArticulationFrame.Zero);
                return;
            }

            float fallbackEnv = 0.55f + 0.35f * Mathf.Abs(Mathf.Sin(_sapiElapsed * 14f));
            SpeechArticulationFrame fallbackFrame = SpeechArticulationFrame.FromSingleViseme(vowel, fallbackEnv);
            PushSpeechArticulation(in fallbackFrame);
        }

        private void PushSpeechArticulation(in SpeechArticulationFrame rawFrame)
        {
            if (_bridge == null) return;
            SpeechArticulationFrame boosted = SpeechArticulationFrame.ApplySlowReplayBoost(
                in rawFrame, _activeArticulationBoost, _bridge.IsAsmrHeadRestActive);
            _bridge.SetSpeechArticulationTarget(in boosted);
        }

        private void TickNeuralLipSync(float dt)
        {
            if (_preUtteranceBreathRemaining > 0f)
            {
                _preUtteranceBreathRemaining = Mathf.Max(0f, _preUtteranceBreathRemaining - dt);
                float norm = 1f - (_preUtteranceBreathRemaining / PreUtteranceBreathSeconds);
                float breathWeight = 0.36f + 0.24f * Mathf.Sin(Mathf.Clamp01(norm) * Mathf.PI);
                _bridge?.SetSpeechArticulationTarget(SpeechArticulationFrame.CreateBreathInhale(breathWeight));
                if (_preUtteranceBreathRemaining <= 0f)
                {
                    _preUtteranceStartedAudio = true;
                    if (_audioSource != null && _activeAudioClip != null && !_audioSource.isPlaying)
                    {
                        _audioSource.Play();
                    }
                }
                return;
            }

            if (!_preUtteranceStartedAudio)
            {
                _preUtteranceStartedAudio = true;
                if (_audioSource != null && _activeAudioClip != null && !_audioSource.isPlaying)
                {
                    _audioSource.Play();
                }
            }

            if (_audioSource == null || !_audioSource.isPlaying || _activeAudioClip == null)
            {
                if (_audioSource != null)
                {
                    _audioSource.Stop();
                }
                DestroyActiveAudioClip();
                _activePhonemeTimeline = null;
                _isNeuralAudioActive = false;
                HandleUtteranceFinished();
                return;
            }

            _cadenceTimer += dt;
            AcousticSpeechFeatures features = _activeClipSamples != null && _activeClipSamples.Length > 0
                ? AcousticFeatureExtractor.ExtractFromPcm(_activeClipSamples, _audioSource.timeSamples, _activeChannels, _activeSampleRate)
                : default;
            SpeechArticulationFrame acousticFrame = AcousticFeatureExtractor.EvaluateFrameFromAcoustics(in features, _prevAcousticRms, _activeSpeechEmotion);
            _prevAcousticRms = features.Rms;

            if (_activePhonemeTimeline != null && _activePhonemeTimeline.Count > 0)
            {
                if (_activePhonemeTimeline.SampleAtWithConsonant(_audioSource.time, out string viseme, out string consonant, out float baseWeight, out string nextViseme))
                {
                    ArticulationPhonemeClass cls = !string.IsNullOrEmpty(viseme) && baseWeight > 0f
                        ? SpeechPhonemeCoarticulator.MapVisemeToken(viseme)
                        : SpeechPhonemeCoarticulator.MapVoiceVoxConsonant(consonant);
                    ArticulationPhonemeClass nextCls = SpeechPhonemeCoarticulator.MapVisemeToken(nextViseme);
                    float nextRound = SpeechPhonemeCoarticulator.GetClassRoundness(nextCls);
                    float nextOpen = SpeechPhonemeCoarticulator.GetClassOpenness(nextCls);
                    float effIntensity = !string.IsNullOrEmpty(viseme) && baseWeight > 0f ? baseWeight : 0.78f;
                    SpeechArticulationFrame phonemeFrame = SpeechPhonemeCoarticulator.BuildFrameForPhoneme(
                        cls,
                        effIntensity,
                        nextRound,
                        nextOpen,
                        acousticFrame.SyllableStress);
                    SpeechArticulationFrame fused = _activeClipSamples != null
                        ? SpeechPhonemeCoarticulator.FusePhonemeWithAcoustics(in phonemeFrame, in acousticFrame, acousticWeight01: 0.35f)
                        : phonemeFrame;
                    PushSpeechArticulation(in fused);
                }
                else
                {
                    _bridge?.SetSpeechArticulationTarget(SpeechArticulationFrame.Zero);
                }
                return;
            }

            if (_activeClipSamples != null && features.Rms < 0.014f)
            {
                _bridge?.SetSpeechArticulationTarget(SpeechArticulationFrame.Zero);
                return;
            }

            // Live EN Kokoro PCM: fuse 6-band spectral acoustics with text phoneme co-articulation (bilabials, f/v, ?/! prosody)
            if (_coarticulationCues.Count > 0 && _activeAudioClip.length > 0.05f)
            {
                float progress = Mathf.Clamp01(_audioSource.time / _activeAudioClip.length);
                int cueIdx = Math.Clamp((int)(progress * _coarticulationCues.Count), 0, _coarticulationCues.Count - 1);
                CoarticulationCue cue = _coarticulationCues[cueIdx];
                if (cue.Class != ArticulationPhonemeClass.Silence)
                {
                    float nextRound = 0f;
                    float nextOpen = 0f;
                    if (cueIdx + 1 < _coarticulationCues.Count)
                    {
                        ArticulationPhonemeClass nextCls = _coarticulationCues[cueIdx + 1].Class;
                        nextRound = SpeechPhonemeCoarticulator.GetClassRoundness(nextCls);
                        nextOpen = SpeechPhonemeCoarticulator.GetClassOpenness(nextCls);
                    }
                    SpeechArticulationFrame cueFrame = SpeechPhonemeCoarticulator.BuildFrameForPhoneme(
                        cue.Class,
                        cue.Intensity,
                        nextRound,
                        nextOpen,
                        Mathf.Max(cue.ProsodyBoost, acousticFrame.SyllableStress),
                        cue.IsQuestion,
                        cue.IsExclamation);
                    SpeechArticulationFrame fused = _activeClipSamples != null
                        ? SpeechPhonemeCoarticulator.FusePhonemeWithAcoustics(in cueFrame, in acousticFrame, acousticWeight01: 0.55f)
                        : cueFrame;
                    PushSpeechArticulation(in fused);
                    return;
                }
            }

            PushSpeechArticulation(in acousticFrame);
        }

        private void HandleUtteranceFinished()
        {
            if (AdvanceSpeechQueue())
            {
                return;
            }

            _currentSpeechIsAmbient = false;
            _activeArticulationBoost = 1.0f;
            _bridge?.SetSpeechArticulationTarget(SpeechArticulationFrame.Zero);
            _bridge?.SetSpeaking(false);
        }

        private bool AdvanceSpeechQueue()
        {
            while (_speechQueue.Count > 0)
            {
                SpeechQueueItem next = _speechQueue.Dequeue();
                if (next == null) continue;
                if (_isDndSuppressed && next.IsAmbient) continue;

                if (_prefetch != null &&
                    ReferenceEquals(_prefetch.Item, next) &&
                    _prefetch.QueueGeneration == _queueGeneration)
                {
                    if (_prefetch.IsReady && !_prefetch.Failed && _prefetch.Clip != null)
                    {
                        PrefetchedSpeechClip ready = _prefetch;
                        _prefetch = null;

                        EnsureAudioSource();
                        if (_audioSource != null)
                        {
                            DestroyActiveAudioClip();
                            _activeAudioClip = ready.Clip;
                            _ownsActiveAudioClip = true;
                            _activeClipSamples = ready.Samples;
                            _activeChannels = ready.Channels;
                            _activeSampleRate = ready.Clip != null ? Math.Max(8000, ready.Clip.frequency) : 24000;
                            _prevAcousticRms = 0f;
                            _activeSpeechEmotion = string.IsNullOrWhiteSpace(next.Emotion) ? "neutral" : next.Emotion;
                            _activeArticulationBoost = float.IsFinite(next.ArticulationBoost) ? Mathf.Clamp(next.ArticulationBoost, 1.0f, 1.35f) : 1.0f;
                            _activePhonemeTimeline = ready.IsVoiceVox ? ready.PhonemeTimeline : null;
                            _preUtteranceBreathRemaining = 0f;
                            _preUtteranceStartedAudio = true;
                            _lastPlaybackUsedBundledClip = false;
                            _lastPlaybackUsedSapiFallback = false;
                            _lastBundledLineId = string.Empty;
                            BuildVowelCadence(next.Text);
                            _currentSpeechIsAmbient = next.IsAmbient;

                            _audioSource.clip = _activeAudioClip;
                            _audioSource.volume = _isSpatialAsmrMode ? Mathf.Clamp01(next.Volume * 0.78f) : next.Volume;
                            _audioSource.Play();

                            _isNeuralAudioActive = true;
                            _cadenceTimer = 0f;
                            _bridge?.SetSpeaking(true);
                            TryStartNextPrefetch();
                            return true;
                        }
                        if (ready.Clip != null)
                        {
                            if (Application.isPlaying) UnityEngine.Object.Destroy(ready.Clip);
                            else UnityEngine.Object.DestroyImmediate(ready.Clip);
                        }
                    }
                    else if (!_prefetch.IsReady && !_prefetch.Failed && _prefetch.Request != null)
                    {
                        PrefetchedSpeechClip inflight = _prefetch;
                        _prefetch = null;

                        StopCurrentUtteranceOnly(keepSpeakingChain: true);
                        string spoken = inflight.IsVoiceVox && !string.IsNullOrEmpty(next.SpokenJapaneseText)
                            ? next.SpokenJapaneseText
                            : next.Text;
                        BuildVowelCadence(spoken);
                        _currentSpeechIsAmbient = next.IsAmbient;
                        _activeArticulationBoost = float.IsFinite(next.ArticulationBoost) ? Mathf.Clamp(next.ArticulationBoost, 1.0f, 1.35f) : 1.0f;
                        _pendingStage = inflight.Stage;
                        _pendingGeneration = _requestGeneration;
                        _pendingSpokenText = spoken;
                        _pendingSapiFallbackText = next.Text;
                        _pendingEmotion = next.Emotion;
                        _pendingVoicePreset = next.VoicePresetOverride;
                        _pendingRate = ComputeEffectiveSpeechRate(next.Rate);
                        _pendingVolume = next.Volume;
                        _pendingSpeakerId = inflight.SpeakerId;
                        _pendingPhonemeTimeline = inflight.PhonemeTimeline;
                        _pendingWebRequest = inflight.Request;
                        _pendingOp = inflight.Op;
                        TryStartNextPrefetch();
                        return true;
                    }

                    AbortPrefetch();
                }

                StartUtteranceInternal(
                    next.Text,
                    next.Rate,
                    next.Volume,
                    next.IsAmbient,
                    bypassTtsToggle: false,
                    next.Emotion,
                    next.SpokenJapaneseText,
                    keepSpeakingChain: true,
                    curatedLineId: next.CuratedLineId,
                    voicePresetOverride: next.VoicePresetOverride,
                    languageOverride: next.LanguageOverride,
                    hasRateOverride: next.HasRateOverride,
                    articulationBoost: next.ArticulationBoost);
                return true;
            }

            return false;
        }

        private void TryStartNextPrefetch()
        {
            if (_prefetch != null || _speechQueue.Count == 0 || !ShouldAttemptNeuralSynthesis())
            {
                return;
            }

            while (_speechQueue.Count > 0 && _isDndSuppressed && _speechQueue.Peek().IsAmbient)
            {
                _speechQueue.Dequeue();
            }
            if (_speechQueue.Count == 0) return;

            SpeechQueueItem next = _speechQueue.Peek();
            if (next == null || next.LanguageOverride.HasValue || next.HasRateOverride) return;

            // Bundled curated voice clips load synchronously at 0 ms latency; never issue HTTP prefetch for them when using primary preset.
            bool bypassCurated = ShouldBypassCuratedCatalog(next.VoicePresetOverride);
            if (!bypassCurated &&
                (CuratedVoiceCatalog.TryFindByLineId(next.CuratedLineId, out _) ||
                 CuratedVoiceCatalog.TryMatchText(next.Text, next.SpokenJapaneseText, out _)))
            {
                return;
            }

            if (_voiceLanguage == VoiceLanguage.Japanese)
            {
                if (_cachedSpeakers == null || _cachedSpeakers.Count == 0) return;
                if (!VoiceVoxClient.TryBuildAudioQueryUri(_voiceVoxUrl, next.SpokenJapaneseText, 0, out _, out _)) return;

                string effectiveJpPreset = ResolveEffectiveVoicePreset(VoiceLanguage.Japanese, next.VoicePresetOverride);
                int speakerId = VoiceProsodyMapper.ResolveVoiceVoxStyleId(
                    _cachedSpeakers,
                    effectiveJpPreset,
                    next.Emotion,
                    _emotionProsodyEnabled,
                    fallbackStyleId: 0,
                    asmrMode: _isSpatialAsmrMode);

                if (!VoiceVoxClient.TryBuildAudioQueryUri(_voiceVoxUrl, next.SpokenJapaneseText, speakerId, out Uri aqUri, out _))
                {
                    return;
                }

                var req = new UnityWebRequest(aqUri.AbsoluteUri, UnityWebRequest.kHttpVerbPOST)
                {
                    uploadHandler = new UploadHandlerRaw(Array.Empty<byte>()),
                    downloadHandler = new DownloadHandlerBuffer(),
                    redirectLimit = 0,
                    timeout = NeuralRequestTimeoutSeconds
                };
                _prefetch = new PrefetchedSpeechClip
                {
                    Item = next,
                    Request = req,
                    Op = req.SendWebRequest(),
                    Stage = NeuralPipelineStage.VoiceVoxAudioQuery,
                    SpeakerId = speakerId,
                    IsVoiceVox = true,
                    QueueGeneration = _queueGeneration
                };
            }
            else if (LoopbackUrlValidator.TryValidate(_neuralTtsUrl, out Uri validatedUri, out _))
            {
                string effectiveEnPreset = ResolveEffectiveVoicePreset(VoiceLanguage.English, next.VoicePresetOverride);
                float effectivePrefetchRate = ComputeEffectiveSpeechRate(next.Rate);
                string json = BuildKokoroRequestPayloadJson(next.Text, effectiveEnPreset, next.Emotion, effectivePrefetchRate, _emotionProsodyEnabled, _isSpatialAsmrMode);
                LastKokoroPayloadJson = json;
                byte[] bodyBytes = Encoding.UTF8.GetBytes(json);
                var req = new UnityWebRequest(validatedUri.AbsoluteUri, UnityWebRequest.kHttpVerbPOST)
                {
                    uploadHandler = new UploadHandlerRaw(bodyBytes),
                    downloadHandler = new DownloadHandlerBuffer(),
                    redirectLimit = 0,
                    timeout = NeuralRequestTimeoutSeconds
                };
                req.SetRequestHeader("Content-Type", "application/json");
                ApplyKokoroAuthHeader(req, _sidecarManager?.ActiveKokoroAuthToken);
                _prefetch = new PrefetchedSpeechClip
                {
                    Item = next,
                    Request = req,
                    Op = req.SendWebRequest(),
                    Stage = NeuralPipelineStage.KokoroSpeech,
                    IsVoiceVox = false,
                    QueueGeneration = _queueGeneration
                };
            }
        }

        private void PollPrefetchRequest()
        {
            if (_prefetch == null || _prefetch.Op == null || !_prefetch.Op.isDone)
            {
                return;
            }

            PrefetchedSpeechClip current = _prefetch;
            UnityWebRequest req = current.Request;
            current.Request = null;
            current.Op = null;

            bool success = req != null &&
                           req.result == UnityWebRequest.Result.Success &&
                           req.responseCode >= 200 &&
                           req.responseCode < 300;
            byte[] bytes = success ? req.downloadHandler?.data : null;
            string text = success ? req.downloadHandler?.text : null;
            req?.Dispose();

            if (current.QueueGeneration != _queueGeneration || !success)
            {
                current.Failed = true;
                AbortPrefetch();
                return;
            }

            if (current.Stage == NeuralPipelineStage.VoiceVoxAudioQuery)
            {
                if (string.IsNullOrWhiteSpace(text) ||
                    !VoiceVoxClient.TryBuildSynthesisUri(_voiceVoxUrl, current.SpeakerId, out Uri synUri, out _))
                {
                    current.Failed = true;
                    AbortPrefetch();
                    return;
                }

                VoiceProsodyTuning tuning = ApplyCompanionMoodProsodyToTuning(
                    VoiceProsodyMapper.GetProsodyTuning(current.Item.Emotion, _emotionProsodyEnabled, _isSpatialAsmrMode));
                float effectivePrefetchRate = ComputeEffectiveSpeechRate(current.Item.Rate);
                string tunedJson = VoiceVoxClient.ApplyProsodyToAudioQueryJson(text, effectivePrefetchRate, tuning);
                current.PhonemeTimeline = VoiceVoxClient.BuildTimelineFromAudioQueryJson(tunedJson);
                byte[] bodyBytes = Encoding.UTF8.GetBytes(tunedJson ?? string.Empty);
                var synReq = new UnityWebRequest(synUri.AbsoluteUri, UnityWebRequest.kHttpVerbPOST)
                {
                    uploadHandler = new UploadHandlerRaw(bodyBytes),
                    downloadHandler = new DownloadHandlerBuffer(),
                    redirectLimit = 0,
                    timeout = NeuralRequestTimeoutSeconds
                };
                synReq.SetRequestHeader("Content-Type", "application/json");
                current.Request = synReq;
                current.Op = synReq.SendWebRequest();
                current.Stage = NeuralPipelineStage.VoiceVoxSynthesis;
                return;
            }

            if (bytes == null || bytes.Length == 0 ||
                !WavPcmParser.TryParseWavPcm16(bytes, out float[] samples, out int channels, out int sampleRate, out _))
            {
                current.Failed = true;
                AbortPrefetch();
                return;
            }

            int frameCount = samples.Length / Math.Max(1, channels);
            AudioClip clip = AudioClip.Create("MiyukiPrefetchedTts", frameCount, channels, sampleRate, stream: false);
            clip.SetData(samples, 0);
            current.Clip = clip;
            current.Samples = samples;
            current.Channels = channels;
            current.IsReady = true;
        }

        private void AbortPrefetch()
        {
            if (_prefetch == null) return;
            if (_prefetch.Request != null)
            {
                SafeExecution.SafeAbortAndDispose(_prefetch.Request);
                _prefetch.Request = null;
                _prefetch.Op = null;
            }

            if (_prefetch.Clip != null)
            {
                if (Application.isPlaying)
                {
                    UnityEngine.Object.Destroy(_prefetch.Clip);
                }
                else
                {
                    UnityEngine.Object.DestroyImmediate(_prefetch.Clip);
                }
                _prefetch.Clip = null;
            }

            _prefetch = null;
        }

        private static float[] TryExtractReadableClipSamples(AudioClip clip)
        {
            if (clip == null || clip.samples <= 0 || clip.channels <= 0) return null;
            if (clip.loadType != AudioClipLoadType.DecompressOnLoad) return null;
            if (clip.loadState != AudioDataLoadState.Loaded) return null;
            long totalSamples = (long)clip.samples * clip.channels;
            if (totalSamples <= 0 || totalSamples > 2_400_000L) return null;
            try
            {
                var buffer = new float[(int)totalSamples];
                return clip.GetData(buffer, 0) ? buffer : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private void BuildVowelCadence(string text)
        {
            _vowelCadence.Clear();
            SpeechPhonemeCoarticulator.ExtractTextCoarticulationSequence(text, _coarticulationCues);
            if (string.IsNullOrEmpty(text))
            {
                _vowelCadence.Add("aa");
                return;
            }

            for (int i = 0; i < text.Length; i++)
            {
                char ch = char.ToLowerInvariant(text[i]);
                switch (ch)
                {
                    case 'a':
                        _vowelCadence.Add("aa");
                        break;
                    case 'i':
                    case 'y':
                        _vowelCadence.Add("ih");
                        break;
                    case 'u':
                    case 'w':
                        _vowelCadence.Add("ou");
                        break;
                    case 'e':
                        _vowelCadence.Add("ee");
                        break;
                    case 'o':
                        _vowelCadence.Add("oh");
                        break;
                    case ',':
                    case '.':
                    case '!':
                    case '?':
                    case ';':
                    case ':':
                        _vowelCadence.Add(string.Empty);
                        break;
                }
            }

            if (_vowelCadence.Count == 0)
            {
                for (int i = 0; i < Math.Min(text.Length, 16); i += 2)
                {
                    _vowelCadence.Add(VisemeCycle[(i / 2) % VisemeCycle.Length]);
                }
            }
        }

        private void HandleSpeechRequested(CompanionSpeechRequestedEvent evt)
        {
            if (!evt.SpeakVoice) return;
            SpeakInternal(
                evt.Text,
                _speechRate,
                _volume,
                evt.IsAmbient,
                bypassTtsToggle: false,
                emotion: evt.Emotion,
                spokenJapaneseText: evt.SpokenJapaneseText,
                curatedLineId: evt.CuratedLineId);
        }

        private void HandleFullscreenDndChanged(FullscreenDndChangedEvent evt)
        {
            _isDndSuppressed = evt.IsSuppressed;
            if (_isDndSuppressed && IsSpeaking && _currentSpeechIsAmbient)
            {
                Stop();
            }
        }

        private void HandleSettingsUpdated(SettingsUpdatedEvent evt)
        {
            UpdateSettings(evt.CompanionSettings, evt.DesktopSettings);
        }

        private void EnsureAudioSource()
        {
            if (_injectedAudioSource != null)
            {
                _audioSource = _injectedAudioSource;
                ApplySpatialAudioSourceSettings();
                return;
            }

            if (_audioSource != null)
            {
                ApplySpatialAudioSourceSettings();
                return;
            }

            if (_voiceEmitterGo == null)
            {
                Transform anchor = _bridge != null
                    ? (_bridge.HeadBone != null
                        ? _bridge.HeadBone
                        : (_bridge.AvatarRoot != null ? _bridge.AvatarRoot.transform : _bridge.transform))
                    : null;
                _voiceEmitterGo = new GameObject("MiyukiVoiceEmitter");
                _voiceEmitterGo.hideFlags = HideFlags.DontSave;
                if (anchor != null)
                {
                    _voiceEmitterGo.transform.SetParent(anchor, false);
                    _voiceEmitterGo.transform.localPosition = _bridge.HeadBone != null
                        ? new Vector3(0f, -0.02f, 0.05f)
                        : new Vector3(0f, 1.38f, 0.05f);
                }
            }

            _audioSource = _voiceEmitterGo.GetComponent<AudioSource>();
            if (_audioSource == null)
            {
                _audioSource = _voiceEmitterGo.AddComponent<AudioSource>();
            }
            _audioSource.playOnAwake = false;
            _audioSource.loop = false;
            ApplySpatialAudioSourceSettings();
        }

        private void AbortPendingWebRequest()
        {
            if (_pendingWebRequest != null)
            {
                SafeExecution.SafeAbortAndDispose(_pendingWebRequest);
                _pendingWebRequest = null;
                _pendingOp = null;
            }

            ClearPendingMetadata();
        }

        private void ClearPendingMetadata()
        {
            _pendingStage = NeuralPipelineStage.None;
            _pendingSpokenText = null;
            _pendingSapiFallbackText = null;
            _pendingEmotion = "neutral";
            _pendingVoicePreset = null;
            _pendingSpeakerId = 0;
            _pendingPhonemeTimeline = null;
        }

        private void DestroyActiveAudioClip()
        {
            if (_audioSource != null)
            {
                _audioSource.clip = null;
            }

            if (_activeAudioClip != null && _ownsActiveAudioClip)
            {
                if (Application.isPlaying)
                {
                    UnityEngine.Object.Destroy(_activeAudioClip);
                }
                else
                {
                    UnityEngine.Object.DestroyImmediate(_activeAudioClip);
                }
            }

            _activeAudioClip = null;
            _ownsActiveAudioClip = false;
            _activeClipSamples = null;
            _activeChannels = 0;
            _prevAcousticRms = 0f;
        }

        private static string NormalizeSpokenText(string rawText)
        {
            if (string.IsNullOrWhiteSpace(rawText)) return string.Empty;
            string clean = EmotionGestureParser.Parse(rawText).CleanText;
            return string.IsNullOrWhiteSpace(clean) ? string.Empty : clean.Trim();
        }

        private static float SanitizeFloat(float value, float fallback, float min, float max)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return fallback;
            return Mathf.Clamp(value, min, max);
        }
    }
}

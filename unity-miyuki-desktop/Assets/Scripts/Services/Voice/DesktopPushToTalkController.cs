using System;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;

namespace JoyfulPascal.Desktop.Voice
{
    /// <summary>
    /// Coordinates global Push-to-Talk (Ctrl+Shift+Space), voice-activity barge-in interrupt,
    /// microphone capture (or injected test audio capture), and local Whisper STT transcript routing.
    /// Never calls ProcessNativeMessages() redundantly (DesktopWindowController owns message pumping).
    /// </summary>
    public sealed class DesktopPushToTalkController : ICompanionModule, IDisposable
    {
        public const int MaxRecordingSeconds = 30;
        public const int RecordingSampleRate = 16000;

        public sealed class CapturedAudioBuffer
        {
            public readonly float[] Samples;
            public readonly int Channels;
            public readonly int SampleRate;

            public CapturedAudioBuffer(float[] samples, int channels, int sampleRate)
            {
                Samples = samples ?? Array.Empty<float>();
                Channels = Math.Max(1, channels);
                SampleRate = Math.Max(WavPcmParser.MinSampleRate, sampleRate);
            }
        }

        private readonly Func<bool> _startCaptureOverride;
        private readonly Func<CapturedAudioBuffer> _stopCaptureOverride;

        private CompanionContext _context;
        private CompanionEventBus _eventBus;
        private MiyukiUnityBridge _bridge;
        private IWindowNativeAdapter _windowAdapter;
        private ISttProvider _sttProvider;
        private DesktopVoiceManager _voiceManager;
        private ICompanionChatDispatcher _chatDispatcher;
        private ICompanionStorage _storage;

        private bool _initialized;
        private bool _disposed;
        private bool _pushToTalkEnabled;
        private string _whisperUrl = DesktopSettingsDto.DefaultWhisperUrl;
        private string _languageHint = "en";
        private bool _isRecording;
        private bool _isTranscribing;
        private string _activeMicDevice;
        private AudioClip _micClip;
        private CancellationTokenSource _transcribeCts;

        public string ModuleId => nameof(DesktopPushToTalkController);
        public bool IsEnabled => _pushToTalkEnabled;
        public bool IsRecording => _isRecording;
        public bool IsTranscribing => _isTranscribing;
        public Action<float[], int> OnUtterancePcmCapturedForAnalysis { get; set; }
        public string WhisperUrl => _whisperUrl;

        public DesktopPushToTalkController()
        {
        }

        public DesktopPushToTalkController(
            Func<bool> startCaptureOverride,
            Func<CapturedAudioBuffer> stopCaptureOverride)
        {
            _startCaptureOverride = startCaptureOverride;
            _stopCaptureOverride = stopCaptureOverride;
        }

        public void Initialize(CompanionContext context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
            _eventBus = context.EventBus;
            _bridge = context.Bridge;
            _windowAdapter = context.WindowAdapter ?? (context.TryGetService(out IWindowNativeAdapter adapter) ? adapter : null);

            context.TryGetService(out _sttProvider);
            context.TryGetService(out _voiceManager);
            _chatDispatcher = context.ChatDispatcher ?? (context.TryGetService(out ICompanionChatDispatcher dispatcher) ? dispatcher : null);
            context.TryGetService(out _storage);

            _transcribeCts = new CancellationTokenSource();

            if (_storage != null)
            {
                ApplySettings(_storage.LoadDesktopSettings());
            }

            if (_windowAdapter != null)
            {
                _windowAdapter.OnPushToTalkHotkeyPressed += HandlePushToTalkHotkeyPressed;
                SyncHotkeyRegistration();
            }

            _eventBus?.Subscribe<SettingsUpdatedEvent>(HandleSettingsUpdated);
            _initialized = true;
        }

        public void Tick(float deltaTime)
        {
            if (!_initialized || _disposed || !_isRecording) return;

            if (_micClip != null && !string.IsNullOrEmpty(_activeMicDevice))
            {
                int pos = Microphone.GetPosition(_activeMicDevice);
                float level = SampleRecentMicLevel(_micClip, pos);
                _bridge?.SetListening(true, Mathf.Clamp(0.35f + level * 2.5f, 0.25f, 1.0f));
                _eventBus?.Publish(new PushToTalkStateChangedEvent(true, level, "Listening..."));
            }
        }

        public void Shutdown()
        {
            if (!_initialized) return;
            _initialized = false;

            _eventBus?.Unsubscribe<SettingsUpdatedEvent>(HandleSettingsUpdated);

            if (_windowAdapter != null)
            {
                _windowAdapter.OnPushToTalkHotkeyPressed -= HandlePushToTalkHotkeyPressed;
                _windowAdapter.UnregisterPushToTalkHotkey();
            }

            CancelPendingRecordingAndTranscription();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Shutdown();
        }

        public void ApplySettings(DesktopSettingsDto settings)
        {
            if (settings == null) return;
            _pushToTalkEnabled = settings.pushToTalkEnabled;
            _whisperUrl = string.IsNullOrWhiteSpace(settings.whisperUrl)
                ? DesktopSettingsDto.DefaultWhisperUrl
                : settings.whisperUrl.Trim();
            _languageHint = string.IsNullOrWhiteSpace(settings.voiceLanguage)
                ? "en"
                : settings.voiceLanguage.Trim();

            if (_initialized)
            {
                SyncHotkeyRegistration();
            }
        }

        /// <summary>
        /// Immediately interrupts active TTS and streaming chat, enters listening state,
        /// and transitions seated posture to ChatListening when safe (guarding dance, ASMR, and standing overlay).
        /// </summary>
        public void InterruptForBargeIn(string source = "barge_in")
        {
            _eventBus?.Publish(new BargeInRequestedEvent(source));
            _voiceManager?.Stop();
            _chatDispatcher?.InterruptActiveSpeechAndChat();
            _bridge?.SetListening(true, 0.75f);

            if (_bridge != null &&
                _bridge.IsSeatedMode &&
                (_bridge.DanceController == null || !_bridge.DanceController.IsDanceActive) &&
                (_bridge.ActivityController == null ||
                 _bridge.ActivityController.CurrentActivity != MiyukiActivityState.AsmrHeadRest))
            {
                _bridge.SetActivity("ChatListening", syncCamera: false);
            }
        }

        /// <summary>
        /// Toggles Push-to-Talk recording; first call interrupts active speech/chat and starts capture,
        /// second call stops capture and dispatches transcription into chat.
        /// </summary>
        public bool TriggerPushToTalkToggle()
        {
            if (!_initialized || _disposed) return false;

            if (!_isRecording)
            {
                return BeginRecording();
            }

            StopRecordingAndTranscribeAsync().SafeFireAndForget("DesktopPushToTalkController.StopRecordingAndTranscribe");
            return false;
        }

        public bool BeginRecording()
        {
            if (_disposed || _isRecording) return false;

            InterruptForBargeIn("push_to_talk");

            bool started;
            if (_startCaptureOverride != null)
            {
                started = _startCaptureOverride();
            }
            else
            {
                started = TryStartUnityMicrophone();
            }

            if (!started)
            {
                _bridge?.SetListening(false, 0f);
                _eventBus?.Publish(new PushToTalkStateChangedEvent(false, 0f, "No microphone detected."));
                return false;
            }

            _isRecording = true;
            _eventBus?.Publish(new PushToTalkStateChangedEvent(true, 0.25f, "Listening (Ctrl+Shift+Space to send)..."));
            return true;
        }

        public async Task<string> StopRecordingAndTranscribeAsync(
            float[] overrideSamples = null,
            int overrideChannels = 1,
            int overrideSampleRate = RecordingSampleRate,
            CancellationToken ct = default)
        {
            if (!_isRecording && overrideSamples == null)
            {
                return string.Empty;
            }

            try
            {
                CapturedAudioBuffer buffer;
                if (overrideSamples != null)
                {
                    _isRecording = false;
                    buffer = new CapturedAudioBuffer(overrideSamples, overrideChannels, overrideSampleRate);
                }
                else
                {
                    _isRecording = false;
                    buffer = _stopCaptureOverride != null
                        ? (_stopCaptureOverride() ?? new CapturedAudioBuffer(Array.Empty<float>(), 1, RecordingSampleRate))
                        : StopUnityMicrophone();
                }

                _bridge?.SetListening(false, 0f);
                _eventBus?.Publish(new PushToTalkStateChangedEvent(false, 0f, "Transcribing..."));

                float[] trimmed = WavPcmParser.TrimSilence(buffer.Samples, buffer.Channels);
                if (trimmed.Length == 0 || !WavPcmParser.HasSpeechActivity(trimmed))
                {
                    _eventBus?.Publish(new PushToTalkStateChangedEvent(false, 0f, "No speech detected."));
                    return string.Empty;
                }

                Action<float[], int> pcmTap = OnUtterancePcmCapturedForAnalysis;
                if (pcmTap != null)
                {
                    try
                    {
                        float[] mono = buffer.Channels <= 1 ? trimmed : DownmixToMonoForRamAnalysis(trimmed, buffer.Channels);
                        pcmTap(mono, buffer.SampleRate > 0 ? buffer.SampleRate : RecordingSampleRate);
                    }
                    catch (Exception ex)
                    {
                        Debug.LogWarning($"[DesktopPushToTalkController] RAM vocal analysis tap skipped: {ex.Message}");
                    }
                }

                if (_sttProvider == null)
                {
                    _eventBus?.Publish(new PushToTalkStateChangedEvent(false, 0f, "Whisper STT unavailable."));
                    return string.Empty;
                }

                _isTranscribing = true;
                using var linkedCts = _transcribeCts != null
                    ? CancellationTokenSource.CreateLinkedTokenSource(_transcribeCts.Token, ct)
                    : CancellationTokenSource.CreateLinkedTokenSource(ct);

                string transcript = await _sttProvider.TranscribePcmAsync(
                    _whisperUrl,
                    trimmed,
                    buffer.Channels,
                    buffer.SampleRate,
                    _languageHint,
                    linkedCts.Token);

                string clean = string.IsNullOrWhiteSpace(transcript) ? string.Empty : transcript.Trim();
                if (clean.Length > 0)
                {
                    _eventBus?.Publish(new SttTranscriptReadyEvent(clean, _languageHint, autoSubmit: true));
                    if (_chatDispatcher != null)
                    {
                        await _chatDispatcher.SendChatMessageAsync(clean);
                    }
                }

                _eventBus?.Publish(new PushToTalkStateChangedEvent(false, 0f, clean.Length > 0 ? "Transcript sent." : "Empty transcript."));
                return clean;
            }
            catch (OperationCanceledException)
            {
                return string.Empty;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[DesktopPushToTalkController] Transcription error: {ex.Message}");
                _eventBus?.Publish(new PushToTalkStateChangedEvent(false, 0f, "Transcription failed."));
                return string.Empty;
            }
            finally
            {
                _isTranscribing = false;
            }
        }

        public async Task<bool> ProbeWhisperHealthAsync(string urlOverride = null, CancellationToken ct = default)
        {
            if (_sttProvider == null) return false;
            string url = !string.IsNullOrWhiteSpace(urlOverride) ? urlOverride.Trim() : _whisperUrl;
            using var linkedCts = _transcribeCts != null
                ? CancellationTokenSource.CreateLinkedTokenSource(_transcribeCts.Token, ct)
                : CancellationTokenSource.CreateLinkedTokenSource(ct);
            return await _sttProvider.ProbeHealthAsync(url, linkedCts.Token);
        }

        private void HandlePushToTalkHotkeyPressed()
        {
            if (!_pushToTalkEnabled || _disposed) return;
            TriggerPushToTalkToggle();
        }

        private void HandleSettingsUpdated(SettingsUpdatedEvent evt)
        {
            ApplySettings(evt.DesktopSettings);
        }

        private void SyncHotkeyRegistration()
        {
            if (_windowAdapter == null) return;
            if (_pushToTalkEnabled)
            {
                _windowAdapter.RegisterPushToTalkHotkey();
            }
            else
            {
                _windowAdapter.UnregisterPushToTalkHotkey();
            }
        }

        private void CancelPendingRecordingAndTranscription()
        {
            _isRecording = false;
            _isTranscribing = false;

            if (_micClip != null && !string.IsNullOrEmpty(_activeMicDevice))
            {
                SafeExecution.TryBestEffort(() => Microphone.End(_activeMicDevice));
                UnityEngine.Object.DestroyImmediate(_micClip);
                _micClip = null;
                _activeMicDevice = null;
            }

            if (_transcribeCts != null)
            {
                _transcribeCts.Cancel();
                _transcribeCts.Dispose();
                _transcribeCts = null;
            }

            _bridge?.SetListening(false, 0f);
        }

        private static float[] DownmixToMonoForRamAnalysis(float[] interleaved, int channels)
        {
            if (interleaved == null || channels <= 1) return interleaved;
            int frames = interleaved.Length / channels;
            var mono = new float[frames];
            float inv = 1f / channels;
            for (int f = 0; f < frames; f++)
            {
                float sum = 0f;
                int baseIdx = f * channels;
                for (int c = 0; c < channels; c++) sum += interleaved[baseIdx + c];
                mono[f] = sum * inv;
            }
            return mono;
        }

        private bool TryStartUnityMicrophone()
        {
            try
            {
                string[] devices = Microphone.devices;
                if (devices == null || devices.Length == 0)
                {
                    return false;
                }

                _activeMicDevice = devices[0];
                _micClip = Microphone.Start(_activeMicDevice, false, MaxRecordingSeconds, RecordingSampleRate);
                return _micClip != null;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[DesktopPushToTalkController] Could not start microphone: {ex.Message}");
                _micClip = null;
                _activeMicDevice = null;
                return false;
            }
        }

        private CapturedAudioBuffer StopUnityMicrophone()
        {
            if (_micClip == null || string.IsNullOrEmpty(_activeMicDevice))
            {
                return new CapturedAudioBuffer(Array.Empty<float>(), 1, RecordingSampleRate);
            }

            try
            {
                if (Microphone.devices == null || Microphone.devices.Length == 0)
                {
                    return new CapturedAudioBuffer(Array.Empty<float>(), 1, RecordingSampleRate);
                }

                int pos = Microphone.GetPosition(_activeMicDevice);
                Microphone.End(_activeMicDevice);

                int channels = Math.Max(1, _micClip.channels);
                int rate = Math.Max(WavPcmParser.MinSampleRate, _micClip.frequency);
                int frameCount = pos > 0 ? Math.Min(pos, _micClip.samples) : _micClip.samples;
                if (frameCount <= 0)
                {
                    return new CapturedAudioBuffer(Array.Empty<float>(), channels, rate);
                }

                var data = new float[frameCount * channels];
                _micClip.GetData(data, 0);
                return new CapturedAudioBuffer(data, channels, rate);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[DesktopPushToTalkController] StopUnityMicrophone warning: {ex.Message}");
                return new CapturedAudioBuffer(Array.Empty<float>(), 1, RecordingSampleRate);
            }
            finally
            {
                if (_micClip != null)
                {
                    if (Application.isPlaying) UnityEngine.Object.Destroy(_micClip);
                    else UnityEngine.Object.DestroyImmediate(_micClip);
                    _micClip = null;
                }
                _activeMicDevice = null;
            }
        }

        private static float SampleRecentMicLevel(AudioClip clip, int writePos)
        {
            if (clip == null || writePos <= 0 || clip.samples <= 0) return 0f;
            int channels = Math.Max(1, clip.channels);
            int framesToRead = Math.Min(320, writePos);
            int offset = Math.Max(0, writePos - framesToRead);
            var buf = new float[framesToRead * channels];
            if (!clip.GetData(buf, offset)) return 0f;
            return WavPcmParser.ComputeRms(buf);
        }
    }
}

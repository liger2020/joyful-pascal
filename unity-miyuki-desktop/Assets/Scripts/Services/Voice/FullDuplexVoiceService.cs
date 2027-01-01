using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;

namespace JoyfulPascal.Desktop.Voice
{
    /// <summary>
    /// Continuous 16 kHz looping Unity Microphone capture implementation for Full-Duplex Voice.
    /// </summary>
    public sealed class UnityFullDuplexMicCapture : IFullDuplexAudioCapture
    {
        private AudioClip _clip;
        private string _deviceName = string.Empty;
        private int _sampleRate = 16000;
        private int _channels = 1;
        private int _lastReadFramePos;
        private float[] _readScratch = Array.Empty<float>();
        private bool _isCapturing;
        private bool _disposed;

        public bool IsCapturing => _isCapturing && _clip != null;
        public int SampleRate => _sampleRate;
        public int Channels => 1;
        public string ActiveDeviceName => _deviceName;

        public IReadOnlyList<string> GetAvailableDevices()
        {
            try
            {
                string[] devices = Microphone.devices;
                return devices != null ? (IReadOnlyList<string>)devices : Array.Empty<string>();
            }
            catch (Exception)
            {
                return Array.Empty<string>();
            }
        }

        public bool Start(string deviceName, int sampleRate = 16000, int ringBufferSeconds = 10)
        {
            Stop();
            if (_disposed) return false;

            try
            {
                IReadOnlyList<string> devices = GetAvailableDevices();
                if (devices.Count == 0) return false;

                string chosen = string.Empty;
                if (!string.IsNullOrWhiteSpace(deviceName))
                {
                    string target = deviceName.Trim();
                    for (int i = 0; i < devices.Count; i++)
                    {
                        if (string.Equals(devices[i], target, StringComparison.OrdinalIgnoreCase))
                        {
                            chosen = devices[i];
                            break;
                        }
                    }
                }
                if (string.IsNullOrEmpty(chosen))
                {
                    chosen = devices[0];
                }

                int safeRate = Math.Clamp(sampleRate, WavPcmParser.MinSampleRate, WavPcmParser.MaxSampleRate);
                int safeSec = Math.Clamp(ringBufferSeconds, 2, 30);
                _clip = Microphone.Start(chosen, true, safeSec, safeRate);
                if (_clip == null) return false;

                _deviceName = chosen;
                _sampleRate = _clip.frequency > 0 ? _clip.frequency : safeRate;
                _channels = Math.Max(1, _clip.channels);
                _lastReadFramePos = 0;
                _isCapturing = true;
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[UnityFullDuplexMicCapture] Failed to start microphone: {ex.Message}");
                Stop();
                return false;
            }
        }

        public void Stop()
        {
            _isCapturing = false;
            if (!string.IsNullOrEmpty(_deviceName))
            {
                string dev = _deviceName;
                SafeExecution.TryBestEffort(() => Microphone.End(dev));
                _deviceName = string.Empty;
            }
            if (_clip != null)
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(_clip);
                else UnityEngine.Object.DestroyImmediate(_clip);
                _clip = null;
            }
            _lastReadFramePos = 0;
        }

        public int ReadNewSamples(float[] destination, int maxSamples)
        {
            if (!_isCapturing || _clip == null || destination == null || maxSamples <= 0) return 0;
            int clipFrames = _clip.samples;
            if (clipFrames <= 0) return 0;

            int writePos = Microphone.GetPosition(_deviceName);
            if (writePos < 0 || writePos == _lastReadFramePos) return 0;

            int availableFrames = writePos >= _lastReadFramePos
                ? writePos - _lastReadFramePos
                : (clipFrames - _lastReadFramePos) + writePos;

            int framesToRead = Math.Min(availableFrames, Math.Min(maxSamples, destination.Length));
            if (framesToRead <= 0) return 0;

            int neededInterleaved = framesToRead * _channels;
            if (_readScratch.Length < neededInterleaved)
            {
                _readScratch = new float[neededInterleaved];
            }

            if (_lastReadFramePos + framesToRead <= clipFrames)
            {
                if (!_clip.GetData(_readScratch, _lastReadFramePos)) return 0;
                DownmixRange(_readScratch, 0, framesToRead, _channels, destination, 0);
            }
            else
            {
                int firstPart = clipFrames - _lastReadFramePos;
                int secondPart = framesToRead - firstPart;
                var firstBuf = new float[firstPart * _channels];
                var secondBuf = new float[secondPart * _channels];
                if (!_clip.GetData(firstBuf, _lastReadFramePos) || !_clip.GetData(secondBuf, 0)) return 0;
                DownmixRange(firstBuf, 0, firstPart, _channels, destination, 0);
                DownmixRange(secondBuf, 0, secondPart, _channels, destination, firstPart);
            }

            _lastReadFramePos = (_lastReadFramePos + framesToRead) % clipFrames;
            return framesToRead;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Stop();
        }

        private static void DownmixRange(float[] src, int srcOffset, int frames, int channels, float[] dst, int dstOffset)
        {
            if (channels <= 1)
            {
                Array.Copy(src, srcOffset, dst, dstOffset, frames);
                return;
            }

            for (int f = 0; f < frames; f++)
            {
                float sum = 0f;
                int baseIdx = srcOffset + f * channels;
                for (int c = 0; c < channels; c++)
                {
                    sum += src[baseIdx + c];
                }
                dst[dstOffset + f] = sum / channels;
            }
        }
    }

    /// <summary>
    /// Full-Duplex continuous 16 kHz Voice Activity Detection, Echo-Gate Barge-In Guard,
    /// natural back-channel micro-reactions, and strict Option 1 ASMR Head-Rest guard.
    /// Registered as a non-module service via CompanionContext.RegisterService.
    /// </summary>
    public sealed class FullDuplexVoiceService : IDisposable
    {
        public const int CaptureSampleRate = 16000;
        public const int RingBufferSeconds = 10;
        public const int WindowDurationMs = 20;
        public const int WindowSamples = CaptureSampleRate * WindowDurationMs / 1000; // 320 samples
        public const int RequiredBargeInWindows = 3;
        public const float MinBargeInMultiplier = 3.0f;
        public const float MaxBargeInMultiplier = 6.0f;
        public const float MinSpeechZcr = 0.002f;
        public const float MaxSpeechZcr = 0.48f;
        public const int MaxUtteranceSeconds = 20;
        public const float DefaultBackChannelIntervalSeconds = 1.8f;
        public const float DefaultBackChannelCooldownSeconds = 4.0f;

        private readonly MiyukiUnityBridge _bridge;
        private readonly DesktopVoiceManager _voiceManager;
        private readonly DesktopPushToTalkController _pttController;
        private readonly ISttProvider _sttProvider;
        private readonly Func<ICompanionChatDispatcher> _chatDispatcherResolver;
        private readonly CompanionEventBus _eventBus;
        private readonly IFullDuplexAudioCapture _capture;
        private readonly bool _ownsCapture;
        private readonly Func<bool> _isTtsSpeakingProbe;
        private readonly HttpClient _httpClient;

        private readonly FullDuplexState _state = new FullDuplexState();
        private readonly float[] _captureReadBuffer = new float[CaptureSampleRate]; // up to 1s per tick
        private float[] _windowAccumRing = new float[WindowSamples * 4];
        private int _windowAccumRead;
        private int _windowAccumCount;
        private readonly List<float> _utteranceBuffer = new List<float>(CaptureSampleRate * 4);
        private readonly Queue<float[]> _preRollWindows = new Queue<float[]>(RequiredBargeInWindows + 1);
        private float[] _windowSlice = new float[WindowSamples];
        private float[] _acWindowSlice = new float[WindowSamples];

        private string _whisperUrl = DesktopSettingsDto.DefaultWhisperUrl;
        private string _languageHint = "en";
        private string _backChannelLoopbackUrl = string.Empty;
        private int _consecutiveElevatedBargeInWindows;
        private int _silentHangoverMs;
        private float _activeSpeechDurationSec;
        private float _backChannelCooldownSec;
        private float _backChannelSmileRemainingSec;
        private int _inFlightTranscriptions;
        private bool _wasSuppressedByAsmr;
        private CancellationTokenSource _cts;
        private bool _disposed;

        public FullDuplexVoiceService(
            MiyukiUnityBridge bridge,
            DesktopVoiceManager voiceManager,
            DesktopPushToTalkController pttController,
            ISttProvider sttProvider,
            Func<ICompanionChatDispatcher> chatDispatcherResolver,
            CompanionEventBus eventBus = null,
            IFullDuplexAudioCapture audioCaptureOverride = null,
            Func<bool> isTtsSpeakingProbe = null)
        {
            _bridge = bridge;
            _voiceManager = voiceManager;
            _pttController = pttController;
            _sttProvider = sttProvider;
            _chatDispatcherResolver = chatDispatcherResolver;
            _eventBus = eventBus;
            _capture = audioCaptureOverride ?? new UnityFullDuplexMicCapture();
            _ownsCapture = audioCaptureOverride == null;
            _isTtsSpeakingProbe = isTtsSpeakingProbe ?? (() => _voiceManager != null && _voiceManager.IsSpeaking);
            _httpClient = new HttpClient(
                new HttpClientHandler
                {
                    AllowAutoRedirect = false,
                    UseProxy = false,
                    UseCookies = false
                },
                disposeHandler: true)
            {
                Timeout = TimeSpan.FromSeconds(2),
                MaxResponseContentBufferSize = 256 * 1024
            };
            _cts = new CancellationTokenSource();
            _eventBus?.Subscribe<SettingsUpdatedEvent>(HandleSettingsUpdated);
        }

        public FullDuplexState State => _state;
        public bool IsEnabled => _state.IsEnabled;
        public bool IsUserSpeaking => _state.IsUserSpeaking;
        public bool IsSuppressedByAsmr => IsAsmrHeadRestActive();
        private float _ambientNoiseFloorRms;

        public string BackChannelLoopbackUrl => _backChannelLoopbackUrl;
        public Action<float[], int> OnUtterancePcmCapturedForAnalysis { get; set; }
        public Func<string> LanguageHintOverrideProvider { get; set; }
        public Func<float[], int, string, bool> ShadowingUtteranceIntercept { get; set; }
        public Action<float> OnMicRmsSampleForSleepSanctuary { get; set; }
        public Action<float[], int, int> OnMicWindowPcmForDuetCoach { get; set; }
        public Func<bool> IsDuetCoachCaptureActiveProbe { get; set; }
        public float AmbientNoiseFloorRms => _ambientNoiseFloorRms;
        public float EffectiveVadThreshold => Math.Min(0.18f, Math.Max(_state.VadThreshold, _ambientNoiseFloorRms * 2.4f));

        public IReadOnlyList<string> GetAvailableMicrophoneDevices()
        {
            return _capture.GetAvailableDevices();
        }

        public void ApplySettings(DesktopSettingsDto settings)
        {
            if (settings == null) return;
            _whisperUrl = string.IsNullOrWhiteSpace(settings.whisperUrl)
                ? DesktopSettingsDto.DefaultWhisperUrl
                : settings.whisperUrl.Trim();
            _languageHint = string.IsNullOrWhiteSpace(settings.voiceLanguage)
                ? "en"
                : settings.voiceLanguage.Trim();
            float mult = float.IsFinite(settings.fullDuplexBargeInMultiplier)
                ? Math.Clamp(settings.fullDuplexBargeInMultiplier, MinBargeInMultiplier, MaxBargeInMultiplier)
                : MinBargeInMultiplier;
            _state.BargeInMultiplier = mult;
            _state.BackChannelEnabled = settings.fullDuplexBackChannelEnabled;
            string desiredMic = settings.fullDuplexMicDevice != null ? settings.fullDuplexMicDevice.Trim() : string.Empty;
            if (!string.Equals(_state.SelectedDeviceName, desiredMic, StringComparison.Ordinal))
            {
                _state.SelectedDeviceName = desiredMic;
                if (_state.IsEnabled)
                {
                    Stop();
                    Start(_state.SelectedDeviceName);
                    return;
                }
            }
            PublishStateChanged();
        }

        public void ConfigureVad(float vadThreshold, float bargeInMultiplier = 3.0f, int hangoverMs = 650)
        {
            _state.VadThreshold = float.IsFinite(vadThreshold) ? Math.Clamp(vadThreshold, 0.005f, 0.25f) : 0.025f;
            _state.BargeInMultiplier = float.IsFinite(bargeInMultiplier)
                ? Math.Clamp(bargeInMultiplier, MinBargeInMultiplier, MaxBargeInMultiplier)
                : MinBargeInMultiplier;
            _state.HangoverMs = Math.Clamp(hangoverMs, 200, 2000);
            _ambientNoiseFloorRms = 0f;
        }

        public void SetBackChannelEnabled(bool enabled)
        {
            _state.BackChannelEnabled = enabled;
            PublishStateChanged();
        }

        public bool SetBackChannelLoopbackUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                _backChannelLoopbackUrl = string.Empty;
                return true;
            }
            if (!LoopbackUrlValidator.IsValidLoopbackUrl(url))
            {
                return false;
            }
            _backChannelLoopbackUrl = url.Trim();
            return true;
        }

        public bool SelectMicrophoneDevice(string deviceName)
        {
            _state.SelectedDeviceName = deviceName != null ? deviceName.Trim() : string.Empty;
            if (_state.IsEnabled)
            {
                Stop();
                return Start(_state.SelectedDeviceName);
            }
            PublishStateChanged();
            return true;
        }

        public bool SetEnabled(bool enabled)
        {
            if (enabled) return Start(_state.SelectedDeviceName);
            Stop();
            return false;
        }

        public bool Start(string deviceNameOverride = null)
        {
            if (_disposed) return false;
            if (!string.IsNullOrWhiteSpace(deviceNameOverride))
            {
                _state.SelectedDeviceName = deviceNameOverride.Trim();
            }

            if (_state.IsEnabled && _capture.IsCapturing) return true;

            ResetUtteranceTracking();
            bool started = _capture.Start(_state.SelectedDeviceName, CaptureSampleRate, RingBufferSeconds);
            if (!started)
            {
                _state.IsEnabled = false;
                _state.IsListening = false;
                _state.StatusMessage = "No microphone detected";
                PublishStateChanged();
                return false;
            }

            bool asmrActive = IsAsmrHeadRestActive();
            _state.SelectedDeviceName = _capture.ActiveDeviceName;
            _state.IsEnabled = true;
            _state.IsListening = !asmrActive;
            _state.IsSuppressedByAsmr = asmrActive;
            _wasSuppressedByAsmr = asmrActive;
            _state.StatusMessage = asmrActive
                ? "Paused during ASMR Rest"
                : $"Listening ({_state.SelectedDeviceName})";
            PublishStateChanged();
            return true;
        }

        public void Stop()
        {
            _capture.Stop();
            ResetUtteranceTracking();
            ClearBackChannelSmileIfActive();
            _state.IsEnabled = false;
            _state.IsListening = false;
            _state.IsUserSpeaking = false;
            _state.IsSuppressedByAsmr = IsAsmrHeadRestActive();
            _wasSuppressedByAsmr = false;
            _state.InputRms = 0f;
            _state.ZeroCrossingRate = 0f;
            _state.StatusMessage = "Full-Duplex Off";

            if (!IsAsmrHeadRestActive())
            {
                _bridge?.SetListening(false, 0f);
            }
            if (!_disposed) PublishStateChanged();
        }

        public void Tick(float deltaTime)
        {
            if (_disposed || !_state.IsEnabled || !_capture.IsCapturing) return;

            float safeDt = Mathf.Clamp(deltaTime, 0f, 0.25f);
            if (_backChannelCooldownSec > 0f)
            {
                _backChannelCooldownSec = Math.Max(0f, _backChannelCooldownSec - safeDt);
            }
            if (_backChannelSmileRemainingSec > 0f)
            {
                _backChannelSmileRemainingSec = Math.Max(0f, _backChannelSmileRemainingSec - safeDt);
                if (_backChannelSmileRemainingSec <= 0f)
                {
                    _bridge?.SetMicroExpression("softCatSmile", 0f);
                }
            }

            bool asmrActive = IsAsmrHeadRestActive();
            _state.IsSuppressedByAsmr = asmrActive;
            if (asmrActive)
            {
                // Option 1 Visible-Hands ASMR guard: immediately cancel active utterance even if 0 new samples arrived
                bool needsNotify = !_wasSuppressedByAsmr || _state.IsUserSpeaking;
                if (_state.IsUserSpeaking || _utteranceBuffer.Count > 0 || _windowAccumCount > 0)
                {
                    ResetUtteranceTracking();
                    _state.IsUserSpeaking = false;
                }
                ClearBackChannelSmileIfActive();
                _bridge?.SetListening(false, 0f);
                _state.IsListening = false;
                _state.InputRms = 0f;
                _state.ZeroCrossingRate = 0f;
                _state.StatusMessage = "Paused during ASMR Rest";
                _wasSuppressedByAsmr = true;

                // Drain any pending mic samples silently so stale audio never leaks when leaving ASMR.
                // Feature #17 (C6): When opt-in sleep breath pacing is subscribed, emit scalar RMS only
                // (VAD/STT/barge-in remain 100% suppressed and zero raw PCM is retained).
                Action<float> sleepRmsTap = OnMicRmsSampleForSleepSanctuary;
                for (int pass = 0; pass < 8; pass++)
                {
                    int dropped = _capture.ReadNewSamples(_captureReadBuffer, _captureReadBuffer.Length);
                    if (dropped > 0 && sleepRmsTap != null)
                    {
                        if (_acWindowSlice.Length < dropped) _acWindowSlice = new float[dropped];
                        RemoveDcOffset(_captureReadBuffer, _acWindowSlice, dropped);
                        sleepRmsTap(WavPcmParser.ComputeRms(_acWindowSlice, 0, dropped));
                    }
                    if (dropped < _captureReadBuffer.Length) break;
                }
                if (needsNotify) PublishStateChanged();
                return;
            }
            else if (_wasSuppressedByAsmr)
            {
                _wasSuppressedByAsmr = false;
                _state.IsListening = true;
                _state.StatusMessage = $"Listening ({_state.SelectedDeviceName})";
                PublishStateChanged();
            }

            if (_pttController != null && _pttController.IsRecording)
            {
                // Yield microphone ownership to explicit Push-to-Talk recording to avoid duplicate dispatch
                if (_state.IsUserSpeaking || _utteranceBuffer.Count > 0)
                {
                    ResetUtteranceTracking();
                    _state.IsUserSpeaking = false;
                }
                for (int pass = 0; pass < 8; pass++)
                {
                    int dropped = _capture.ReadNewSamples(_captureReadBuffer, _captureReadBuffer.Length);
                    if (dropped < _captureReadBuffer.Length) break;
                }
                return;
            }

            int windowSize = Math.Max(64, _capture.SampleRate * WindowDurationMs / 1000);
            if (_windowSlice.Length < windowSize)
            {
                _windowSlice = new float[windowSize];
            }
            for (int pass = 0; pass < 8; pass++)
            {
                int samplesRead = _capture.ReadNewSamples(_captureReadBuffer, _captureReadBuffer.Length);
                if (samplesRead <= 0) break;

                EnqueueAccumulatorSamples(_captureReadBuffer, samplesRead);

                while (_windowAccumCount >= windowSize)
                {
                    DequeueAccumulatorWindow(_windowSlice, windowSize);
                    ProcessVadWindow(_windowSlice, windowSize);
                }

                if (samplesRead < _captureReadBuffer.Length) break;
            }
        }

        private void EnqueueAccumulatorSamples(float[] source, int count)
        {
            if (count <= 0) return;
            int required = _windowAccumCount + count;
            if (required > _windowAccumRing.Length)
            {
                int nextCap = Math.Max(_windowAccumRing.Length * 2, required);
                var grown = new float[nextCap];
                CopyFromRing(_windowAccumRing, _windowAccumRead, _windowAccumCount, grown);
                _windowAccumRing = grown;
                _windowAccumRead = 0;
            }

            int cap = _windowAccumRing.Length;
            int writePos = (_windowAccumRead + _windowAccumCount) % cap;
            int firstPart = Math.Min(count, cap - writePos);
            Array.Copy(source, 0, _windowAccumRing, writePos, firstPart);
            int remainder = count - firstPart;
            if (remainder > 0)
            {
                Array.Copy(source, firstPart, _windowAccumRing, 0, remainder);
            }
            _windowAccumCount += count;
        }

        private void DequeueAccumulatorWindow(float[] dest, int count)
        {
            CopyFromRing(_windowAccumRing, _windowAccumRead, count, dest);
            _windowAccumRead = (_windowAccumRead + count) % _windowAccumRing.Length;
            _windowAccumCount -= count;
            if (_windowAccumCount == 0) _windowAccumRead = 0;
        }

        private static void CopyFromRing(float[] ring, int readPos, int count, float[] dest)
        {
            if (count <= 0) return;
            int firstPart = Math.Min(count, ring.Length - readPos);
            Array.Copy(ring, readPos, dest, 0, firstPart);
            int remainder = count - firstPart;
            if (remainder > 0)
            {
                Array.Copy(ring, 0, dest, firstPart, remainder);
            }
        }

        /// <summary>
        /// Computes zero-crossing rate in [0, 1] over a mono sample buffer.
        /// </summary>
        public static float ComputeZeroCrossingRate(float[] samples, int count = -1)
        {
            if (samples == null || samples.Length < 2) return 0f;
            int len = count < 0 ? samples.Length : Math.Min(samples.Length, count);
            if (len < 2) return 0f;

            int crossings = 0;
            float prev = samples[0];
            if (!float.IsFinite(prev)) prev = 0f;
            for (int i = 1; i < len; i++)
            {
                float cur = samples[i];
                if (!float.IsFinite(cur)) cur = 0f;
                if ((prev >= 0f && cur < 0f) || (prev < 0f && cur >= 0f))
                {
                    crossings++;
                }
                prev = cur;
            }
            return crossings / (float)(len - 1);
        }

        private void ProcessVadWindow(float[] window, int len)
        {
            // Remove per-window DC offset before energy & ZCR analysis so DC-biased microphones neither
            // falsely trigger VAD nor mask real speech zero-crossings.
            if (_acWindowSlice.Length < len) _acWindowSlice = new float[len];
            RemoveDcOffset(window, _acWindowSlice, len);

            float rms = WavPcmParser.ComputeRms(_acWindowSlice, 0, len);
            float zcr = ComputeZeroCrossingRate(_acWindowSlice, len);
            _state.InputRms = rms;
            _state.ZeroCrossingRate = zcr;
            OnMicRmsSampleForSleepSanctuary?.Invoke(rms);
            Action<float[], int, int> duetTap = OnMicWindowPcmForDuetCoach;
            if (duetTap != null && !IsAsmrHeadRestActive())
            {
                try { duetTap(_acWindowSlice, len, _capture.SampleRate > 0 ? _capture.SampleRate : CaptureSampleRate); }
                catch (Exception ex) { Debug.LogWarning($"[FullDuplexVoiceService] Duet coach RAM tap skipped: {ex.Message}"); }
            }
            // While Live Vocal Duet Coach is actively tracking singing, keep mic feed RAM-only and skip Whisper STT chat dispatch
            if (IsDuetCoachCaptureActiveProbe != null && IsDuetCoachCaptureActiveProbe())
            {
                if (_state.IsUserSpeaking || _utteranceBuffer.Count > 0)
                {
                    ResetUtteranceTracking();
                    _state.IsUserSpeaking = false;
                }
                return;
            }

            bool zcrInSpeechBand = zcr >= MinSpeechZcr && zcr <= MaxSpeechZcr;
            bool ttsSpeaking = _isTtsSpeakingProbe();

            if (ttsSpeaking && !_state.IsUserSpeaking)
            {
                // Echo-Gate Barge-In Guard: require >= 3.0x threshold across >= 3 consecutive 20 ms windows
                float bargeInThreshold = _state.VadThreshold * Math.Max(MinBargeInMultiplier, _state.BargeInMultiplier);
                if (rms >= bargeInThreshold && zcrInSpeechBand)
                {
                    _consecutiveElevatedBargeInWindows++;
                    PushPreRoll(window, len);

                    if (_consecutiveElevatedBargeInWindows >= RequiredBargeInWindows)
                    {
                        _consecutiveElevatedBargeInWindows = 0;
                        TriggerBargeInAndBeginUtterance();
                    }
                }
                else
                {
                    _consecutiveElevatedBargeInWindows = 0;
                    _preRollWindows.Clear();
                }
                return;
            }

            _consecutiveElevatedBargeInWindows = 0;
            float effectiveThreshold = EffectiveVadThreshold;
            bool isVoiceActive = rms >= effectiveThreshold && zcrInSpeechBand;

            if (!_state.IsUserSpeaking)
            {
                if (!isVoiceActive && zcr <= MaxSpeechZcr && rms < Math.Max(effectiveThreshold, _state.VadThreshold * 2.0f))
                {
                    // Slow ambient noise-floor EMA (~0.5s time constant) so steady fan/AC hum raises
                    // EffectiveVadThreshold without letting Nyquist hiss or DC spikes corrupt the floor.
                    _ambientNoiseFloorRms = _ambientNoiseFloorRms <= 1e-5f
                        ? rms * 0.25f
                        : (_ambientNoiseFloorRms * 0.96f + rms * 0.04f);
                }
                PushPreRoll(window, len);
                if (isVoiceActive)
                {
                    BeginUtteranceFromPreRoll();
                }
                return;
            }

            // Currently inside an active user utterance
            AppendWindowToUtterance(window, len);
            float listeningLevel = Mathf.Clamp(0.30f + rms * 4.5f, 0.25f, 1.0f);
            _bridge?.SetListening(true, listeningLevel);

            if (isVoiceActive)
            {
                _silentHangoverMs = 0;
                _activeSpeechDurationSec += WindowDurationMs / 1000f;

                if (_state.BackChannelEnabled &&
                    _activeSpeechDurationSec >= DefaultBackChannelIntervalSeconds &&
                    _backChannelCooldownSec <= 0f)
                {
                    TriggerNaturalBackChannel(rms);
                }
            }
            else
            {
                _silentHangoverMs += WindowDurationMs;
            }

            int maxSamples = Math.Max(CaptureSampleRate, _capture.SampleRate * MaxUtteranceSeconds);
            if (_silentHangoverMs >= _state.HangoverMs || _utteranceBuffer.Count >= maxSamples)
            {
                FinalizeAndDispatchUtterance();
            }
        }

        private void TriggerBargeInAndBeginUtterance()
        {
            if (IsAsmrHeadRestActive()) return;

            _state.BargeInCount++;
            _state.StatusMessage = "Barge-in detected";

            if (_pttController != null)
            {
                _pttController.InterruptForBargeIn("full_duplex_vad");
            }
            else
            {
                _eventBus?.Publish(new BargeInRequestedEvent("full_duplex_vad"));
                _voiceManager?.Stop();
                _chatDispatcherResolver?.Invoke()?.InterruptActiveSpeechAndChat();
            }

            BeginUtteranceFromPreRoll();
            PublishStateChanged();
        }

        private void BeginUtteranceFromPreRoll()
        {
            _utteranceBuffer.Clear();
            while (_preRollWindows.Count > 0)
            {
                float[] chunk = _preRollWindows.Dequeue();
                for (int i = 0; i < chunk.Length; i++)
                {
                    _utteranceBuffer.Add(chunk[i]);
                }
            }
            _state.IsUserSpeaking = true;
            _silentHangoverMs = 0;
            _activeSpeechDurationSec = 0f;
            _state.StatusMessage = "Hearing speech...";
            _bridge?.SetListening(true, 0.65f);
            PublishStateChanged();
        }

        private void TriggerNaturalBackChannel(float rms)
        {
            if (IsAsmrHeadRestActive()) return;
            if (_bridge?.DanceController != null && _bridge.DanceController.IsDanceActive) return;

            _state.BackChannelCount++;
            _state.LastBackChannelCue = "mmhm";
            _backChannelCooldownSec = DefaultBackChannelCooldownSeconds;
            _backChannelSmileRemainingSec = 1.2f;

            _bridge?.SetMicroExpression("softCatSmile", 0.52f);
            if (_bridge != null && CanTriggerBackChannelNod(_bridge.CurrentGesture))
            {
                _bridge.SetGesture("Nod", 1.0f);
            }

            if (!string.IsNullOrEmpty(_backChannelLoopbackUrl) &&
                LoopbackUrlValidator.IsValidLoopbackUrl(_backChannelLoopbackUrl))
            {
                SendBackChannelLoopbackAsync(_backChannelLoopbackUrl, rms, _cts.Token)
                    .SafeFireAndForget("FullDuplexVoiceService.BackChannelLoopback");
            }
        }

        public async Task<bool> SendBackChannelLoopbackAsync(string url, float rms, CancellationToken ct)
        {
            if (_disposed || !LoopbackUrlValidator.IsValidLoopbackUrl(url))
            {
                return false;
            }
            try
            {
                string payload = MiniJson.Serialize(new Dictionary<string, object>
                {
                    { "event", "backchannel" },
                    { "cue", "mmhm" },
                    { "rms", Math.Round(rms, 4) }
                }, prettyPrint: false);
                using var request = new HttpRequestMessage(HttpMethod.Post, url)
                {
                    Content = new StringContent(payload, Encoding.UTF8, "application/json")
                };
                using HttpResponseMessage response = await _httpClient
                    .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct)
                    .ConfigureAwait(false);
                return response.IsSuccessStatusCode;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException || ex is InvalidOperationException || ex is ObjectDisposedException)
            {
                // Optional local CSM-1B/Moshi sidecar offline; silently continue
                return false;
            }
        }

        private void FinalizeAndDispatchUtterance()
        {
            float[] rawSamples = _utteranceBuffer.ToArray();
            int sampleRate = _capture.SampleRate > 0 ? _capture.SampleRate : CaptureSampleRate;
            ResetUtteranceTracking();
            _state.IsUserSpeaking = false;
            _bridge?.SetListening(false, 0f);

            RemoveDcOffsetInPlace(rawSamples);
            float[] trimmed = WavPcmParser.TrimSilence(rawSamples, 1, _state.VadThreshold * 0.5f);
            if (trimmed.Length == 0 || !WavPcmParser.HasSpeechActivity(trimmed, _state.VadThreshold * 0.7f))
            {
                _state.StatusMessage = $"Listening ({_state.SelectedDeviceName})";
                PublishStateChanged();
                return;
            }

            _state.UtteranceCount++;
            _state.StatusMessage = "Transcribing...";
            PublishStateChanged();

            Action<float[], int> pcmTap = OnUtterancePcmCapturedForAnalysis;
            if (pcmTap != null)
            {
                try { pcmTap(trimmed, sampleRate); }
                catch (Exception ex) { Debug.LogWarning($"[FullDuplexVoiceService] RAM vocal analysis tap skipped: {ex.Message}"); }
            }

            TranscribeAndDispatchAsync(trimmed, sampleRate, _cts.Token)
                .SafeFireAndForget("FullDuplexVoiceService.TranscribeAndDispatch");
        }

        private async Task TranscribeAndDispatchAsync(float[] pcmSamples, int sampleRate, CancellationToken ct)
        {
            if (_disposed || _sttProvider == null)
            {
                _state.StatusMessage = _sttProvider == null ? "STT unavailable" : "Stopped";
                PublishStateChanged();
                return;
            }

            Interlocked.Increment(ref _inFlightTranscriptions);
            _state.IsTranscribing = true;
            try
            {
                string overrideHint = LanguageHintOverrideProvider?.Invoke();
                string effectiveLangHint = !string.IsNullOrWhiteSpace(overrideHint) ? overrideHint.Trim() : _languageHint;
                string transcript = await _sttProvider.TranscribePcmAsync(
                    _whisperUrl,
                    pcmSamples,
                    1,
                    sampleRate,
                    effectiveLangHint,
                    ct);

                string clean = string.IsNullOrWhiteSpace(transcript) ? string.Empty : transcript.Trim();
                Func<float[], int, string, bool> shadowIntercept = ShadowingUtteranceIntercept;
                if (shadowIntercept != null && !_disposed && !IsAsmrHeadRestActive() && shadowIntercept(pcmSamples, sampleRate, clean))
                {
                    _state.LastTranscript = clean;
                    _state.StatusMessage = clean.Length > 0
                        ? $"Shadowed: {(clean.Length > 28 ? clean.Substring(0, 28) + "..." : clean)}"
                        : "Shadowed audio evaluated";
                    return;
                }

                if (clean.Length > 0 && !_disposed && _state.IsEnabled && !IsAsmrHeadRestActive())
                {
                    _state.LastTranscript = clean;
                    _state.StatusMessage = $"Heard: {(clean.Length > 32 ? clean.Substring(0, 32) + "..." : clean)}";
                    _eventBus?.Publish(new SttTranscriptReadyEvent(clean, effectiveLangHint, autoSubmit: true));
                    ICompanionChatDispatcher dispatcher = _chatDispatcherResolver?.Invoke();
                    if (dispatcher != null)
                    {
                        await dispatcher.SendChatMessageAsync(clean);
                    }
                }
                else if (!_disposed && _state.IsEnabled)
                {
                    _state.StatusMessage = IsAsmrHeadRestActive()
                        ? "Paused during ASMR Rest"
                        : $"Listening ({_state.SelectedDeviceName})";
                }
            }
            catch (OperationCanceledException)
            {
                // Expected during shutdown
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[FullDuplexVoiceService] STT dispatch warning: {ex.Message}");
                if (!_disposed) _state.StatusMessage = "STT failed";
            }
            finally
            {
                int remaining = Interlocked.Decrement(ref _inFlightTranscriptions);
                _state.IsTranscribing = remaining > 0;
                if (!_disposed) PublishStateChanged();
            }
        }

        private bool IsAsmrHeadRestActive()
        {
            if (_bridge?.ActivityController != null &&
                _bridge.ActivityController.CurrentActivity == MiyukiActivityState.AsmrHeadRest)
            {
                return true;
            }
            return _bridge != null &&
                   string.Equals(_bridge.CurrentGesture, "Desk_HeadRest_ASMR_Loop", StringComparison.OrdinalIgnoreCase);
        }

        private static bool CanTriggerBackChannelNod(string currentGesture)
        {
            if (string.IsNullOrWhiteSpace(currentGesture)) return true;
            return string.Equals(currentGesture, "Idle", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(currentGesture, "Seated_Idle_Breathe", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(currentGesture, "Seated_Chat_Listen", StringComparison.OrdinalIgnoreCase);
        }

        private void PushPreRoll(float[] window, int len)
        {
            var copy = new float[len];
            Array.Copy(window, 0, copy, 0, len);
            _preRollWindows.Enqueue(copy);
            while (_preRollWindows.Count > RequiredBargeInWindows)
            {
                _preRollWindows.Dequeue();
            }
        }

        private void AppendWindowToUtterance(float[] window, int len)
        {
            for (int i = 0; i < len; i++)
            {
                _utteranceBuffer.Add(window[i]);
            }
        }

        private void ResetUtteranceTracking()
        {
            _windowAccumRead = 0;
            _windowAccumCount = 0;
            _utteranceBuffer.Clear();
            _preRollWindows.Clear();
            _consecutiveElevatedBargeInWindows = 0;
            _silentHangoverMs = 0;
            _activeSpeechDurationSec = 0f;
            _ambientNoiseFloorRms = 0f;
        }

        private void PublishStateChanged()
        {
            _eventBus?.Publish(new FullDuplexStateChangedEvent(
                _state.IsEnabled,
                _state.IsUserSpeaking,
                _state.InputRms,
                _state.StatusMessage));
        }

        private void HandleSettingsUpdated(SettingsUpdatedEvent evt)
        {
            ApplySettings(evt.DesktopSettings);
        }

        private void ClearBackChannelSmileIfActive()
        {
            if (_backChannelSmileRemainingSec > 0f)
            {
                _backChannelSmileRemainingSec = 0f;
                _bridge?.SetMicroExpression("softCatSmile", 0f);
            }
        }

        private static void RemoveDcOffset(float[] src, float[] dst, int len)
        {
            if (len <= 0) return;
            double sum = 0.0;
            for (int i = 0; i < len; i++)
            {
                float s = src[i];
                if (float.IsFinite(s)) sum += s;
            }
            float mean = (float)(sum / len);
            for (int i = 0; i < len; i++)
            {
                float s = src[i];
                dst[i] = float.IsFinite(s) ? (s - mean) : 0f;
            }
        }

        private static void RemoveDcOffsetInPlace(float[] samples)
        {
            if (samples == null || samples.Length == 0) return;
            double sum = 0.0;
            for (int i = 0; i < samples.Length; i++)
            {
                float s = samples[i];
                if (float.IsFinite(s)) sum += s;
            }
            float mean = (float)(sum / samples.Length);
            if (Math.Abs(mean) < 0.002f) return;
            for (int i = 0; i < samples.Length; i++)
            {
                float s = samples[i];
                samples[i] = float.IsFinite(s) ? Math.Clamp(s - mean, -1f, 1f) : 0f;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _eventBus?.Unsubscribe<SettingsUpdatedEvent>(HandleSettingsUpdated);
            if (_cts != null)
            {
                SafeExecution.TryBestEffort(() => _cts.Cancel());
                SafeExecution.TryBestEffort(() => _cts.Dispose());
                _cts = null;
            }
            Stop();
            if (_ownsCapture)
            {
                _capture?.Dispose();
            }
            _httpClient?.Dispose();
        }
    }
}

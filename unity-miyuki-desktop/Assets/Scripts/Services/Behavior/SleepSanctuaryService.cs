using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Sync;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;

namespace JoyfulPascal.Desktop.Behavior
{
    /// <summary>
    /// Feature #17 (C6) Bio-Synchronized ASMR Sleep Sanctuary desktop service.
    ///
    /// Invariants:
    /// - 100% zero-hardware baseline (Coherent 5.5 BPM, 4-7-8, Box 4-4-4-4, Gentle 7.2 BPM).
    /// - Strict Option 1 Visible-Hands ASMR: activates MiyukiActivityState.AsmrHeadRest
    ///   (Desk_HeadRest_ASMR_Loop, HoloKeyboard hidden, resting arms locked during speech) and
    ///   entrains MiyukiBinauralAsmrFilter.BreathRateHz + OrganicLayerEvaluator chest breath.
    /// - Strict Privacy Invariant: persists user cadence/timer preferences ONLY; any optional
    ///   mic-paced RMS envelope or LAN HRV relaxation scalar lives strictly in RAM and is
    ///   immediately zeroed on Stop, Pause, Yield, Toggle-Off, or Dispose.
    /// - Smooth exponential fadeout to 0.0 silence with zero jarring end-chimes.
    /// - Yields cleanly on Dance, Story, Singing, Fullscreen DND, ColdHibernated, or user exiting ASMR.
    /// </summary>
    public sealed class SleepSanctuaryService : IDisposable
    {
        public const int MaxRmsEnvelopeSamples = 180; // ~36 s at 5 Hz downsampled envelope
        private const float RmsDownsampleIntervalSec = 0.20f;
        private const int MaxTapTempoTimestamps = 8;

        private readonly ISleepSanctuaryStorage _storage;
        private readonly MiyukiUnityBridge _bridge;
        private readonly DesktopVoiceManager _voiceManager;
        private readonly MiyukiSoundscapeMixer _soundscapeMixer;
        private readonly LocalAmbientHearthClient _ambientHearth;
        private readonly bool _ownsAmbientHearth;
        private readonly Func<(bool enabled, string host, int port, string pin)> _ambientHearthConfigProbe;
        private readonly CompanionEventBus _eventBus;
        private readonly ISystemClock _clock;
        private readonly Func<bool> _isDndProbe;
        private readonly Func<bool> _isPerformanceStageProbe;
        private readonly Action<float, float, float, bool> _onWarmthTintChanged;

        private readonly object _gate = new object();
        private SleepSanctuaryPreferences _preferences;
        private SleepSanctuaryEvaluation _lastEvaluation;

        // Strictly ephemeral RAM-only biometric / pacing buffers (NEVER serialized to disk)
        private readonly float[] _micRmsRing = new float[MaxRmsEnvelopeSamples];
        private int _micRmsWriteIdx;
        private int _micRmsCount;
        private float _micRmsAccumSum;
        private int _micRmsAccumCount;
        private double _micLastFlushEpochSec;
        private readonly double[] _tapEpochs = new double[MaxTapTempoTimestamps];
        private int _tapCount;
        private SleepBioSignalSample _ephemeralBioSample = SleepBioSignalSample.Unavailable;

        private bool _isActive;
        private bool _forceFadeNow;
        private float _elapsedSeconds;
        private float _fadeStartElapsedSec;
        private float _breathCyclePhase01;
        private string _preSanctuaryActivity = "SeatedIdle";
        private bool _preSanctuarySpatialAsmr;
        private bool _wasAsmrEnteredBySanctuary;
        private bool _isColdHibernated;
        private bool _isDndCached;
        private long _lastAmbientHearthMs;
        private float _publishTimer;
        private bool _warmthApplied;
        private bool _disposed;

        public bool IsActive { get { lock (_gate) return _isActive; } }
        public SleepSanctuaryPreferences Preferences { get { lock (_gate) return _preferences.Clone(); } }
        public SleepSanctuaryEvaluation LastEvaluation { get { lock (_gate) return _lastEvaluation; } }
        public string LastAmbientHearthStatus => _ambientHearth != null ? _ambientHearth.LastStatus : "Ambient Hearth Off";

        public int BufferedMicRmsSampleCount
        {
            get { lock (_gate) return _micRmsCount; }
        }

        public bool HasActiveBioSignal
        {
            get
            {
                lock (_gate)
                {
                    double now = _clock.UtcNowMs / 1000.0;
                    return SleepSanctuarySolver.IsBioSourceAllowed(_ephemeralBioSample.SourceKind, _preferences) &&
                           _ephemeralBioSample.IsFresh(now);
                }
            }
        }

        public SleepSanctuaryService(
            ISleepSanctuaryStorage storage,
            MiyukiUnityBridge bridge,
            DesktopVoiceManager voiceManager,
            MiyukiSoundscapeMixer soundscapeMixer,
            LocalAmbientHearthClient ambientHearth = null,
            Func<(bool enabled, string host, int port, string pin)> ambientHearthConfigProbe = null,
            CompanionEventBus eventBus = null,
            ISystemClock clock = null,
            Func<bool> isDndProbe = null,
            Func<bool> isPerformanceStageProbe = null,
            Action<float, float, float, bool> onWarmthTintChanged = null)
        {
            _storage = storage;
            _bridge = bridge;
            _voiceManager = voiceManager;
            _soundscapeMixer = soundscapeMixer;
            _ambientHearth = ambientHearth ?? new LocalAmbientHearthClient();
            _ownsAmbientHearth = ambientHearth == null;
            _ambientHearthConfigProbe = ambientHearthConfigProbe;
            _eventBus = eventBus;
            _clock = clock ?? new SystemClock();
            _isDndProbe = isDndProbe;
            _isPerformanceStageProbe = isPerformanceStageProbe;
            _onWarmthTintChanged = onWarmthTintChanged;

            _preferences = _storage != null ? _storage.LoadSleepSanctuaryPreferences() : new SleepSanctuaryPreferences();
            if (_preferences == null) _preferences = new SleepSanctuaryPreferences();
            _preferences.Sanitize();

            _lastEvaluation = SleepSanctuarySolver.Evaluate(
                _preferences,
                isActive: false,
                elapsedSeconds: 0f,
                forceFadeNow: false,
                fadeStartElapsedSec: 0f,
                bioSample: SleepBioSignalSample.Unavailable,
                nowEpochSec: _clock.UtcNowMs / 1000.0,
                breathCyclePhase01: 0f);

            if (_eventBus != null)
            {
                _eventBus.Subscribe<FullscreenDndChangedEvent>(HandleFullscreenDndChanged);
                _eventBus.Subscribe<LongevityStateChangedEvent>(HandleLongevityChanged);
            }
        }

        public void StartSanctuary(SleepBreathPreset? presetOverride = null, int? timerMinutesOverride = null)
        {
            if (_disposed) return;
            bool blockedByStage = _isPerformanceStageProbe != null && _isPerformanceStageProbe();
            bool blockedByDnd = (_isDndProbe != null && _isDndProbe()) || _isDndCached || _isColdHibernated;
            if (blockedByStage || blockedByDnd)
            {
                return;
            }

            SleepSanctuaryPreferences prefsSnapshot;
            SleepSanctuaryEvaluation eval;
            bool alreadyActive;
            lock (_gate)
            {
                alreadyActive = _isActive;
                bool prefsChanged = false;
                if (presetOverride.HasValue && _preferences.preset != presetOverride.Value)
                {
                    _preferences.preset = presetOverride.Value;
                    prefsChanged = true;
                }
                if (timerMinutesOverride.HasValue)
                {
                    int clamped = Mathf.Clamp(timerMinutesOverride.Value, SleepSanctuarySolver.MinTimerMinutes, SleepSanctuarySolver.MaxTimerMinutes);
                    if (_preferences.timerMinutes != clamped)
                    {
                        _preferences.timerMinutes = clamped;
                        prefsChanged = true;
                    }
                }
                _preferences.Sanitize();
                if (prefsChanged)
                {
                    _storage?.SaveSleepSanctuaryPreferences(_preferences.Clone());
                }

                if (!alreadyActive)
                {
                    _preSanctuaryActivity = ResolveCurrentBridgeActivityName();
                    _preSanctuarySpatialAsmr = _voiceManager != null && _voiceManager.IsSpatialAsmrMode;
                    _wasAsmrEnteredBySanctuary = true;
                    _elapsedSeconds = 0f;
                    _forceFadeNow = false;
                    _fadeStartElapsedSec = 0f;
                    _breathCyclePhase01 = 0f;
                    _isActive = true;
                }

                prefsSnapshot = _preferences.Clone();
                eval = EvaluateLocked(_clock.UtcNowMs / 1000.0);
                _lastEvaluation = eval;
            }

            // Engage Option 1 Visible-Hands ASMR (Desk_HeadRest_ASMR_Loop, HoloKeyboard hidden)
            if (_bridge != null && !alreadyActive)
            {
                _bridge.SetActivity("AsmrHeadRest", syncCamera: true);
            }
            if (_voiceManager != null)
            {
                _voiceManager.SetSpatialAsmrMode(true);
            }

            ApplyEvaluationSideEffects(prefsSnapshot, eval, immediateAudio: true);
            PublishStateChanged(prefsSnapshot, eval);
        }

        public void TriggerFadeNow()
        {
            if (_disposed) return;
            SleepSanctuaryPreferences prefsSnapshot;
            SleepSanctuaryEvaluation eval;
            lock (_gate)
            {
                if (!_isActive) return;
                if (!_forceFadeNow)
                {
                    _forceFadeNow = true;
                    _fadeStartElapsedSec = _elapsedSeconds;
                }
                prefsSnapshot = _preferences.Clone();
                eval = EvaluateLocked(_clock.UtcNowMs / 1000.0);
                _lastEvaluation = eval;
            }

            ApplyEvaluationSideEffects(prefsSnapshot, eval, immediateAudio: false);
            PublishStateChanged(prefsSnapshot, eval);
        }

        public void StopSanctuary(bool restorePreviousActivity = true)
        {
            bool wasActive;
            string restoreActivity;
            bool restoreSpatial;
            SleepSanctuaryPreferences prefsSnapshot;
            SleepSanctuaryEvaluation eval;
            lock (_gate)
            {
                wasActive = _isActive;
                restoreActivity = string.IsNullOrWhiteSpace(_preSanctuaryActivity) ? "SeatedIdle" : _preSanctuaryActivity;
                restoreSpatial = _preSanctuarySpatialAsmr;
                _isActive = false;
                _forceFadeNow = false;
                _elapsedSeconds = 0f;
                _fadeStartElapsedSec = 0f;
                _breathCyclePhase01 = 0f;
                _wasAsmrEnteredBySanctuary = false;
                PurgeRamBuffersLocked();

                prefsSnapshot = _preferences.Clone();
                eval = EvaluateLocked(_clock.UtcNowMs / 1000.0);
                _lastEvaluation = eval;
            }

            ClearActiveSideEffects(wasActive && restorePreviousActivity, restoreActivity, restoreSpatial);
            if (wasActive)
            {
                PublishStateChanged(prefsSnapshot, eval);
            }
        }

        public void SetPreset(SleepBreathPreset preset)
        {
            UpdatePreferences(p => p.preset = preset);
        }

        public void SetTimerMinutes(int minutes)
        {
            UpdatePreferences(p => p.timerMinutes = minutes);
        }

        public void SetFadeOutMinutes(int minutes)
        {
            UpdatePreferences(p => p.fadeOutMinutes = minutes);
        }

        public void SetAllowMicPacedBreathing(bool enabled)
        {
            UpdatePreferences(p =>
            {
                p.allowMicPacedBreathing = enabled;
                if (!enabled)
                {
                    PurgeMicRmsLocked();
                    if (_ephemeralBioSample.SourceKind == SleepBioSourceKind.MicPacedRms)
                    {
                        _ephemeralBioSample = SleepBioSignalSample.Unavailable;
                    }
                }
            });
        }

        public void SetAllowLanHrvScalar(bool enabled)
        {
            UpdatePreferences(p =>
            {
                p.allowLanHrvScalar = enabled;
                if (!enabled && _ephemeralBioSample.SourceKind == SleepBioSourceKind.LanHrvScalar)
                {
                    _ephemeralBioSample = SleepBioSignalSample.Unavailable;
                }
            });
        }

        public void SetSoftenNightLamp(bool enabled)
        {
            UpdatePreferences(p => p.softenNightLamp = enabled);
        }

        public void SetAllowAmbientHearthDim(bool enabled)
        {
            UpdatePreferences(p => p.allowAmbientHearthDim = enabled);
        }

        public void SetAudioMixLevels(float lullabyWarmth01, float pinkSleepBed01)
        {
            UpdatePreferences(p =>
            {
                p.lullabyWarmthLevel01 = lullabyWarmth01;
                p.pinkSleepBedLevel01 = pinkSleepBed01;
            });
        }

        /// <summary>
        /// Zero-hardware tap-tempo breathing cue: user taps at each inhale to calibrate cadence
        /// in RAM only without any microphone or wearable.
        /// </summary>
        public bool RecordManualBreathTap()
        {
            if (_disposed) return false;
            double now = _clock.UtcNowMs / 1000.0;
            SleepSanctuaryPreferences prefsSnapshot;
            SleepSanctuaryEvaluation eval;
            bool updated = false;
            lock (_gate)
            {
                if (_tapCount > 0 && (now - _tapEpochs[_tapCount - 1]) > 22.0)
                {
                    _tapCount = 0;
                }
                if (_tapCount >= MaxTapTempoTimestamps)
                {
                    Array.Copy(_tapEpochs, 1, _tapEpochs, 0, MaxTapTempoTimestamps - 1);
                    _tapCount = MaxTapTempoTimestamps - 1;
                }
                _tapEpochs[_tapCount++] = now;

                if (_tapCount >= 2)
                {
                    double sumDt = 0.0;
                    int valid = 0;
                    for (int i = 1; i < _tapCount; i++)
                    {
                        double dt = _tapEpochs[i] - _tapEpochs[i - 1];
                        if (dt >= 2.5 && dt <= 20.0)
                        {
                            sumDt += dt;
                            valid++;
                        }
                    }
                    if (valid > 0)
                    {
                        float hz = Mathf.Clamp((float)(valid / sumDt), SleepSanctuarySolver.MinBreathRateHz, SleepSanctuarySolver.MaxBreathRateHz);
                        float relax = Mathf.Clamp01(1f - Mathf.InverseLerp(0.075f, 0.24f, hz));
                        _ephemeralBioSample = new SleepBioSignalSample(SleepBioSourceKind.ManualTapTempo, relax, hz, now);
                        updated = true;
                    }
                }

                prefsSnapshot = _preferences.Clone();
                eval = EvaluateLocked(now);
                _lastEvaluation = eval;
            }

            if (updated && IsActive)
            {
                ApplyEvaluationSideEffects(prefsSnapshot, eval, immediateAudio: false);
                PublishStateChanged(prefsSnapshot, eval);
            }
            return updated;
        }

        /// <summary>
        /// Accepts a single RMS amplitude value from FullDuplexVoiceService (no raw PCM stored).
        /// Ignored completely unless allowMicPacedBreathing is opted in and sanctuary is active.
        /// </summary>
        public void IngestMicRmsSample(float rms01)
        {
            if (_disposed || float.IsNaN(rms01) || float.IsInfinity(rms01)) return;
            double now = _clock.UtcNowMs / 1000.0;
            lock (_gate)
            {
                if (!_isActive || !_preferences.allowMicPacedBreathing) return;
                _micRmsAccumSum += Mathf.Clamp01(rms01);
                _micRmsAccumCount++;
                if (_micLastFlushEpochSec <= 0.0)
                {
                    _micLastFlushEpochSec = now;
                }
                if ((now - _micLastFlushEpochSec) < RmsDownsampleIntervalSec && _micRmsAccumCount < 10)
                {
                    return;
                }

                float avgRms = _micRmsAccumSum / Math.Max(1, _micRmsAccumCount);
                _micRmsAccumSum = 0f;
                _micRmsAccumCount = 0;
                _micLastFlushEpochSec = now;

                _micRmsRing[_micRmsWriteIdx] = avgRms;
                _micRmsWriteIdx = (_micRmsWriteIdx + 1) % MaxRmsEnvelopeSamples;
                if (_micRmsCount < MaxRmsEnvelopeSamples) _micRmsCount++;

                if (_micRmsCount >= 16)
                {
                    // Linearize ring buffer for peak cadence detection
                    var ordered = new float[_micRmsCount];
                    int start = (_micRmsWriteIdx - _micRmsCount + MaxRmsEnvelopeSamples) % MaxRmsEnvelopeSamples;
                    for (int i = 0; i < _micRmsCount; i++)
                    {
                        ordered[i] = _micRmsRing[(start + i) % MaxRmsEnvelopeSamples];
                    }
                    if (SleepSanctuarySolver.EstimateBreathCadenceFromRmsEnvelope(
                        ordered,
                        ordered.Length,
                        RmsDownsampleIntervalSec,
                        out float hz,
                        out float relax01))
                    {
                        _ephemeralBioSample = new SleepBioSignalSample(SleepBioSourceKind.MicPacedRms, relax01, hz, now);
                    }
                }
            }
        }

        /// <summary>
        /// Ephemeral RAM-only handler for U18 v3 LAN SLEEP_BIO_SYNC_REQ scalar JSON.
        /// Strictly fail-closed on size cap, JSON type (rejects booleans/strings), schemaVersion,
        /// TTL bounds [1s, 120s], and staleness window. Never writes to disk.
        /// </summary>
        public string ReceiveEphemeralLanBioJson(string remoteJson)
        {
            if (_disposed || string.IsNullOrWhiteSpace(remoteJson))
            {
                return "{\"accepted\":false}";
            }
            if (Encoding.UTF8.GetByteCount(remoteJson) > LanMeshProtocol.MaxSleepBioJsonBytes)
            {
                return "{\"accepted\":false,\"reason\":\"oversize\"}";
            }

            try
            {
                if (!MiniJson.TryDeserialize(remoteJson, out object parsedObj, out _) ||
                    !(parsedObj is Dictionary<string, object> dict))
                {
                    return "{\"accepted\":false}";
                }

                if (dict.TryGetValue("schemaVersion", out object svObj))
                {
                    if (!TryGetStrictNumericDouble(svObj, out double sv) || Math.Abs(sv - 1.0) > 1e-6)
                    {
                        return "{\"accepted\":false,\"reason\":\"schema\"}";
                    }
                }

                if (!dict.TryGetValue("relaxationIndex01", out object rObj) ||
                    !TryGetStrictNumericDouble(rObj, out double relaxD) ||
                    double.IsNaN(relaxD) || double.IsInfinity(relaxD) ||
                    relaxD < 0.0 || relaxD > 1.0)
                {
                    return "{\"accepted\":false,\"reason\":\"range\"}";
                }

                long nowMs = _clock.UtcNowMs;
                long ttlMs = 45_000L;
                if (dict.TryGetValue("ttlMs", out object ttlObj))
                {
                    if (!TryGetStrictNumericDouble(ttlObj, out double ttlD) || ttlD < 1_000.0 || ttlD > 120_000.0)
                    {
                        return "{\"accepted\":false,\"reason\":\"ttl\"}";
                    }
                    ttlMs = (long)ttlD;
                }

                if (!dict.TryGetValue("sentAtUtcMs", out object sentObj) ||
                    !TryGetStrictNumericDouble(sentObj, out double sentD) ||
                    sentD <= 0.0)
                {
                    return "{\"accepted\":false,\"reason\":\"timestamp\"}";
                }

                long sentMs = (long)sentD;
                long ageMs = nowMs - sentMs;
                if (ageMs < -5_000L || ageMs > ttlMs)
                {
                    return "{\"accepted\":false,\"reason\":\"stale\"}";
                }

                double sampleEpochSec = Math.Min(nowMs, sentMs) / 1000.0;
                lock (_gate)
                {
                    if (!_preferences.allowLanHrvScalar)
                    {
                        return "{\"accepted\":false,\"reason\":\"opt_in_disabled\"}";
                    }
                    _ephemeralBioSample = new SleepBioSignalSample(SleepBioSourceKind.LanHrvScalar, (float)relaxD, 0f, sampleEpochSec);
                }
                return "{\"accepted\":true}";
            }
            catch (Exception)
            {
                return "{\"accepted\":false}";
            }
        }

        private static bool TryGetStrictNumericDouble(object value, out double number)
        {
            number = 0.0;
            if (value == null || value is bool || value is string) return false;
            if (value is double d) { number = d; return double.IsFinite(d); }
            if (value is float f) { number = f; return float.IsFinite(f); }
            if (value is long l) { number = l; return true; }
            if (value is int i) { number = i; return true; }
            return false;
        }

        /// <summary>
        /// Immediately zeroes all RAM biometric / tap / RMS buffers.
        /// </summary>
        public void PurgeRamBuffers()
        {
            SleepSanctuaryPreferences prefsSnapshot;
            SleepSanctuaryEvaluation eval;
            lock (_gate)
            {
                PurgeRamBuffersLocked();
                prefsSnapshot = _preferences.Clone();
                eval = EvaluateLocked(_clock.UtcNowMs / 1000.0);
                _lastEvaluation = eval;
            }
            PublishStateChanged(prefsSnapshot, eval);
        }

        public void PublishLatestStateSnapshot()
        {
            if (_disposed) return;
            SleepSanctuaryPreferences prefsSnapshot;
            SleepSanctuaryEvaluation eval;
            lock (_gate)
            {
                prefsSnapshot = _preferences.Clone();
                eval = EvaluateLocked(_clock.UtcNowMs / 1000.0);
                _lastEvaluation = eval;
            }
            PublishStateChanged(prefsSnapshot, eval);
        }

        public void Tick(float dt)
        {
            if (_disposed) return;
            _ambientHearth?.PollCompletedRequest();

            float safeDt = (float.IsNaN(dt) || float.IsInfinity(dt)) ? 0f : Mathf.Clamp(dt, 0f, 5f);
            bool active;
            lock (_gate) active = _isActive;
            if (!active) return;

            // Yield cleanly if user started Dance / Story / Singing, entered DND / ColdHibernated,
            // or explicitly navigated away from AsmrHeadRest.
            bool stageOverride = _isPerformanceStageProbe != null && _isPerformanceStageProbe();
            bool dndOrHibe = (_isDndProbe != null && _isDndProbe()) || _isDndCached || _isColdHibernated;
            bool userExitedAsmr = _wasAsmrEnteredBySanctuary && _bridge != null && !_bridge.IsAsmrHeadRestActive;
            if (stageOverride || dndOrHibe || userExitedAsmr)
            {
                StopSanctuary(restorePreviousActivity: false);
                return;
            }

            SleepSanctuaryPreferences prefsSnapshot;
            SleepSanctuaryEvaluation eval;
            bool shouldPublish;
            SleepSanctuaryStage prevStage;
            lock (_gate)
            {
                prevStage = _lastEvaluation.Stage;
                _elapsedSeconds += safeDt;
                float stepHz = _lastEvaluation.TargetBreathRateHz > 0f
                    ? _lastEvaluation.TargetBreathRateHz
                    : SleepSanctuarySolver.ResolvePresetBaseHz(_preferences.preset);
                _breathCyclePhase01 = SleepSanctuarySolver.Wrap01(_breathCyclePhase01 + safeDt * stepHz);
                prefsSnapshot = _preferences.Clone();
                eval = EvaluateLocked(_clock.UtcNowMs / 1000.0);
                _lastEvaluation = eval;

                _publishTimer += safeDt;
                shouldPublish = (eval.Stage != prevStage) || _publishTimer >= 0.50f;
                if (shouldPublish) _publishTimer = 0f;
            }

            ApplyEvaluationSideEffects(prefsSnapshot, eval, immediateAudio: false);
            if (shouldPublish)
            {
                PublishStateChanged(prefsSnapshot, eval);
            }
        }

        public void OnHostPaused()
        {
            if (_disposed) return;
            lock (_gate)
            {
                PurgeRamBuffersLocked();
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            if (_eventBus != null)
            {
                _eventBus.Unsubscribe<FullscreenDndChangedEvent>(HandleFullscreenDndChanged);
                _eventBus.Unsubscribe<LongevityStateChangedEvent>(HandleLongevityChanged);
            }

            bool wasActive;
            lock (_gate)
            {
                wasActive = _isActive;
                _isActive = false;
                PurgeRamBuffersLocked();
            }

            ClearActiveSideEffects(restorePreviousActivity: false, restoreActivity: "SeatedIdle", restoreSpatial: false);
            if (_ownsAmbientHearth) _ambientHearth?.Dispose();
            if (wasActive && _warmthApplied)
            {
                _warmthApplied = false;
                _onWarmthTintChanged?.Invoke(1f, 1f, 1f, false);
            }
        }

        private void UpdatePreferences(Action<SleepSanctuaryPreferences> mutator)
        {
            if (_disposed || mutator == null) return;
            SleepSanctuaryPreferences prefsSnapshot;
            SleepSanctuaryEvaluation eval;
            bool isActiveNow;
            lock (_gate)
            {
                mutator(_preferences);
                _preferences.Sanitize();
                _storage?.SaveSleepSanctuaryPreferences(_preferences.Clone());
                prefsSnapshot = _preferences.Clone();
                eval = EvaluateLocked(_clock.UtcNowMs / 1000.0);
                _lastEvaluation = eval;
                isActiveNow = _isActive;
            }

            if (isActiveNow)
            {
                ApplyEvaluationSideEffects(prefsSnapshot, eval, immediateAudio: false);
            }
            PublishStateChanged(prefsSnapshot, eval);
        }

        private SleepSanctuaryEvaluation EvaluateLocked(double nowEpochSec)
        {
            return SleepSanctuarySolver.Evaluate(
                _preferences,
                _isActive,
                _elapsedSeconds,
                _forceFadeNow,
                _fadeStartElapsedSec,
                _ephemeralBioSample,
                nowEpochSec,
                _breathCyclePhase01);
        }

        private void ApplyEvaluationSideEffects(
            SleepSanctuaryPreferences prefs,
            SleepSanctuaryEvaluation eval,
            bool immediateAudio)
        {
            if (_bridge != null)
            {
                _bridge.SetSleepBreathRateHz(eval.TargetBreathRateHz);
            }

            if (_voiceManager != null)
            {
                _voiceManager.SetAsmrBreathRateHz(eval.TargetBreathRateHz);
            }

            if (_soundscapeMixer != null)
            {
                // Pass un-faded preference bed levels alongside eval.AudioFadeGain01 so mixer
                // applies the exact exponential fade curve once (never audioFadeGain^2).
                _soundscapeMixer.SetSleepSanctuaryAudioProfile(
                    prefs.lullabyWarmthLevel01,
                    prefs.pinkSleepBedLevel01,
                    eval.AudioFadeGain01,
                    crossfadeSeconds: immediateAudio ? 0.0f : 0.75f);
            }

            if (eval.WarmthTintActive)
            {
                _warmthApplied = true;
                _onWarmthTintChanged?.Invoke(eval.WarmthTintR, eval.WarmthTintG, eval.WarmthTintB, true);
            }
            else if (_warmthApplied)
            {
                _warmthApplied = false;
                _onWarmthTintChanged?.Invoke(1f, 1f, 1f, false);
            }

            if (prefs.allowAmbientHearthDim && _ambientHearth != null && _ambientHearthConfigProbe != null)
            {
                long nowMs = _clock.UtcNowMs;
                if (SleepSanctuarySolver.ShouldAllowAmbientHearthUpdate(_lastAmbientHearthMs, nowMs))
                {
                    var cfg = _ambientHearthConfigProbe();
                    if (cfg.enabled && !string.IsNullOrWhiteSpace(cfg.host))
                    {
                        _lastAmbientHearthMs = nowMs;
                        _ambientHearth.TrySendWarmth(
                            enabled: true,
                            rawHost: cfg.host,
                            port: cfg.port,
                            pinnedCertSha256: cfg.pin,
                            kelvin: eval.AmbientHearthKelvin,
                            brightness01: eval.AmbientHearthBrightness01,
                            nowEpochSec: nowMs / 1000.0,
                            out _);
                    }
                }
            }
        }

        private void ClearActiveSideEffects(bool restorePreviousActivity, string restoreActivity, bool restoreSpatial)
        {
            if (_bridge != null)
            {
                _bridge.SetSleepBreathRateHz(0f);
            }
            _voiceManager?.SetAsmrBreathRateHz(0f);
            _soundscapeMixer?.ClearSleepSanctuaryAudioProfile(crossfadeSeconds: 0.8f);

            if (_warmthApplied)
            {
                _warmthApplied = false;
                _onWarmthTintChanged?.Invoke(1f, 1f, 1f, false);
            }

            if (restorePreviousActivity && _bridge != null)
            {
                string target = string.Equals(restoreActivity, "AsmrHeadRest", StringComparison.OrdinalIgnoreCase)
                    ? "SeatedIdle"
                    : restoreActivity;
                _bridge.SetActivity(target, syncCamera: true);
                _voiceManager?.SetSpatialAsmrMode(restoreSpatial);
            }
        }

        private string ResolveCurrentBridgeActivityName()
        {
            if (_bridge == null) return "SeatedIdle";
            if (_bridge.IsAsmrHeadRestActive) return "AsmrHeadRest";
            if (_bridge.ActivityController != null) return _bridge.ActivityController.CurrentActivity.ToString();
            return "SeatedIdle";
        }

        private void PurgeRamBuffersLocked()
        {
            PurgeMicRmsLocked();
            Array.Clear(_tapEpochs, 0, _tapEpochs.Length);
            _tapCount = 0;
            _ephemeralBioSample = SleepBioSignalSample.Unavailable;
        }

        private void PurgeMicRmsLocked()
        {
            Array.Clear(_micRmsRing, 0, _micRmsRing.Length);
            _micRmsWriteIdx = 0;
            _micRmsCount = 0;
            _micRmsAccumSum = 0f;
            _micRmsAccumCount = 0;
            _micLastFlushEpochSec = 0.0;
        }

        private void HandleFullscreenDndChanged(FullscreenDndChangedEvent evt)
        {
            _isDndCached = evt.IsSuppressed;
            if (evt.IsSuppressed && IsActive)
            {
                StopSanctuary(restorePreviousActivity: false);
            }
        }

        private void HandleLongevityChanged(LongevityStateChangedEvent evt)
        {
            string tier = evt.Snapshot?.ActiveTier.ToString() ?? "Performance";
            bool hibe = string.Equals(tier, "ColdHibernated", StringComparison.OrdinalIgnoreCase);
            _isColdHibernated = hibe;
            if (hibe && IsActive)
            {
                StopSanctuary(restorePreviousActivity: false);
            }
        }

        private void PublishStateChanged(SleepSanctuaryPreferences prefs, SleepSanctuaryEvaluation eval)
        {
            _eventBus?.Publish(new SleepSanctuaryStateChangedEvent(
                prefs,
                eval,
                eval.Stage != SleepSanctuaryStage.Inactive,
                eval.ActiveBioSource != SleepBioSourceKind.NoneZeroHardware));
        }
    }
}

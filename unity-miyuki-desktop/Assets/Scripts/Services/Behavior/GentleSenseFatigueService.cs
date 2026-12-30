using System;
using System.Collections.Generic;
using System.Globalization;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;

namespace JoyfulPascal.Desktop.Behavior
{
    /// <summary>
    /// Feature #23 (F4) — Zero-Cloud Vocal &amp; Cadence Fatigue Guardian ("Gentle Sense").
    /// Non-module <see cref="IDisposable"/> service registered via <c>CompanionContext.RegisterService</c>
    /// (preserving <c>DesktopCompanionApp.Modules.Count == 15</c>).
    ///
    /// Privacy &amp; Hardware Guarantees:
    /// - Master opt-in defaults to OFF; 4 independent per-signal kill switches (turning off purges RAM).
    /// - 0 MB GPU VRAM, &lt;0.5% single-core classical CPU DSP over transient RAM-only ring buffers.
    /// - Zero new Win32 P/Invoke (reuses existing <see cref="IWin32LongevityProbe.TryGetSystemIdleSeconds"/>).
    /// - Zero raw audio, zero keystroke characters, zero biometric history written to disk.
    /// - Option 1 Visible-Hands ASMR gates vocal taps &amp; break nudges; pauses polling during DND / ColdHibernation.
    /// - Implements <see cref="IMoodBiometricSignalSource"/> feeding C14 Mood Weather (returns -1f when off/warming)
    ///   and emits cel-safe (&lt;= +/-18%) desk warmth tints on the Unity main thread.
    /// </summary>
    public sealed class GentleSenseFatigueService : IDisposable, IMoodBiometricSignalSource
    {
        public const float EvaluationIntervalSeconds = 1.0f;
        public const int MaxUtteranceWindowsPerCall = 4;
        private const float SessionIdleResetSeconds = 20f * 60f;

        private readonly object _gate = new object();
        private readonly IGentleSenseStorage _storage;
        private readonly IWin32LongevityProbe _idleProbe;
        private readonly CompanionEventBus _eventBus;
        private readonly ISystemClock _clock;
        private readonly Func<bool> _isAsmrProbe;
        private readonly Func<bool> _isDndProbe;
        private readonly Action<float, float, float, bool> _onWarmthTintChanged;

        private readonly GentleSenseRamWindow _ramWindow = new GentleSenseRamWindow();
        private readonly List<GentleSenseVocalFeatureSample> _scratchVocal = new List<GentleSenseVocalFeatureSample>(GentleSenseRamWindow.MaxVocalSamples);
        private readonly List<float> _scratchIntervals = new List<float>(GentleSenseRamWindow.MaxCadenceTimestamps);

        private GentleSensePreferences _prefs;
        private GentleSenseEvaluation _lastEvaluation;
        private string _statusSummary = "Off (Opt-In Required)";
        private float _evalAccumulator;
        private float _continuousSessionSeconds;
        private float _idleSinceLastActivitySeconds;
        private double _lastObservedInputEpochSec = double.NegativeInfinity;
        private double _lastNudgeEpochSec;
        private string _pendingNudgeText;
        private bool _isAsmrCached;
        private bool _isDndCached;
        private bool _isColdHibernated;
        private bool _warmthApplied;
        private bool _disposed;

        public GentleSenseFatigueService(
            ICompanionStorage storage,
            IWindowNativeAdapter windowAdapter = null,
            CompanionEventBus eventBus = null,
            ISystemClock clock = null,
            Func<bool> isAsmrProbe = null,
            Func<bool> isDndProbe = null,
            Action<float, float, float, bool> onWarmthTintChanged = null)
        {
            _storage = storage as IGentleSenseStorage;
            _idleProbe = windowAdapter as IWin32LongevityProbe;
            _eventBus = eventBus;
            _clock = clock ?? new SystemClock();
            _isAsmrProbe = isAsmrProbe;
            _isDndProbe = isDndProbe;
            _onWarmthTintChanged = onWarmthTintChanged;

            _prefs = _storage != null
                ? (_storage.LoadGentleSensePreferences() ?? new GentleSensePreferences())
                : new GentleSensePreferences();
            _prefs.Sanitize();

            _lastEvaluation = GentleSenseSolver.Evaluate(
                _prefs,
                Array.Empty<GentleSenseVocalFeatureSample>(),
                Array.Empty<float>(),
                0f,
                _clock.LocalNow.Hour,
                GetEpochSec(),
                0.0,
                false,
                false);
            UpdateStatusSummaryLocked();

            if (_eventBus != null)
            {
                _eventBus.Subscribe<ChatMessageAddedEvent>(HandleChatMessageAdded);
                _eventBus.Subscribe<PomodoroPhaseChangedEvent>(HandlePomodoroPhaseChanged);
                _eventBus.Subscribe<AsmrSpatialModeChangedEvent>(HandleAsmrSpatialModeChanged);
                _eventBus.Subscribe<FullscreenDndChangedEvent>(HandleFullscreenDndChanged);
                _eventBus.Subscribe<LongevityStateChangedEvent>(HandleLongevityStateChanged);
            }
        }

        public bool MasterOptIn
        {
            get { lock (_gate) return _prefs.masterOptIn; }
        }

        public bool IsAvailable
        {
            get
            {
                lock (_gate)
                {
                    return !_disposed &&
                           _prefs.masterOptIn &&
                           _prefs.feedMoodWeatherEnabled &&
                           _lastEvaluation != null &&
                           _lastEvaluation.HasSufficientSignal &&
                           _lastEvaluation.RelaxationIndex01 >= 0f;
                }
            }
        }

        public float TryGetRelaxationIndex01()
        {
            lock (_gate)
            {
                if (_disposed || !_prefs.masterOptIn || !_prefs.feedMoodWeatherEnabled ||
                    _lastEvaluation == null || !_lastEvaluation.HasSufficientSignal)
                {
                    return -1f;
                }
                return _lastEvaluation.RelaxationIndex01;
            }
        }

        /// <summary>
        /// Returns F4 fatigue score [0, 1] whenever Gentle Sense is opted in and has sufficient signal,
        /// independent of whether C14 Mood Weather feed is enabled (matching Android 1:1).
        /// </summary>
        public float TryGetFatigueScore01()
        {
            lock (_gate)
            {
                if (_disposed || !_prefs.masterOptIn || _lastEvaluation == null || !_lastEvaluation.HasSufficientSignal)
                {
                    return -1f;
                }
                return _lastEvaluation.FatigueScore01;
            }
        }

        public GentleSensePreferences GetPreferencesSnapshot()
        {
            lock (_gate) return _prefs.Clone();
        }

        public GentleSenseEvaluation GetLastEvaluation()
        {
            lock (_gate) return _lastEvaluation;
        }

        public string GetStatusSummary()
        {
            lock (_gate) return _statusSummary;
        }

        public int RamVocalSampleCount
        {
            get { lock (_gate) return _ramWindow.VocalSampleCount; }
        }

        public int RamCadenceTimestampCount
        {
            get { lock (_gate) return _ramWindow.CadenceTimestampCount; }
        }

        public void Tick(float deltaTime)
        {
            if (_disposed) return;
            float dt = float.IsNaN(deltaTime) || float.IsInfinity(deltaTime) ? 0f : Math.Clamp(deltaTime, 0f, 5f);
            if (dt <= 0f) return;

            // Evaluate Unity probes strictly on the main thread OUTSIDE _gate.
            RefreshMainThreadProbes();

            bool shouldEvaluate = false;
            bool earlyStop = false;
            bool cadenceActive = false;
            string deferredNudge = null;
            bool clearWarmth = false;

            lock (_gate)
            {
                bool suppressed = _isDndCached || _isColdHibernated;
                if (!_prefs.masterOptIn || suppressed)
                {
                    _lastObservedInputEpochSec = double.NegativeInfinity;
                    _pendingNudgeText = null;
                    if (_warmthApplied)
                    {
                        _warmthApplied = false;
                        clearWarmth = true;
                    }
                    earlyStop = true;
                }
                else
                {
                    if (!string.IsNullOrEmpty(_pendingNudgeText))
                    {
                        deferredNudge = _pendingNudgeText;
                        _pendingNudgeText = null;
                    }

                    _evalAccumulator += dt;
                    if (_evalAccumulator >= EvaluationIntervalSeconds)
                    {
                        _evalAccumulator = 0f;
                        shouldEvaluate = true;
                    }

                    if (_continuousSessionSeconds > 0f)
                    {
                        _idleSinceLastActivitySeconds += dt;
                        if (_idleSinceLastActivitySeconds >= SessionIdleResetSeconds)
                        {
                            _continuousSessionSeconds = 0f;
                            _idleSinceLastActivitySeconds = 0f;
                        }
                        else
                        {
                            _continuousSessionSeconds += dt;
                        }
                    }

                    cadenceActive = _prefs.cadenceTimestampsEnabled;
                }
            }

            if (clearWarmth)
            {
                _onWarmthTintChanged?.Invoke(1f, 1f, 1f, false);
            }

            if (earlyStop) return;

            if (!string.IsNullOrEmpty(deferredNudge))
            {
                PublishAmbientNudge(deferredNudge);
            }

            if (!shouldEvaluate) return;

            // Poll existing Win32 GetLastInputInfo idle timer ONLY (zero keylogging, zero keystroke content).
            // Reconstruct actual OS last-input epoch (nowEpoch - idleSec) so steady typing is never missed.
            if (_idleProbe != null && cadenceActive &&
                _idleProbe.TryGetSystemIdleSeconds(out double idleSec) &&
                double.IsFinite(idleSec) && idleSec >= 0.0)
            {
                double nowEpoch = GetEpochSec();
                double lastInputEpoch = nowEpoch - idleSec;
                bool recordBurst = false;
                lock (_gate)
                {
                    if (idleSec <= 1.5 &&
                        double.IsFinite(_lastObservedInputEpochSec) &&
                        lastInputEpoch > _lastObservedInputEpochSec + 0.05)
                    {
                        _lastObservedInputEpochSec = lastInputEpoch;
                        recordBurst = true;
                    }
                    else if (!double.IsFinite(_lastObservedInputEpochSec) || idleSec > 1.5)
                    {
                        _lastObservedInputEpochSec = lastInputEpoch;
                    }
                }
                if (recordBurst)
                {
                    RecordInteractionTimestamp(lastInputEpoch);
                }
            }

            EvaluateNow(allowNudgeEmit: true);
        }

        /// <summary>
        /// Analyzes mono PCM utterance samples strictly in RAM using at most
        /// <see cref="MaxUtteranceWindowsPerCall"/> spaced non-overlapping 40 ms windows (&gt;= 160 ms apart),
        /// pushing only scalar (F0, RMS, voiced) descriptors and immediately discarding the PCM array.
        /// Gated off during Option 1 Visible-Hands ASMR so whispers never enter RAM.
        /// </summary>
        public int IngestVocalUtterancePcm(float[] monoSamples, int sampleRate, double? epochSecOverride = null)
        {
            if (_disposed || monoSamples == null || monoSamples.Length < 128 || sampleRate < 8000) return 0;
            lock (_gate)
            {
                if (!_prefs.masterOptIn || !_prefs.vocalProsodyEnabled || _isAsmrCached) return 0;
            }

            int windowLen = Math.Clamp((sampleRate * 40) / 1000, 128, 2048);
            int minSpacingSamples = Math.Max(windowLen, (sampleRate * 160) / 1000);
            int spreadStride = monoSamples.Length > windowLen
                ? (monoSamples.Length - windowLen) / Math.Max(1, MaxUtteranceWindowsPerCall - 1)
                : minSpacingSamples;
            int hopLen = Math.Max(minSpacingSamples, spreadStride);

            double baseEpoch = epochSecOverride ?? GetEpochSec();
            int pushed = 0;

            for (int off = 0; off + windowLen <= monoSamples.Length && pushed < MaxUtteranceWindowsPerCall; off += hopLen)
            {
                double frameEpoch = baseEpoch + (off / (double)sampleRate);
                GentleSenseVocalFeatureSample sample = GentleSenseSolver.AnalyzeVocalPcmFrame(
                    monoSamples,
                    off,
                    windowLen,
                    sampleRate,
                    frameEpoch);
                if (sample.IsVoiced)
                {
                    lock (_gate)
                    {
                        if (!_prefs.masterOptIn || !_prefs.vocalProsodyEnabled || _isAsmrCached) break;
                        _ramWindow.PushVocalSample(in sample);
                        TouchActivityLocked();
                        pushed++;
                    }
                }
            }

            if (pushed > 0)
            {
                // Refresh RAM evaluation state without touching Unity probes or tripping nudge cooldown off-thread;
                // the 1 Hz main-thread Tick() handles cooldown gating and ambient nudge delivery.
                EvaluateInternal(
                    allowNudgeEmit: false,
                    queueNudgeForMainThread: false,
                    refreshProbes: false,
                    applyWarmthNow: false,
                    localHourOverride: null,
                    continuousSessionMinutesOverride: null,
                    nowEpochSecOverride: epochSecOverride);
            }
            return pushed;
        }

        /// <summary>
        /// Records a single RAM-only vocal scalar descriptor (e.g., from live VAD or synthetic tests).
        /// Gated off during Option 1 Visible-Hands ASMR.
        /// </summary>
        public void RecordVocalScalarSample(float f0Hz, float rms01, bool isVoiced, double? epochSecOverride = null)
        {
            if (_disposed) return;
            double nowEpoch = epochSecOverride ?? GetEpochSec();
            lock (_gate)
            {
                if (!_prefs.masterOptIn || !_prefs.vocalProsodyEnabled || _isAsmrCached) return;
                _ramWindow.PushVocalSample(new GentleSenseVocalFeatureSample(
                    nowEpoch,
                    float.IsFinite(f0Hz) ? Math.Clamp(f0Hz, 0f, 1000f) : 0f,
                    float.IsFinite(rms01) ? Math.Clamp(rms01, 0f, 1f) : 0f,
                    isVoiced));
                TouchActivityLocked();
            }
        }

        /// <summary>
        /// Records ONLY an anonymized monotonic interaction timestamp (zero keystrokes, zero content).
        /// </summary>
        public void RecordInteractionTimestamp(double? epochSecOverride = null)
        {
            if (_disposed) return;
            double nowEpoch = epochSecOverride ?? GetEpochSec();
            lock (_gate)
            {
                if (!_prefs.masterOptIn || !_prefs.cadenceTimestampsEnabled) return;
                _ramWindow.PushCadenceTimestamp(nowEpoch);
                TouchActivityLocked();
            }
        }

        public GentleSenseEvaluation EvaluateNow(
            bool allowNudgeEmit = false,
            int? localHourOverride = null,
            float? continuousSessionMinutesOverride = null,
            double? nowEpochSecOverride = null)
        {
            return EvaluateInternal(
                allowNudgeEmit: allowNudgeEmit,
                queueNudgeForMainThread: false,
                refreshProbes: true,
                applyWarmthNow: true,
                localHourOverride: localHourOverride,
                continuousSessionMinutesOverride: continuousSessionMinutesOverride,
                nowEpochSecOverride: nowEpochSecOverride);
        }

        public void SetMasterOptIn(bool enabled)
        {
            UpdatePreferences(p => p.masterOptIn = enabled, purgeVocal: !enabled, purgeCadence: !enabled);
        }

        public void SetVocalProsodyEnabled(bool enabled)
        {
            UpdatePreferences(p => p.vocalProsodyEnabled = enabled, purgeVocal: !enabled, purgeCadence: false);
        }

        public void SetCadenceTimestampsEnabled(bool enabled)
        {
            UpdatePreferences(p => p.cadenceTimestampsEnabled = enabled, purgeVocal: false, purgeCadence: !enabled);
        }

        public void SetFeedMoodWeatherEnabled(bool enabled)
        {
            UpdatePreferences(p => p.feedMoodWeatherEnabled = enabled, purgeVocal: false, purgeCadence: false);
        }

        public void SetGentleBreakNudgesEnabled(bool enabled)
        {
            UpdatePreferences(p => p.gentleBreakNudgesEnabled = enabled, purgeVocal: false, purgeCadence: false);
        }

        public void SetSensitivityProfile(GentleSenseSensitivityProfile profile)
        {
            UpdatePreferences(
                p => p.sensitivityProfile = GentleSenseSolver.ToProfileString(profile),
                purgeVocal: false,
                purgeCadence: false);
        }

        /// <summary>
        /// Immediately zeroes every transient RAM ring buffer (vocal descriptors &amp; timestamps)
        /// and clears any active warmth tint.
        /// </summary>
        public void PurgeRamBuffers()
        {
            GentleSensePreferences prefsSnap;
            GentleSenseEvaluation eval;
            string summary;
            bool clearWarmth;
            lock (_gate)
            {
                _ramWindow.Purge();
                _scratchVocal.Clear();
                _scratchIntervals.Clear();
                _continuousSessionSeconds = 0f;
                _idleSinceLastActivitySeconds = 0f;
                _lastObservedInputEpochSec = double.NegativeInfinity;
                _pendingNudgeText = null;
                clearWarmth = _warmthApplied;
                _warmthApplied = false;

                eval = GentleSenseSolver.Evaluate(
                    _prefs,
                    Array.Empty<GentleSenseVocalFeatureSample>(),
                    Array.Empty<float>(),
                    0f,
                    _clock.LocalNow.Hour,
                    GetEpochSec(),
                    _lastNudgeEpochSec,
                    _isAsmrCached,
                    _isDndCached);
                _lastEvaluation = eval;
                UpdateStatusSummaryLocked();
                prefsSnap = _prefs.Clone();
                summary = _statusSummary;
            }
            if (clearWarmth)
            {
                _onWarmthTintChanged?.Invoke(1f, 1f, 1f, false);
            }
            PublishStateChanged(prefsSnap, eval, summary);
        }

        /// <summary>
        /// Updates scalar baseline floats from current fresh (non-fatigued) RAM features without storing any raw samples.
        /// Respects per-signal kill switches and refuses calibration while Tier == RestRecommended.
        /// </summary>
        public bool CalibrateBaselineFromCurrentRam(double? nowEpochSecOverride = null)
        {
            RefreshMainThreadProbes();
            bool calibrated = false;
            GentleSensePreferences prefsSnap;
            GentleSenseEvaluation eval;
            string summary;
            bool applyWarmth = false;
            float wR = 1f, wG = 1f, wB = 1f;

            lock (_gate)
            {
                if (!_prefs.masterOptIn) return false;
                double nowEpoch = nowEpochSecOverride ?? GetEpochSec();
                _ramWindow.CollectActiveVocalSamples(nowEpoch, _scratchVocal);
                _ramWindow.CollectActiveCadenceIntervals(nowEpoch, _scratchIntervals);

                // Refuse calibrating while currently flagged RestRecommended so fatigued data never poisons baseline.
                GentleSenseEvaluation preCheck = GentleSenseSolver.Evaluate(
                    _prefs,
                    _scratchVocal,
                    _scratchIntervals,
                    _continuousSessionSeconds / 60f,
                    _clock.LocalNow.Hour,
                    nowEpoch,
                    _lastNudgeEpochSec,
                    _isAsmrCached,
                    _isDndCached);
                if (preCheck.Tier == GentleSenseTier.RestRecommended)
                {
                    return false;
                }

                // Calibrate F0 CV baseline ONLY if vocal channel kill switch is enabled and in-band [85..420 Hz]
                if (_prefs.vocalProsodyEnabled)
                {
                    double f0Sum = 0.0;
                    int f0Count = 0;
                    for (int i = 0; i < _scratchVocal.Count; i++)
                    {
                        float f0 = _scratchVocal[i].F0Hz;
                        if (_scratchVocal[i].IsVoiced && f0 >= GentleSenseSolver.MinVoicedHz && f0 <= GentleSenseSolver.MaxVoicedHz)
                        {
                            f0Sum += f0;
                            f0Count++;
                        }
                    }
                    if (f0Count >= GentleSenseSolver.MinVoicedFramesForSignal)
                    {
                        double mean = f0Sum / f0Count;
                        double sq = 0.0;
                        for (int i = 0; i < _scratchVocal.Count; i++)
                        {
                            float f0 = _scratchVocal[i].F0Hz;
                            if (_scratchVocal[i].IsVoiced && f0 >= GentleSenseSolver.MinVoicedHz && f0 <= GentleSenseSolver.MaxVoicedHz)
                            {
                                double d = f0 - mean;
                                sq += d * d;
                            }
                        }
                        if (mean > 1.0)
                        {
                            float cv = (float)(Math.Sqrt(sq / f0Count) / mean);
                            _prefs.calibratedF0CvBaseline = Math.Clamp(cv, 0.06f, 0.30f);
                            calibrated = true;
                        }
                    }
                }

                // Calibrate cadence CV baseline ONLY if cadence channel kill switch is enabled
                if (_prefs.cadenceTimestampsEnabled && _scratchIntervals.Count >= GentleSenseSolver.MinCadenceIntervalsForSignal)
                {
                    double sum = 0.0;
                    for (int i = 0; i < _scratchIntervals.Count; i++) sum += _scratchIntervals[i];
                    double mean = sum / _scratchIntervals.Count;
                    if (mean > 1e-4)
                    {
                        double sq = 0.0;
                        for (int i = 0; i < _scratchIntervals.Count; i++)
                        {
                            double d = _scratchIntervals[i] - mean;
                            sq += d * d;
                        }
                        float cv = (float)(Math.Sqrt(sq / _scratchIntervals.Count) / mean);
                        _prefs.calibratedCadenceCvBaseline = Math.Clamp(cv, 0.20f, 1.20f);
                        calibrated = true;
                    }
                }

                if (!calibrated) return false;
                _prefs.updatedAtUtcMs = Math.Max(_clock.UtcNowMs, _prefs.updatedAtUtcMs + 1L);
                _prefs.Sanitize();
                PersistPreferencesLocked();

                eval = GentleSenseSolver.Evaluate(
                    _prefs,
                    _scratchVocal,
                    _scratchIntervals,
                    _continuousSessionSeconds / 60f,
                    _clock.LocalNow.Hour,
                    nowEpoch,
                    _lastNudgeEpochSec,
                    _isAsmrCached,
                    _isDndCached);
                _lastEvaluation = eval;
                ComputeWarmthUpdateLocked(eval, out applyWarmth, out wR, out wG, out wB, out bool warmthChanged);
                if (!warmthChanged) applyWarmth = false;
                UpdateStatusSummaryLocked();
                prefsSnap = _prefs.Clone();
                summary = _statusSummary;
            }

            if (applyWarmth)
            {
                _onWarmthTintChanged?.Invoke(wR, wG, wB, wR != 1f || wG != 1f || wB != 1f);
            }
            PublishStateChanged(prefsSnap, eval, summary);
            return true;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            bool clearWarmth;
            lock (_gate)
            {
                _ramWindow.Purge();
                _scratchVocal.Clear();
                _scratchIntervals.Clear();
                _pendingNudgeText = null;
                clearWarmth = _warmthApplied;
                _warmthApplied = false;
            }
            if (clearWarmth)
            {
                _onWarmthTintChanged?.Invoke(1f, 1f, 1f, false);
            }
            if (_eventBus != null)
            {
                _eventBus.Unsubscribe<ChatMessageAddedEvent>(HandleChatMessageAdded);
                _eventBus.Unsubscribe<PomodoroPhaseChangedEvent>(HandlePomodoroPhaseChanged);
                _eventBus.Unsubscribe<AsmrSpatialModeChangedEvent>(HandleAsmrSpatialModeChanged);
                _eventBus.Unsubscribe<FullscreenDndChangedEvent>(HandleFullscreenDndChanged);
                _eventBus.Unsubscribe<LongevityStateChangedEvent>(HandleLongevityStateChanged);
            }
        }

        private GentleSenseEvaluation EvaluateInternal(
            bool allowNudgeEmit,
            bool queueNudgeForMainThread,
            bool refreshProbes,
            bool applyWarmthNow,
            int? localHourOverride,
            float? continuousSessionMinutesOverride,
            double? nowEpochSecOverride)
        {
            if (refreshProbes)
            {
                RefreshMainThreadProbes();
            }

            GentleSensePreferences prefsSnap;
            GentleSenseEvaluation eval;
            string summary;
            string nudgeToEmitNow = null;
            bool shouldInvokeWarmth = false;
            bool warmthActive = false;
            float wR = 1f, wG = 1f, wB = 1f;

            lock (_gate)
            {
                double nowEpoch = nowEpochSecOverride ?? GetEpochSec();
                int localHour = localHourOverride.HasValue
                    ? ((localHourOverride.Value % 24) + 24) % 24
                    : _clock.LocalNow.Hour;
                float sessionMins = continuousSessionMinutesOverride.HasValue
                    ? Math.Max(0f, continuousSessionMinutesOverride.Value)
                    : (_continuousSessionSeconds / 60f);

                _ramWindow.CollectActiveVocalSamples(nowEpoch, _scratchVocal);
                _ramWindow.CollectActiveCadenceIntervals(nowEpoch, _scratchIntervals);

                eval = GentleSenseSolver.Evaluate(
                    _prefs,
                    _scratchVocal,
                    _scratchIntervals,
                    sessionMins,
                    localHour,
                    nowEpoch,
                    _lastNudgeEpochSec,
                    _isAsmrCached,
                    _isDndCached);

                _lastEvaluation = eval;
                if (eval.ShouldSuggestGentleBreak && !string.IsNullOrWhiteSpace(eval.SuggestedGentleNudge))
                {
                    if (allowNudgeEmit)
                    {
                        _lastNudgeEpochSec = nowEpoch;
                        nudgeToEmitNow = eval.SuggestedGentleNudge;
                    }
                    else if (queueNudgeForMainThread)
                    {
                        _lastNudgeEpochSec = nowEpoch;
                        _pendingNudgeText = eval.SuggestedGentleNudge;
                    }
                }

                if (applyWarmthNow)
                {
                    ComputeWarmthUpdateLocked(eval, out warmthActive, out wR, out wG, out wB, out shouldInvokeWarmth);
                }

                UpdateStatusSummaryLocked();
                prefsSnap = _prefs.Clone();
                summary = _statusSummary;
            }

            if (shouldInvokeWarmth)
            {
                _onWarmthTintChanged?.Invoke(wR, wG, wB, warmthActive);
            }

            PublishStateChanged(prefsSnap, eval, summary);

            if (!string.IsNullOrEmpty(nudgeToEmitNow))
            {
                PublishAmbientNudge(nudgeToEmitNow);
            }

            return eval;
        }

        private void ComputeWarmthUpdateLocked(
            GentleSenseEvaluation eval,
            out bool active,
            out float r,
            out float g,
            out float b,
            out bool shouldInvoke)
        {
            active = !_disposed &&
                     _prefs.masterOptIn &&
                     _prefs.feedMoodWeatherEnabled &&
                     !_isAsmrCached &&
                     !_isDndCached &&
                     !_isColdHibernated &&
                     eval != null &&
                     eval.HasSufficientSignal &&
                     eval.Tier >= GentleSenseTier.MildDrift;
            if (active)
            {
                r = eval.WarmthTintR;
                g = eval.WarmthTintG;
                b = eval.WarmthTintB;
                _warmthApplied = true;
                shouldInvoke = true;
            }
            else
            {
                r = 1f;
                g = 1f;
                b = 1f;
                shouldInvoke = _warmthApplied;
                _warmthApplied = false;
            }
        }

        private void RefreshMainThreadProbes()
        {
            bool asmr = _isAsmrProbe != null && _isAsmrProbe();
            bool dnd = _isDndProbe != null && _isDndProbe();
            lock (_gate)
            {
                _isAsmrCached = asmr;
                _isDndCached = dnd;
            }
        }

        private void UpdatePreferences(Action<GentleSensePreferences> mutator, bool purgeVocal, bool purgeCadence)
        {
            RefreshMainThreadProbes();
            GentleSensePreferences prefsSnap;
            GentleSenseEvaluation eval;
            string summary;
            bool shouldInvokeWarmth;
            bool warmthActive;
            float wR, wG, wB;

            lock (_gate)
            {
                mutator(_prefs);
                _prefs.updatedAtUtcMs = Math.Max(_clock.UtcNowMs, _prefs.updatedAtUtcMs + 1L);
                _prefs.Sanitize();
                if (purgeVocal)
                {
                    _ramWindow.PurgeVocal();
                    _scratchVocal.Clear();
                }
                if (purgeCadence)
                {
                    _ramWindow.PurgeCadence();
                    _scratchIntervals.Clear();
                    _lastObservedInputEpochSec = double.NegativeInfinity;
                }
                if (!_prefs.masterOptIn)
                {
                    _pendingNudgeText = null;
                }
                PersistPreferencesLocked();

                double nowEpoch = GetEpochSec();
                _ramWindow.CollectActiveVocalSamples(nowEpoch, _scratchVocal);
                _ramWindow.CollectActiveCadenceIntervals(nowEpoch, _scratchIntervals);
                eval = GentleSenseSolver.Evaluate(
                    _prefs,
                    _scratchVocal,
                    _scratchIntervals,
                    _continuousSessionSeconds / 60f,
                    _clock.LocalNow.Hour,
                    nowEpoch,
                    _lastNudgeEpochSec,
                    _isAsmrCached,
                    _isDndCached);
                _lastEvaluation = eval;
                ComputeWarmthUpdateLocked(eval, out warmthActive, out wR, out wG, out wB, out shouldInvokeWarmth);
                UpdateStatusSummaryLocked();
                prefsSnap = _prefs.Clone();
                summary = _statusSummary;
            }
            if (shouldInvokeWarmth)
            {
                _onWarmthTintChanged?.Invoke(wR, wG, wB, warmthActive);
            }
            PublishStateChanged(prefsSnap, eval, summary);
        }

        private void TouchActivityLocked()
        {
            if (_continuousSessionSeconds <= 0f) _continuousSessionSeconds = 60f;
            _idleSinceLastActivitySeconds = 0f;
        }

        private void PersistPreferencesLocked()
        {
            if (_storage == null) return;
            try
            {
                _storage.SaveGentleSensePreferences(_prefs.Clone());
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[GentleSenseFatigueService] Failed saving preferences: {ex.Message}");
            }
        }

        private void UpdateStatusSummaryLocked()
        {
            if (!_prefs.masterOptIn)
            {
                _statusSummary = "Off (Opt-In Required • 0 Telemetry)";
                return;
            }
            GentleSenseSensitivityProfile prof = GentleSenseSolver.ParseProfile(_prefs.sensitivityProfile);
            if (_lastEvaluation == null || !_lastEvaluation.HasSufficientSignal)
            {
                _statusSummary = $"Warming Up ({prof}) • RAM: {_ramWindow.VocalSampleCount}v / {_ramWindow.CadenceTimestampCount}c";
                return;
            }
            _statusSummary = string.Format(
                CultureInfo.InvariantCulture,
                "{0} ({1:0}% load • {2}) • Mood Feed: {3}",
                _lastEvaluation.Tier,
                _lastEvaluation.FatigueScore01 * 100f,
                prof,
                _prefs.feedMoodWeatherEnabled ? "ON" : "OFF");
        }

        private double GetEpochSec() => _clock.UtcNowMs / 1000.0;

        private void PublishStateChanged(GentleSensePreferences prefs, GentleSenseEvaluation eval, string summary)
        {
            if (_disposed || _eventBus == null) return;
            _eventBus.Publish(new GentleSenseStateChangedEvent(prefs, eval, summary));
        }

        private void PublishAmbientNudge(string nudgeText)
        {
            if (_disposed || _eventBus == null || string.IsNullOrWhiteSpace(nudgeText)) return;
            _eventBus.Publish(new CompanionSpeechRequestedEvent(
                nudgeText,
                "relaxed",
                "Nod",
                speakVoice: false,
                isAmbient: true));
        }

        private void HandleChatMessageAdded(ChatMessageAddedEvent evt)
        {
            if (evt.Message != null && string.Equals(evt.Message.role, "USER", StringComparison.OrdinalIgnoreCase))
            {
                RecordInteractionTimestamp();
            }
        }

        private void HandlePomodoroPhaseChanged(PomodoroPhaseChangedEvent evt)
        {
            if (evt.Phase == PomodoroPhase.ShortBreak || evt.Phase == PomodoroPhase.LongBreak)
            {
                lock (_gate)
                {
                    _continuousSessionSeconds = 0f;
                    _idleSinceLastActivitySeconds = 0f;
                }
            }
        }

        private void HandleAsmrSpatialModeChanged(AsmrSpatialModeChangedEvent evt)
        {
            bool clearWarmth = false;
            lock (_gate)
            {
                _isAsmrCached = evt.Enabled;
                if (evt.Enabled && _warmthApplied)
                {
                    _warmthApplied = false;
                    clearWarmth = true;
                }
            }
            if (clearWarmth) _onWarmthTintChanged?.Invoke(1f, 1f, 1f, false);
        }

        private void HandleFullscreenDndChanged(FullscreenDndChangedEvent evt)
        {
            bool clearWarmth = false;
            lock (_gate)
            {
                _isDndCached = evt.IsSuppressed;
                if (evt.IsSuppressed && _warmthApplied)
                {
                    _warmthApplied = false;
                    clearWarmth = true;
                }
            }
            if (clearWarmth) _onWarmthTintChanged?.Invoke(1f, 1f, 1f, false);
        }

        private void HandleLongevityStateChanged(LongevityStateChangedEvent evt)
        {
            string tier = evt.Snapshot?.ActiveTier.ToString() ?? "Performance";
            bool cold = string.Equals(tier, "ColdHibernated", StringComparison.OrdinalIgnoreCase);
            bool clearWarmth = false;
            lock (_gate)
            {
                _isColdHibernated = cold;
                if (cold && _warmthApplied)
                {
                    _warmthApplied = false;
                    clearWarmth = true;
                }
            }
            if (clearWarmth) _onWarmthTintChanged?.Invoke(1f, 1f, 1f, false);
        }
    }
}

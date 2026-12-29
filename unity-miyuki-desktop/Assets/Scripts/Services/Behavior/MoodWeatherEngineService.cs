using System;
using System.IO;
using System.Text;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;

namespace JoyfulPascal.Desktop.Behavior
{
    [Serializable]
    public sealed class MoodWeatherEngineStateDto
    {
        public int schemaVersion = 1;
        public bool autoMoodWeatherEnabled = false;
        public bool manualStageLock = false;
        public float intensityScale = 0.75f;
        public string activePreset = "SereneClear";
        public double hysteresisSeconds = MoodWeatherSolver.MinHysteresisSeconds;
    }

    /// <summary>
    /// Round 1 (#42 / C14): Emotional Context-Aware Living Stage ("Mood Weather Engine") service.
    /// Aggregates damped session/mood/focus/sentiment trends (plus optional RAM-only biometric scalar),
    /// enforces strict &gt;= 300 s hysteresis dwell, defaults to opt-in Auto = OFF, provides permanent
    /// 1-click Manual Stage Lock, suppresses disruptive weather during Option 1 ASMR / DND / ColdHibernation,
    /// and drives MiyukiEnvironmentDirector + MiyukiSh3ProbeGridController + non-destructive Soundscape overlay.
    /// </summary>
    public sealed class MoodWeatherEngineService : IDisposable
    {
        private const string SidecarFileName = "mood_weather_engine.json";
        private const float EvaluationIntervalSeconds = 1.0f;
        private const float SprintCelebrationWindowSeconds = 45.0f;

        private readonly MiyukiUnityBridge _bridge;
        private readonly MiyukiSoundscapeMixer _soundscape;
        private readonly CompanionBondAndRoutineService _bondService;
        private readonly PomodoroFocusController _pomodoro;
        private readonly IdleAutonomyController _autonomy;
        private readonly CompanionEventBus _eventBus;
        private readonly ISystemClock _clock;
        private readonly Func<bool> _isHigherPriorityStageActive;
        private readonly string _sidecarPath;

        private MoodWeatherEngineStateDto _persisted = new MoodWeatherEngineStateDto();
        private MoodWeatherHysteresisState _hysteresis;
        private MoodWeatherAtmosphereSpec _activeSpec;
        private IMoodBiometricSignalSource _biometricSource;

        private float _evalAccumulator;
        private float _recentSentiment01 = 0.52f;
        private int _lastObservedFocusCycles = -1;
        private float _sprintCelebrationRemainingSec;
        private bool _isFullscreenSuppressed;
        private bool _isAsmrEventActive;
        private bool _wasAsmrClamped;
        private bool _isColdHibernated;
        private bool _isManualPreviewActive;
        private string _thermalTier = "nominal";
        private string _statusNote = "Manual stage control (Auto Mood Weather is opt-in Off)";
        private bool _disposed;

        public event Action StateChanged;

        public bool AutoEnabled => _persisted.autoMoodWeatherEnabled;
        public bool ManualStageLock => _persisted.manualStageLock;
        public float IntensityScale => _persisted.intensityScale;
        public MoodAtmospherePreset ActivePreset => _hysteresis.ActivePreset;
        public MoodWeatherAtmosphereSpec ActiveSpec => _activeSpec;
        public string ReasonSummary => _statusNote;
        public float RecentSentiment01 => _recentSentiment01;
        public bool IsAsmrSanctuaryActive => ComputeEffectiveAsmrActive();

        public double SecondsUntilNextAutoShift
        {
            get
            {
                if (!AutoEnabled || ManualStageLock) return 0.0;
                double now = GetEpochSeconds();
                double minHyst = Math.Max(MoodWeatherSolver.MinHysteresisSeconds, _persisted.hysteresisSeconds);
                return Math.Max(0.0, minHyst - (now - _hysteresis.LastTransitionEpochSec));
            }
        }

        public MoodWeatherEngineService(
            MiyukiUnityBridge bridge,
            MiyukiSoundscapeMixer soundscape,
            CompanionBondAndRoutineService bondService,
            PomodoroFocusController pomodoro,
            IdleAutonomyController autonomy,
            CompanionEventBus eventBus,
            ISystemClock clock,
            string storageRoot = null,
            Func<bool> isHigherPriorityStageActive = null)
        {
            _bridge = bridge;
            _soundscape = soundscape;
            _bondService = bondService;
            _pomodoro = pomodoro;
            _autonomy = autonomy;
            _eventBus = eventBus;
            _clock = clock ?? new SystemClock();
            _isHigherPriorityStageActive = isHigherPriorityStageActive;
            _sidecarPath = string.IsNullOrWhiteSpace(storageRoot)
                ? null
                : Path.Combine(storageRoot, SidecarFileName);

            LoadFromDisk();

            MoodAtmospherePreset initial = MoodWeatherSolver.ParsePreset(_persisted.activePreset);
            _hysteresis = new MoodWeatherHysteresisState
            {
                ActivePreset = initial,
                PendingPreset = initial,
                LastTransitionEpochSec = GetEpochSeconds() - MoodWeatherSolver.MinHysteresisSeconds,
                PendingDwellSec = 0f,
                HasInitialized = true
            };
            _activeSpec = MoodWeatherSolver.BuildPresetSpec(
                initial,
                _persisted.intensityScale,
                _thermalTier,
                asmrSanctuaryClamp: false);

            if (_pomodoro != null)
            {
                _lastObservedFocusCycles = _pomodoro.CompletedFocusCycles;
            }

            if (_eventBus != null)
            {
                _eventBus.Subscribe<ChatMessageAddedEvent>(HandleChatMessageAdded);
                _eventBus.Subscribe<PomodoroPhaseChangedEvent>(HandlePomodoroPhaseChanged);
                _eventBus.Subscribe<FullscreenDndChangedEvent>(HandleFullscreenDndChanged);
                _eventBus.Subscribe<AsmrSpatialModeChangedEvent>(HandleAsmrModeChanged);
                _eventBus.Subscribe<LongevityStateChangedEvent>(HandleLongevityChanged);
            }
        }

        public void ReapplyPersistedStateToStage()
        {
            if (_disposed) return;
            if (_persisted.autoMoodWeatherEnabled && !_persisted.manualStageLock && !_isColdHibernated)
            {
                _statusNote = _activeSpec.ReasonSummary;
                ApplyActiveSpecToStageAndAudio(immediate: true);
                StateChanged?.Invoke();
            }
        }

        public void SetOptionalBiometricSource(IMoodBiometricSignalSource source)
        {
            _biometricSource = source;
        }

        public void SetAutoEnabled(bool enabled, bool persist = true)
        {
            if (_disposed) return;
            _persisted.autoMoodWeatherEnabled = enabled;
            if (!enabled)
            {
                _isManualPreviewActive = false;
                _wasAsmrClamped = false;
                _statusNote = "Manual stage control (Auto Mood Weather off)";
                _bridge?.ClearMoodWeatherAtmosphere(immediate: false, restoreWeather: true);
                _soundscape?.ClearMoodWeatherAudioOverlay(crossfadeSeconds: 2.0f);
            }
            else if (_persisted.manualStageLock)
            {
                _statusNote = "Auto Mood Weather armed — unlock stage to resume automatic shifts";
            }
            else
            {
                _isManualPreviewActive = false;
                MoodWeatherSignalInput sig = CollectSignals();
                MoodWeatherAtmosphereSpec evaluated = MoodWeatherSolver.Evaluate(in sig);
                _hysteresis.ActivePreset = evaluated.Preset;
                _hysteresis.PendingPreset = evaluated.Preset;
                _hysteresis.PendingDwellSec = 0f;
                _hysteresis.LastTransitionEpochSec = GetEpochSeconds();
                _persisted.activePreset = MoodWeatherSolver.ToConfigString(evaluated.Preset);
                _activeSpec = evaluated;
                _statusNote = evaluated.ReasonSummary;
                ApplyActiveSpecToStageAndAudio(immediate: false);
            }

            if (persist) SaveToDisk();
            StateChanged?.Invoke();
        }

        public void SetManualStageLock(bool locked, string reason = null, bool persist = true)
        {
            if (_disposed) return;
            _persisted.manualStageLock = locked;
            _hysteresis.PendingPreset = _hysteresis.ActivePreset;
            _hysteresis.PendingDwellSec = 0f;

            if (locked)
            {
                _statusNote = string.IsNullOrWhiteSpace(reason)
                    ? "Stage locked by user — automatic mood weather paused"
                    : reason;
            }
            else
            {
                _statusNote = _persisted.autoMoodWeatherEnabled
                    ? $"Stage unlocked — active: {MoodWeatherSolver.ToDisplayLabel(_hysteresis.ActivePreset)}"
                    : "Stage unlocked (enable Auto Mood Weather to adapt automatically)";
                if (_persisted.autoMoodWeatherEnabled && !_isColdHibernated)
                {
                    bool asmr = ComputeEffectiveAsmrActive();
                    _wasAsmrClamped = asmr;
                    _activeSpec = MoodWeatherSolver.BuildPresetSpec(
                        _hysteresis.ActivePreset,
                        _persisted.intensityScale,
                        _thermalTier,
                        asmrSanctuaryClamp: asmr);
                    ApplyActiveSpecToStageAndAudio(immediate: false);
                }
            }

            if (persist) SaveToDisk();
            StateChanged?.Invoke();
        }

        public void SetIntensityScale(float intensity01, bool persist = true)
        {
            if (_disposed) return;
            float clamped = (float.IsNaN(intensity01) || float.IsInfinity(intensity01))
                ? 0.75f
                : Mathf.Clamp01(intensity01);
            _persisted.intensityScale = clamped;
            _activeSpec = MoodWeatherSolver.BuildPresetSpec(
                _hysteresis.ActivePreset,
                clamped,
                _thermalTier,
                asmrSanctuaryClamp: ComputeEffectiveAsmrActive(),
                reasonSummary: _activeSpec.ReasonSummary);

            if ((_persisted.autoMoodWeatherEnabled && !_persisted.manualStageLock) || _isManualPreviewActive)
            {
                ApplyActiveSpecToStageAndAudio(immediate: false);
            }

            if (persist) SaveToDisk();
            StateChanged?.Invoke();
        }

        /// <summary>
        /// Explicitly previews a canonical C14 mood atmosphere preset. By default engages ManualStageLock
        /// so automation respects the user's explicit stage choice.
        /// </summary>
        public void PreviewManualPreset(MoodAtmospherePreset preset, bool lockStage = true, bool persist = true)
        {
            if (_disposed) return;
            _hysteresis.ActivePreset = preset;
            _hysteresis.PendingPreset = preset;
            _hysteresis.PendingDwellSec = 0f;
            _hysteresis.LastTransitionEpochSec = GetEpochSeconds();
            _persisted.activePreset = MoodWeatherSolver.ToConfigString(preset);
            if (lockStage)
            {
                _persisted.manualStageLock = true;
            }
            _isManualPreviewActive = true;

            _activeSpec = MoodWeatherSolver.BuildPresetSpec(
                preset,
                _persisted.intensityScale,
                _thermalTier,
                asmrSanctuaryClamp: ComputeEffectiveAsmrActive());
            _statusNote = lockStage
                ? $"Manual atmosphere: {MoodWeatherSolver.ToDisplayLabel(preset)} (Stage Locked)"
                : _activeSpec.ReasonSummary;

            ApplyActiveSpecToStageAndAudio(immediate: false);
            if (persist) SaveToDisk();
            StateChanged?.Invoke();
        }

        /// <summary>
        /// Called when the user manually picks a Weather or WorkPeriod preset directly in the Environment UI.
        /// Immediately engages ManualStageLock and clears mood audio overlay so manual choices always win.
        /// </summary>
        public void NotifyManualEnvironmentOverride(string source)
        {
            if (_disposed) return;
            _isManualPreviewActive = false;
            _wasAsmrClamped = false;
            _bridge?.ClearMoodWeatherAtmosphere(immediate: false, restoreWeather: false);
            _soundscape?.ClearMoodWeatherAudioOverlay(crossfadeSeconds: 1.5f);
            if (_persisted.autoMoodWeatherEnabled && !_persisted.manualStageLock)
            {
                SetManualStageLock(true, $"Manual {source ?? "stage"} chosen — Stage Locked", persist: true);
            }
            else
            {
                StateChanged?.Invoke();
            }
        }

        public void Tick(float deltaTime)
        {
            if (_disposed) return;
            float dt = (float.IsNaN(deltaTime) || float.IsInfinity(deltaTime)) ? 0f : Mathf.Clamp(deltaTime, 0f, 30f);
            if (_sprintCelebrationRemainingSec > 0f)
            {
                _sprintCelebrationRemainingSec = Mathf.Max(0f, _sprintCelebrationRemainingSec - dt);
            }

            if (_isFullscreenSuppressed || _isColdHibernated)
            {
                return;
            }

            bool isControllingStage = (_persisted.autoMoodWeatherEnabled && !_persisted.manualStageLock) || _isManualPreviewActive;
            bool effectiveAsmr = ComputeEffectiveAsmrActive();
            if (effectiveAsmr != _wasAsmrClamped)
            {
                _wasAsmrClamped = effectiveAsmr;
                if (isControllingStage)
                {
                    if (effectiveAsmr)
                    {
                        ApplyAsmrSanctuaryClamp();
                    }
                    else
                    {
                        RestoreFromAsmrSanctuaryClamp();
                    }
                }
            }

            if (!_persisted.autoMoodWeatherEnabled || _persisted.manualStageLock || effectiveAsmr)
            {
                return;
            }

            if (_isHigherPriorityStageActive != null && _isHigherPriorityStageActive())
            {
                return;
            }

            _evalAccumulator += dt;
            if (_evalAccumulator < EvaluationIntervalSeconds) return;
            float stepDt = _evalAccumulator;
            _evalAccumulator = 0f;

            StepEvaluation(stepDt, GetEpochSeconds());
        }

        /// <summary>
        /// Deterministic evaluation entry point used both by Tick() and unit tests.
        /// </summary>
        public bool StepEvaluation(float dtSeconds, double nowEpochSec)
        {
            if (_disposed) return false;
            if (_isFullscreenSuppressed || _isColdHibernated) return false;
            if (_isHigherPriorityStageActive != null && _isHigherPriorityStageActive()) return false;

            MoodWeatherSignalInput sig = CollectSignals();
            MoodWeatherAtmosphereSpec candidate = MoodWeatherSolver.Evaluate(in sig);

            if (sig.AsmrActive)
            {
                if (!_wasAsmrClamped)
                {
                    _wasAsmrClamped = true;
                    _activeSpec = candidate;
                    _statusNote = candidate.ReasonSummary;
                    ApplyActiveSpecToStageAndAudio(immediate: false);
                    StateChanged?.Invoke();
                }
                return false;
            }

            if (_wasAsmrClamped)
            {
                _wasAsmrClamped = false;
                RestoreFromAsmrSanctuaryClamp();
            }

            bool switched = MoodWeatherSolver.StepHysteresis(
                ref _hysteresis,
                candidate.Preset,
                nowEpochSec,
                dtSeconds,
                _persisted.autoMoodWeatherEnabled,
                _persisted.manualStageLock,
                _persisted.hysteresisSeconds,
                MoodWeatherSolver.DefaultDwellSeconds);

            if (switched)
            {
                _persisted.activePreset = MoodWeatherSolver.ToConfigString(candidate.Preset);
                _activeSpec = candidate;
                _statusNote = candidate.ReasonSummary;
                ApplyActiveSpecToStageAndAudio(immediate: false);
                SaveToDisk();
                StateChanged?.Invoke();
            }

            return switched;
        }

        private bool ComputeEffectiveAsmrActive() =>
            _isAsmrEventActive ||
            (_bridge?.ActivityController != null && _bridge.ActivityController.CurrentActivity == MiyukiActivityState.AsmrHeadRest);

        private void RestoreFromAsmrSanctuaryClamp()
        {
            _activeSpec = MoodWeatherSolver.BuildPresetSpec(
                _hysteresis.ActivePreset,
                _persisted.intensityScale,
                _thermalTier,
                asmrSanctuaryClamp: false);
            _statusNote = _persisted.manualStageLock
                ? $"Manual atmosphere: {MoodWeatherSolver.ToDisplayLabel(_hysteresis.ActivePreset)} (Stage Locked)"
                : _activeSpec.ReasonSummary;
            ApplyActiveSpecToStageAndAudio(immediate: false);
            StateChanged?.Invoke();
        }

        public void RecordSentimentSample(float sentiment01)
        {
            if (float.IsNaN(sentiment01) || float.IsInfinity(sentiment01)) return;
            float clamped = Mathf.Clamp01(sentiment01);
            _recentSentiment01 = Mathf.Lerp(_recentSentiment01, clamped, 0.25f);
        }

        private MoodWeatherSignalInput CollectSignals()
        {
            bool bridgeAsmr = _bridge?.ActivityController != null &&
                _bridge.ActivityController.CurrentActivity == MiyukiActivityState.AsmrHeadRest;
            float hrv = (_biometricSource != null && _biometricSource.IsAvailable)
                ? _biometricSource.TryGetRelaxationIndex01()
                : -1f;

            return new MoodWeatherSignalInput
            {
                MoodKind = _bondService != null ? _bondService.CurrentMood.ToString() : "Cozy",
                Energy01 = _bondService != null ? _bondService.CurrentEnergy01 : 0.65f,
                RoutineSlot = _bondService != null ? _bondService.CurrentRoutineSlot.ToString() : "DaytimeFocus",
                PomodoroPhase = _pomodoro != null ? _pomodoro.CurrentPhase.ToString() : "Idle",
                JustCompletedFocusSprint = _sprintCelebrationRemainingSec > 0.1f,
                UninterruptedFocusMinutes = _autonomy != null ? (_autonomy.UninterruptedFocusSeconds / 60f) : 0f,
                RecentSentiment01 = _recentSentiment01,
                OptionalHrvRelaxation01 = hrv,
                AsmrActive = ComputeEffectiveAsmrActive(),
                ThermalTier = _thermalTier,
                IntensityScale = _persisted.intensityScale
            };
        }

        private void ApplyAsmrSanctuaryClamp()
        {
            _activeSpec = MoodWeatherSolver.BuildPresetSpec(
                MoodAtmospherePreset.StarlitQuietNight,
                _persisted.intensityScale,
                _thermalTier,
                asmrSanctuaryClamp: true);
            _statusNote = _activeSpec.ReasonSummary;
            ApplyActiveSpecToStageAndAudio(immediate: false);
            StateChanged?.Invoke();
        }

        private void ApplyActiveSpecToStageAndAudio(bool immediate)
        {
            if (_bridge != null)
            {
                _bridge.ApplyMoodWeatherAtmosphere(in _activeSpec, immediate);
            }
            if (_soundscape != null)
            {
                _soundscape.SetMoodWeatherAudioOverlay(
                    _activeSpec.RainAudioOffset,
                    _activeSpec.SnowAudioOffset,
                    _activeSpec.ChimesAudioOffset,
                    _activeSpec.NightAudioOffset,
                    _activeSpec.PadWarmth01,
                    immediate ? 0f : 3.0f);
            }
        }

        private void HandleChatMessageAdded(ChatMessageAddedEvent evt)
        {
            if (!string.Equals(evt.Message?.role, "USER", StringComparison.OrdinalIgnoreCase)) return;
            string text = evt.Message?.text;
            if (string.IsNullOrWhiteSpace(text)) return;
            string low = text.ToLowerInvariant();
            if (low.Contains("stressed") || low.Contains("overwhelmed") || low.Contains("tired") ||
                low.Contains("anxious") || low.Contains("exhausted") || low.Contains("stuck"))
            {
                RecordSentimentSample(0.20f);
            }
            else if (low.Contains("happy") || low.Contains("great") || low.Contains("done") ||
                     low.Contains("finished") || low.Contains("yay") || low.Contains("awesome") ||
                     low.Contains("thank"))
            {
                RecordSentimentSample(0.84f);
            }
        }

        private void HandlePomodoroPhaseChanged(PomodoroPhaseChangedEvent evt)
        {
            if (_lastObservedFocusCycles >= 0 && evt.CompletedFocusCycles > _lastObservedFocusCycles)
            {
                _sprintCelebrationRemainingSec = SprintCelebrationWindowSeconds;
            }
            _lastObservedFocusCycles = evt.CompletedFocusCycles;
        }

        private void HandleFullscreenDndChanged(FullscreenDndChangedEvent evt)
        {
            _isFullscreenSuppressed = evt.IsSuppressed;
        }

        private void HandleAsmrModeChanged(AsmrSpatialModeChangedEvent evt)
        {
            _isAsmrEventActive = evt.Enabled;
            bool effective = ComputeEffectiveAsmrActive();
            bool isControlling = (_persisted.autoMoodWeatherEnabled && !_persisted.manualStageLock) || _isManualPreviewActive;
            if (effective && !_wasAsmrClamped)
            {
                _wasAsmrClamped = true;
                if (isControlling) ApplyAsmrSanctuaryClamp();
            }
            else if (!effective && _wasAsmrClamped)
            {
                _wasAsmrClamped = false;
                if (isControlling) RestoreFromAsmrSanctuaryClamp();
            }
        }

        private void HandleLongevityChanged(LongevityStateChangedEvent evt)
        {
            string tier = evt.Snapshot?.ActiveTier.ToString() ?? "Performance";
            bool wasCold = _isColdHibernated;
            _isColdHibernated = string.Equals(tier, "ColdHibernated", StringComparison.OrdinalIgnoreCase);
            _thermalTier = string.Equals(tier, "Survival6Gb", StringComparison.OrdinalIgnoreCase)
                ? "moderate_30"
                : (string.Equals(tier, "Balanced", StringComparison.OrdinalIgnoreCase) ? "moderate" : "nominal");
            if (_isColdHibernated)
            {
                _bridge?.ClearMoodWeatherAtmosphere(immediate: true, restoreWeather: true);
                _soundscape?.ClearMoodWeatherAudioOverlay(crossfadeSeconds: 0.5f);
            }
            else if (wasCold && ((_persisted.autoMoodWeatherEnabled && !_persisted.manualStageLock) || _isManualPreviewActive))
            {
                ApplyActiveSpecToStageAndAudio(immediate: false);
            }
        }

        private double GetEpochSeconds() => _clock.UtcNowMs / 1000.0;

        private void LoadFromDisk()
        {
            if (string.IsNullOrWhiteSpace(_sidecarPath) || !File.Exists(_sidecarPath)) return;
            try
            {
                string json = File.ReadAllText(_sidecarPath, Encoding.UTF8);
                MoodWeatherEngineStateDto parsed = JsonUtility.FromJson<MoodWeatherEngineStateDto>(json);
                if (parsed != null)
                {
                    parsed.intensityScale = Mathf.Clamp01(parsed.intensityScale);
                    parsed.hysteresisSeconds = Math.Max(MoodWeatherSolver.MinHysteresisSeconds, parsed.hysteresisSeconds);
                    parsed.activePreset = MoodWeatherSolver.ToConfigString(MoodWeatherSolver.ParsePreset(parsed.activePreset));
                    _persisted = parsed;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MoodWeatherEngineService] Ignoring corrupt sidecar state: {ex.Message}");
            }
        }

        private void SaveToDisk()
        {
            if (string.IsNullOrWhiteSpace(_sidecarPath)) return;
            try
            {
                string dir = Path.GetDirectoryName(_sidecarPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                string tmp = _sidecarPath + ".tmp";
                File.WriteAllText(tmp, JsonUtility.ToJson(_persisted, prettyPrint: true), Encoding.UTF8);
                if (File.Exists(_sidecarPath)) File.Delete(_sidecarPath);
                File.Move(tmp, _sidecarPath);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MoodWeatherEngineService] Failed saving sidecar state: {ex.Message}");
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_eventBus != null)
            {
                _eventBus.Unsubscribe<ChatMessageAddedEvent>(HandleChatMessageAdded);
                _eventBus.Unsubscribe<PomodoroPhaseChangedEvent>(HandlePomodoroPhaseChanged);
                _eventBus.Unsubscribe<FullscreenDndChangedEvent>(HandleFullscreenDndChanged);
                _eventBus.Unsubscribe<AsmrSpatialModeChangedEvent>(HandleAsmrModeChanged);
                _eventBus.Unsubscribe<LongevityStateChangedEvent>(HandleLongevityChanged);
            }
            _soundscape?.ClearMoodWeatherAudioOverlay(crossfadeSeconds: 0f);
        }
    }
}

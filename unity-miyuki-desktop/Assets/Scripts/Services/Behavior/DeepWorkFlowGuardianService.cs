using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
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
    /// <summary>
    /// Feature #14 (C2) — Deep-Work Flow Guardian ("Flow Shield", Live Score &amp; Ambient Hearth).
    /// Non-module <see cref="IDisposable"/> service registered via <c>CompanionContext.RegisterService</c>
    /// (preserving <c>DesktopCompanionApp.Modules.Count == 15</c>).
    ///
    /// Security, Privacy &amp; Arbitration Guarantees:
    /// - Strictly DISARMED on every boot (armed state is never saved to disk; boot snapshot timestamp = 0).
    /// - Fail-closed app allowlist layered strictly AFTER <see cref="WatchAlongPrivacyFilter"/> + NFKC sensitive-token scan.
    /// - Window titles are NEVER persisted, logged, or sent to widgets / LAN Mesh.
    /// - Git/build &amp; calendar metrics queried strictly off-main-thread via bounded Task.Run ONLY when BOTH C2 consent
    ///   AND MCP AllowReadOnly permission are granted; counts zero immediately on revoke/error.
    /// - Never interrupts Option 1 Visible-Hands ASMR, Dance, Singing, Story, live speech, DND, or ColdHibernation.
    /// - Optional local Ambient Hearth strictly RFC-1918/loopback/ULA HTTPS &lt;= 10 Hz, fail-closed TLS pinning, default OFF.
    /// </summary>
    public sealed class DeepWorkFlowGuardianService : IDisposable
    {
        public const float EvaluationIntervalSeconds = 1.0f;
        public const float WorkspacePollIntervalSeconds = 30.0f;

        private readonly object _gate = new object();
        private readonly ICompanionStorage _rawStorage;
        private readonly IFlowGuardianStorage _storage;
        private readonly IForegroundWindowMetadataProvider _windowMetadata;
        private readonly LocalMcpBridgeService _mcpBridge;
        private readonly MiyukiSoundscapeMixer _soundscape;
        private readonly MiyukiUnityBridge _bridge;
        private readonly GentleSenseFatigueService _gentleSense;
        private readonly PomodoroFocusController _pomodoro;
        private readonly WindowsWidgetSummaryService _widgetService;
        private readonly LocalAmbientHearthClient _ambientHearth;
        private readonly bool _ownsAmbientHearth;
        private readonly CompanionEventBus _eventBus;
        private readonly ISystemClock _clock;
        private readonly Func<bool> _isAsmrProbe;
        private readonly Func<bool> _isDndProbe;
        private readonly Func<bool> _isDanceOrSpeechProbe;
        private readonly Func<bool> _isPerformanceStageProbe;
        private readonly Action<float, float, float, bool> _onWarmthTintChanged;

        private readonly FlowSwitchChurnWindow _churnWindow = new FlowSwitchChurnWindow();

        private FlowGuardianPreferences _prefs;
        private FlowGuardianHysteresisState _hysteresis;
        private FlowGuardianEvaluation _lastEvaluation;
        private FlowShieldWidgetSnapshot _widgetSnapshot;
        private CancellationTokenSource _workspacePollCts;
        private int _workspacePollInFlight;
        private bool _isArmed; // Strictly false on boot!
        private FlowManualOverride _manualOverride = FlowManualOverride.None;
        private string _statusSummary = "Disarmed (Arm Per Session)";
        private float _evalAccumulator;
        private float _workspacePollAccumulator = WorkspacePollIntervalSeconds;
        private float _protectedStreakSeconds;
        private int _cachedBuildErrors;
        private int _cachedBuildWarnings;
        private int _cachedCalendarBlocksNext2h;
        private bool _isAsmrCached;
        private bool _isDndCached;
        private bool _isColdHibernated;
        private bool _soundscapeApplied;
        private bool _warmthApplied;
        private bool _sipTeaAppliedByGuardian;
        private int _lastWidgetReportedStreakMinutes = -1;
        private FlowGuardianState _lastWidgetReportedState = FlowGuardianState.Disarmed;
        private bool _disposed;

        public DeepWorkFlowGuardianService(
            ICompanionStorage storage,
            IForegroundWindowMetadataProvider windowMetadata = null,
            LocalMcpBridgeService mcpBridge = null,
            MiyukiSoundscapeMixer soundscape = null,
            MiyukiUnityBridge bridge = null,
            GentleSenseFatigueService gentleSense = null,
            PomodoroFocusController pomodoro = null,
            WindowsWidgetSummaryService widgetService = null,
            LocalAmbientHearthClient ambientHearth = null,
            CompanionEventBus eventBus = null,
            ISystemClock clock = null,
            Func<bool> isAsmrProbe = null,
            Func<bool> isDndProbe = null,
            Func<bool> isDanceOrSpeechProbe = null,
            Func<bool> isPerformanceStageProbe = null,
            Action<float, float, float, bool> onWarmthTintChanged = null)
        {
            _rawStorage = storage;
            _storage = storage as IFlowGuardianStorage;
            _windowMetadata = windowMetadata;
            _mcpBridge = mcpBridge;
            _soundscape = soundscape;
            _bridge = bridge;
            _gentleSense = gentleSense;
            _pomodoro = pomodoro;
            _widgetService = widgetService;
            _ambientHearth = ambientHearth ?? new LocalAmbientHearthClient();
            _ownsAmbientHearth = ambientHearth == null;
            _eventBus = eventBus;
            _clock = clock ?? new SystemClock();
            _isAsmrProbe = isAsmrProbe;
            _isDndProbe = isDndProbe;
            _isDanceOrSpeechProbe = isDanceOrSpeechProbe;
            _isPerformanceStageProbe = isPerformanceStageProbe;
            _onWarmthTintChanged = onWarmthTintChanged;

            _prefs = _storage != null
                ? (_storage.LoadFlowGuardianPreferences() ?? new FlowGuardianPreferences())
                : new FlowGuardianPreferences();
            _prefs.Sanitize();

            // Strictly DISARMED on boot; timestamp = 0L so a fresh disarmed boot never overwrites an active LAN peer!
            _isArmed = false;
            _hysteresis = new FlowGuardianHysteresisState
            {
                ActiveState = FlowGuardianState.Disarmed,
                PendingState = FlowGuardianState.Disarmed,
                PendingDwellSec = 0f,
                StateEnteredEpochSec = GetEpochSec()
            };
            _lastEvaluation = new FlowGuardianEvaluation
            {
                State = FlowGuardianState.Disarmed,
                ReasonSummary = "Flow Guardian disarmed (explicit arm required each session)."
            };
            _widgetSnapshot = FlowGuardianSolver.BuildSafeWidgetSnapshot(
                FlowGuardianState.Disarmed,
                0,
                0L);
            UpdateStatusSummaryLocked();

            if (_eventBus != null)
            {
                _eventBus.Subscribe<AsmrSpatialModeChangedEvent>(HandleAsmrModeChanged);
                _eventBus.Subscribe<FullscreenDndChangedEvent>(HandleFullscreenDndChanged);
                _eventBus.Subscribe<LongevityStateChangedEvent>(HandleLongevityChanged);
            }
        }

        public bool IsArmed { get { lock (_gate) return _isArmed; } }
        public FlowGuardianState CurrentState { get { lock (_gate) return _lastEvaluation != null ? _lastEvaluation.State : FlowGuardianState.Disarmed; } }
        public int ProtectedStreakMinutes { get { lock (_gate) return (int)(_protectedStreakSeconds / 60f); } }
        public int RecordedSwitchCount { get { lock (_gate) return _churnWindow.RecordedSwitchCount; } }
        public string LastAmbientHearthStatus => _ambientHearth.LastStatus;

        public FlowGuardianPreferences GetPreferencesSnapshot()
        {
            lock (_gate) return _prefs.Clone();
        }

        public FlowGuardianEvaluation GetLastEvaluation()
        {
            lock (_gate) return _lastEvaluation;
        }

        public FlowShieldWidgetSnapshot GetWidgetSnapshot()
        {
            lock (_gate) return _widgetSnapshot.Clone();
        }

        public string GetStatusSummary()
        {
            lock (_gate) return _statusSummary;
        }

        public void SetArmed(bool armed)
        {
            bool changed;
            CancellationTokenSource oldCts = null;
            lock (_gate)
            {
                changed = _isArmed != armed;
                _isArmed = armed;
                if (!armed)
                {
                    oldCts = _workspacePollCts;
                    _workspacePollCts = null;
                    _manualOverride = FlowManualOverride.None;
                    _churnWindow.Purge();
                    _cachedBuildErrors = 0;
                    _cachedBuildWarnings = 0;
                    _cachedCalendarBlocksNext2h = 0;
                    _hysteresis.ActiveState = FlowGuardianState.Disarmed;
                    _hysteresis.PendingState = FlowGuardianState.Disarmed;
                    _hysteresis.PendingDwellSec = 0f;
                }
                else
                {
                    _workspacePollAccumulator = WorkspacePollIntervalSeconds;
                }
            }
            CancelAndDisposeCts(oldCts);
            if (changed || !armed)
            {
                EvaluateNow(0f);
            }
        }

        public void SetManualShieldOverride(FlowManualOverride manualOverride)
        {
            lock (_gate)
            {
                if (manualOverride != FlowManualOverride.None && !_isArmed)
                {
                    _isArmed = true;
                }
                _manualOverride = manualOverride;
            }
            EvaluateNow(0f);
        }

        public bool AddAllowlistedProcess(string rawProcess)
        {
            // Check raw input (including full path & custom Watch-Along tokens) BEFORE basename extraction!
            if (string.IsNullOrWhiteSpace(rawProcess)) return false;
            if (FlowAppAllowlistFilter.MatchesSensitiveToken(rawProcess) ||
                WatchAlongPrivacyFilter.TryMatchSensitiveToken(rawProcess, out _))
            {
                return false;
            }
            string norm = FlowAppAllowlistFilter.NormalizeProcessName(rawProcess);
            if (string.IsNullOrEmpty(norm) ||
                FlowAppAllowlistFilter.MatchesSensitiveToken(norm) ||
                WatchAlongPrivacyFilter.TryMatchSensitiveToken(norm, out _))
            {
                return false;
            }
            bool added = false;
            UpdatePreferences(p =>
            {
                if (p.allowedProcesses == null) p.allowedProcesses = new List<string>();
                if (p.allowedProcesses.Count >= FlowGuardianPreferences.MaxAllowedProcesses) return;
                for (int i = 0; i < p.allowedProcesses.Count; i++)
                {
                    if (string.Equals(p.allowedProcesses[i], norm, StringComparison.OrdinalIgnoreCase)) return;
                }
                p.allowedProcesses.Add(norm);
                added = true;
            });
            return added;
        }

        public bool RemoveAllowlistedProcess(string rawProcess)
        {
            string norm = FlowAppAllowlistFilter.NormalizeProcessName(rawProcess);
            if (string.IsNullOrEmpty(norm)) return false;
            bool removed = false;
            UpdatePreferences(p =>
            {
                if (p.allowedProcesses == null) return;
                for (int i = p.allowedProcesses.Count - 1; i >= 0; i--)
                {
                    if (string.Equals(p.allowedProcesses[i], norm, StringComparison.OrdinalIgnoreCase))
                    {
                        p.allowedProcesses.RemoveAt(i);
                        removed = true;
                    }
                }
            });
            return removed;
        }

        public void SetUseGitBuildLogsConsent(bool enabled)
        {
            UpdatePreferences(p => p.useGitBuildLogsConsent = enabled, resetBuildCache: !enabled);
        }

        public void SetUseCalendarConsent(bool enabled)
        {
            UpdatePreferences(p => p.useCalendarConsent = enabled, resetCalendarCache: !enabled);
        }

        public void SetUseGentleSenseFatigue(bool enabled)
        {
            UpdatePreferences(p => p.useGentleSenseFatigue = enabled);
        }

        public void SetAutoSipTeaOnRecovery(bool enabled)
        {
            UpdatePreferences(p => p.autoSipTeaOnRecovery = enabled);
        }

        public void SetAutoSoftenSoundscape(bool enabled)
        {
            UpdatePreferences(p => p.autoSoftenSoundscape = enabled);
        }

        public bool ConfigureAmbientHearth(bool enabled, string rawHost, int port, string pinnedCertSha256 = "")
        {
            if (!FlowGuardianPreferences.TryNormalizeSha256Pin(pinnedCertSha256, out string normPin))
            {
                return false;
            }
            if (enabled && !LocalAmbientHearthClient.TryBuildValidatedHttpsUrl(rawHost, port, out _, out _))
            {
                return false;
            }
            UpdatePreferences(p =>
            {
                p.ambientHearthEnabled = enabled;
                p.ambientHearthHost = rawHost ?? string.Empty;
                p.ambientHearthPort = port;
                p.ambientHearthPinnedCertSha256 = normPin;
            });
            return true;
        }

        /// <summary>
        /// Evaluates a single foreground window sample strictly through WatchAlongPrivacyFilter +
        /// fail-closed FlowAppAllowlistFilter, discarding title immediately and counting only
        /// allowlisted process transitions in RAM.
        /// </summary>
        public FlowAppFilterResult ObserveForegroundWindowSample(
            string windowTitle,
            string processName,
            bool isProtectedOrElevatedProcess,
            double? epochSecOverride = null)
        {
            if (_disposed)
            {
                return new FlowAppFilterResult(false, false, FlowAppCategory.Unallowlisted, string.Empty, "Disposed.");
            }

            // 1. Always enforce WatchAlongPrivacyFilter FIRST (includes user custom blocked tokens).
            if (WatchAlongPrivacyFilter.TryEvaluateWindowPrivacy(
                    windowTitle,
                    processName,
                    isProtectedOrElevatedProcess,
                    out string watchReason))
            {
                return new FlowAppFilterResult(
                    false,
                    true,
                    FlowAppCategory.BlockedSensitive,
                    string.Empty,
                    watchReason);
            }

            List<string> allowSnap;
            bool armed;
            lock (_gate)
            {
                armed = _isArmed;
                allowSnap = _prefs.allowedProcesses != null
                    ? new List<string>(_prefs.allowedProcesses)
                    : new List<string>();
            }
            if (!armed)
            {
                return new FlowAppFilterResult(false, false, FlowAppCategory.Unallowlisted, string.Empty, "Flow Guardian disarmed.");
            }

            FlowAppFilterResult res = FlowAppAllowlistFilter.Evaluate(
                windowTitle,
                processName,
                isProtectedOrElevatedProcess,
                allowSnap);

            if (res.IsAllowed && !string.IsNullOrEmpty(res.NormalizedProcess))
            {
                double now = epochSecOverride ?? GetEpochSec();
                lock (_gate)
                {
                    if (_isArmed)
                    {
                        _churnWindow.RecordObservedAllowlistedProcess(res.NormalizedProcess, now);
                    }
                }
            }

            return res;
        }

        public void SetConsentedWorkspaceMetricsForTest(int buildErrors, int buildWarnings, int upcomingCalendarBlocksNext2h)
        {
            lock (_gate)
            {
                _cachedBuildErrors = Math.Max(0, buildErrors);
                _cachedBuildWarnings = Math.Max(0, buildWarnings);
                _cachedCalendarBlocksNext2h = Math.Max(0, upcomingCalendarBlocksNext2h);
            }
        }

        public void Tick(float deltaTime)
        {
            if (_disposed) return;
            _ambientHearth.PollCompletedRequest();
            float dt = float.IsNaN(deltaTime) || float.IsInfinity(deltaTime) ? 0f : Math.Clamp(deltaTime, 0f, 5f);
            if (dt <= 0f) return;

            RefreshMainThreadProbes();

            bool shouldEvaluate = false;
            bool shouldPollWorkspace = false;
            bool suppressed;
            bool armed;
            lock (_gate)
            {
                armed = _isArmed;
                suppressed = _isDndCached || _isColdHibernated;
                if (!armed || suppressed)
                {
                    _evalAccumulator = 0f;
                }
                else
                {
                    _evalAccumulator += dt;
                    if (_evalAccumulator >= EvaluationIntervalSeconds)
                    {
                        shouldEvaluate = true;
                    }
                    _workspacePollAccumulator += dt;
                    if (_workspacePollAccumulator >= WorkspacePollIntervalSeconds)
                    {
                        _workspacePollAccumulator = 0f;
                        shouldPollWorkspace = true;
                    }
                }
            }

            if (!armed || suppressed)
            {
                ReleaseActiveRuntimeEffectsIfNeeded();
                return;
            }

            if (!shouldEvaluate) return;

            float stepDt;
            lock (_gate)
            {
                stepDt = _evalAccumulator;
                _evalAccumulator = 0f;
            }

            // Metadata-only foreground window poll (ZERO GDI pixel capture, strictly fail-closed)
            if (_windowMetadata != null &&
                _windowMetadata.TryGetForegroundWindowMetadata(out string title, out string proc, out bool isProtected))
            {
                ObserveForegroundWindowSample(title, proc, isProtected);
            }

            if (shouldPollWorkspace)
            {
                TriggerConsentedWorkspacePollAsync();
            }

            EvaluateNow(stepDt);
        }

        public FlowGuardianEvaluation EvaluateNow(
            float dtSeconds = 0f,
            double? nowEpochSecOverride = null,
            float? switchesPerMinuteOverride = null,
            float? gentleFatigueOverride = null,
            float? pomodoroMinutesOverride = null)
        {
            RefreshMainThreadProbes();
            bool perfStage = _isPerformanceStageProbe != null && _isPerformanceStageProbe();
            bool danceOrSpeech = perfStage || (_isDanceOrSpeechProbe != null && _isDanceOrSpeechProbe());
            float f4Fatigue = gentleFatigueOverride.HasValue
                ? gentleFatigueOverride.Value
                : (_gentleSense != null ? _gentleSense.TryGetFatigueScore01() : -1f);
            float pomoMins = pomodoroMinutesOverride.HasValue
                ? pomodoroMinutesOverride.Value
                : (_pomodoro != null && _pomodoro.CurrentPhase == PomodoroPhase.FocusWork
                    ? Mathf.Max(0f, (_pomodoro.WorkMinutes * 60f - _pomodoro.RemainingSeconds) / 60f)
                    : 0f);

            FlowGuardianPreferences prefsSnap;
            FlowGuardianEvaluation eval;
            FlowShieldWidgetSnapshot widgetSnap;
            bool isArmedSnap;
            string summary;
            bool needWidgetPersist = false;
            bool sendAmbient = false;
            double nowEpoch = nowEpochSecOverride ?? GetEpochSec();

            lock (_gate)
            {
                float churn = switchesPerMinuteOverride.HasValue
                    ? Math.Max(0f, switchesPerMinuteOverride.Value)
                    : _churnWindow.ComputeSwitchesPerMinute(nowEpoch);

                var input = new FlowGuardianSignalInput
                {
                    IsArmed = _isArmed,
                    ManualOverride = _manualOverride,
                    WindowSwitchesPerMinute = churn,
                    BuildErrorCount = _cachedBuildErrors,
                    BuildWarningCount = _cachedBuildWarnings,
                    UpcomingCalendarBlocksNext2h = _cachedCalendarBlocksNext2h,
                    GentleSenseFatigue01 = f4Fatigue,
                    PomodoroFocusMinutes = pomoMins,
                    IsAsmrActive = _isAsmrCached,
                    IsFullscreenDndActive = _isDndCached,
                    IsDanceOrSpeechActive = danceOrSpeech,
                    IsPerformanceStageActive = perfStage,
                    IsColdHibernated = _isColdHibernated
                };

                eval = FlowGuardianSolver.Evaluate(_prefs, in input, ref _hysteresis, dtSeconds, nowEpoch);
                _lastEvaluation = eval;

                if (eval.State == FlowGuardianState.FlowShielded || eval.State == FlowGuardianState.CalmRecovery)
                {
                    if (dtSeconds > 0f && !_isDndCached && !_isColdHibernated)
                    {
                        _protectedStreakSeconds = Math.Min(1440f * 60f, _protectedStreakSeconds + dtSeconds);
                    }
                }

                int streakMins = (int)(_protectedStreakSeconds / 60f);
                long stampUtcMs = (eval.State != _lastWidgetReportedState || streakMins != _lastWidgetReportedStreakMinutes || _isArmed)
                    ? _clock.UtcNowMs
                    : _widgetSnapshot.updatedAtUtcMs;
                _widgetSnapshot = FlowGuardianSolver.BuildSafeWidgetSnapshot(eval.State, streakMins, stampUtcMs);
                if (eval.State != _lastWidgetReportedState || streakMins != _lastWidgetReportedStreakMinutes)
                {
                    _lastWidgetReportedState = eval.State;
                    _lastWidgetReportedStreakMinutes = streakMins;
                    needWidgetPersist = true;
                }

                UpdateStatusSummaryLocked();
                prefsSnap = _prefs.Clone();
                widgetSnap = _widgetSnapshot.Clone();
                isArmedSnap = _isArmed;
                summary = _statusSummary;
                sendAmbient = prefsSnap.ambientHearthEnabled &&
                              isArmedSnap &&
                              !_isAsmrCached &&
                              !_isDndCached &&
                              !_isColdHibernated &&
                              !perfStage &&
                              (eval.State == FlowGuardianState.FlowShielded || eval.State == FlowGuardianState.CalmRecovery);
            }

            // Apply runtime audio, lighting, SippingTea activity, Ambient Hearth & widget strictly OUTSIDE _gate.
            ApplyRuntimeEffects(eval, prefsSnap, sendAmbient, nowEpoch);

            if (needWidgetPersist)
            {
                PersistWidgetSnapshotOutsideLock(widgetSnap);
            }

            PublishStateChanged(prefsSnap, eval, widgetSnap, isArmedSnap, summary);
            return eval;
        }

        public string ExportFlowShieldJson()
        {
            FlowShieldWidgetSnapshot snap;
            lock (_gate) snap = _widgetSnapshot.Clone();
            snap.Sanitize();
            return JsonUtility.ToJson(snap);
        }

        public string MergeRemoteFlowShieldJson(string remoteJson, bool publishEvents = true)
        {
            FlowShieldWidgetSnapshot remote = null;
            if (!string.IsNullOrWhiteSpace(remoteJson))
            {
                try
                {
                    remote = JsonUtility.FromJson<FlowShieldWidgetSnapshot>(remoteJson);
                }
                catch (Exception)
                {
                    remote = null;
                }
            }

            FlowGuardianPreferences prefsSnap;
            FlowGuardianEvaluation evalSnap;
            FlowShieldWidgetSnapshot merged;
            bool armedSnap;
            string summary;
            lock (_gate)
            {
                merged = FlowGuardianSolver.MergeWidgetSnapshots(_widgetSnapshot, remote);
                _widgetSnapshot = merged.Clone();
                _protectedStreakSeconds = Math.Max(_protectedStreakSeconds, merged.protectedStreakMinutes * 60f);
                prefsSnap = _prefs.Clone();
                evalSnap = _lastEvaluation;
                armedSnap = _isArmed;
                summary = _statusSummary;
            }
            if (publishEvents)
            {
                PersistWidgetSnapshotOutsideLock(merged);
                PublishStateChanged(prefsSnap, evalSnap, merged, armedSnap, summary);
            }
            return JsonUtility.ToJson(merged);
        }

        public void PublishLatestStateSnapshot()
        {
            FlowGuardianPreferences prefsSnap;
            FlowGuardianEvaluation evalSnap;
            FlowShieldWidgetSnapshot widgetSnap;
            bool armedSnap;
            string summary;
            lock (_gate)
            {
                prefsSnap = _prefs.Clone();
                evalSnap = _lastEvaluation;
                widgetSnap = _widgetSnapshot.Clone();
                armedSnap = _isArmed;
                summary = _statusSummary;
            }
            PersistWidgetSnapshotOutsideLock(widgetSnap);
            PublishStateChanged(prefsSnap, evalSnap, widgetSnap, armedSnap, summary);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            CancellationTokenSource oldCts;
            lock (_gate)
            {
                _isArmed = false;
                oldCts = _workspacePollCts;
                _workspacePollCts = null;
                _churnWindow.Purge();
            }
            CancelAndDisposeCts(oldCts);
            ReleaseActiveRuntimeEffectsIfNeeded();
            if (_ownsAmbientHearth) _ambientHearth?.Dispose();
            if (_eventBus != null)
            {
                _eventBus.Unsubscribe<AsmrSpatialModeChangedEvent>(HandleAsmrModeChanged);
                _eventBus.Unsubscribe<FullscreenDndChangedEvent>(HandleFullscreenDndChanged);
                _eventBus.Unsubscribe<LongevityStateChangedEvent>(HandleLongevityChanged);
            }
        }

        private void PersistWidgetSnapshotOutsideLock(FlowShieldWidgetSnapshot widgetSnap)
        {
            if (_widgetService == null || _disposed || widgetSnap == null) return;
            WindowsWidgetSummaryDto prev = _widgetService.GetLatestSummarySnapshot();
            _widgetService.RefreshAndPersist(
                prev.companionName,
                prev.mood,
                prev.stage,
                prev.focusMinutes,
                prev.focusRemainingSec,
                prev.dueCardCount,
                prev.safeFlashcardFrontPrompt,
                prev.soundscapePlaying,
                prev.lanMeshStatus,
                prev.pairedPeerCount,
                flowShieldActive: widgetSnap.isShieldActive,
                flowShieldMinutes: widgetSnap.protectedStreakMinutes,
                flowShieldLabel: widgetSnap.shieldReasonLabel);
        }

        private void ApplyRuntimeEffects(
            FlowGuardianEvaluation eval,
            FlowGuardianPreferences prefs,
            bool sendAmbient,
            double nowEpoch)
        {
            if (_disposed || eval == null) return;

            // 1. Live Score non-destructive drum strip & pad warmth
            if (eval.DrumStrip01 > 0.01f || eval.PadWarmth01 > 0.01f)
            {
                _soundscape?.SetFlowGuardianStemProfile(eval.DrumStrip01, eval.PadWarmth01, 2.0f);
                _soundscapeApplied = true;
            }
            else if (_soundscapeApplied)
            {
                _soundscape?.ClearFlowGuardianStemProfile(1.5f);
                _soundscapeApplied = false;
            }

            // 2. Cel-safe desk warmth tint coordinated through single slot callback (or bridge fallback)
            bool wantWarmth = eval.WarmthTintR > 1.002f || eval.WarmthTintB < 0.998f;
            if (wantWarmth)
            {
                DispatchWarmthTint(eval.WarmthTintR, eval.WarmthTintG, eval.WarmthTintB, active: true);
                _warmthApplied = true;
            }
            else if (_warmthApplied)
            {
                DispatchWarmthTint(1f, 1f, 1f, active: false);
                _warmthApplied = false;
            }

            // 3. CalmRecovery -> SippingTea activity without ever interrupting ASMR/Dance/Story/speech
            if (eval.RecommendSippingTea)
            {
                if (!_sipTeaAppliedByGuardian && _bridge != null)
                {
                    _bridge.SetActivity("SipTea", syncCamera: false);
                    _sipTeaAppliedByGuardian = true;
                }
            }
            else if (_sipTeaAppliedByGuardian)
            {
                _sipTeaAppliedByGuardian = false;
                if (_bridge != null &&
                    !_isAsmrCached &&
                    _bridge.ActivityController != null &&
                    _bridge.ActivityController.CurrentActivity == MiyukiActivityState.SippingTea)
                {
                    _bridge.SetActivity("Idle", syncCamera: false);
                }
            }

            // 4. Optional local RFC-1918 HTTPS Ambient Hearth (default OFF, <= 10 Hz)
            if (sendAmbient)
            {
                _ambientHearth.TrySendWarmth(
                    prefs.ambientHearthEnabled,
                    prefs.ambientHearthHost,
                    prefs.ambientHearthPort,
                    prefs.ambientHearthPinnedCertSha256,
                    eval.AmbientHearthKelvin,
                    eval.AmbientHearthBrightness01,
                    nowEpoch,
                    out _);
            }
        }

        private void DispatchWarmthTint(float r, float g, float b, bool active)
        {
            if (_onWarmthTintChanged != null)
            {
                _onWarmthTintChanged(r, g, b, active);
            }
            else
            {
                _bridge?.SetGentleWarmthTint(r, g, b, active);
            }
        }

        private void ReleaseActiveRuntimeEffectsIfNeeded()
        {
            if (_soundscapeApplied)
            {
                _soundscape?.ClearFlowGuardianStemProfile(1.0f);
                _soundscapeApplied = false;
            }
            if (_warmthApplied)
            {
                DispatchWarmthTint(1f, 1f, 1f, active: false);
                _warmthApplied = false;
            }
            if (_sipTeaAppliedByGuardian)
            {
                _sipTeaAppliedByGuardian = false;
                if (_bridge != null &&
                    !_isAsmrCached &&
                    _bridge.ActivityController != null &&
                    _bridge.ActivityController.CurrentActivity == MiyukiActivityState.SippingTea)
                {
                    _bridge.SetActivity("Idle", syncCamera: false);
                }
            }
        }

        /// <summary>
        /// Dispatches consented read-only Git/build and .ics calendar reads strictly on a background
        /// thread pool task so git.exe / disk I/O NEVER stalls Unity's 60 FPS main thread.
        /// </summary>
        private void TriggerConsentedWorkspacePollAsync()
        {
            if (_disposed || _mcpBridge == null || _rawStorage == null) return;
            if (Interlocked.CompareExchange(ref _workspacePollInFlight, 1, 0) != 0) return;

            bool wantGit;
            bool wantCal;
            CancellationToken ct;
            lock (_gate)
            {
                if (!_isArmed || _isDndCached || _isColdHibernated)
                {
                    Interlocked.Exchange(ref _workspacePollInFlight, 0);
                    return;
                }
                wantGit = _prefs.useGitBuildLogsConsent;
                wantCal = _prefs.useCalendarConsent;
                if (_workspacePollCts == null || _workspacePollCts.IsCancellationRequested)
                {
                    _workspacePollCts = new CancellationTokenSource();
                }
                ct = _workspacePollCts.Token;
            }

            if (!wantGit && !wantCal)
            {
                lock (_gate)
                {
                    _cachedBuildErrors = 0;
                    _cachedBuildWarnings = 0;
                    _cachedCalendarBlocksNext2h = 0;
                }
                Interlocked.Exchange(ref _workspacePollInFlight, 0);
                return;
            }

            DateTime nowLocal = _clock.LocalNow;
            LocalGitAndBuildLogAdapter.ProcessRunner gitRunner = _mcpBridge.GitRunnerOverride;

            _ = Task.Run(() =>
            {
                try
                {
                    if (ct.IsCancellationRequested || _disposed) return;

                    DesktopSettingsDto ds = null;
                    try { ds = _rawStorage.LoadDesktopSettings(); } catch (Exception) { ds = null; }

                    int nextErrs = 0;
                    int nextWarns = 0;
                    if (!ct.IsCancellationRequested &&
                        wantGit &&
                        ds != null &&
                        !string.IsNullOrWhiteSpace(ds.mcpGitRepoPath) &&
                        _mcpBridge.GetToolPermission(LocalGitAndBuildLogAdapter.ToolName) == McpPermissionDecision.AllowReadOnly)
                    {
                        if (LocalGitAndBuildLogAdapter.TryInspectWorkspaceMetrics(
                                ds.mcpGitRepoPath,
                                out _,
                                out int errs,
                                out int warns,
                                out _,
                                gitRunner))
                        {
                            nextErrs = errs;
                            nextWarns = warns;
                        }
                    }

                    int nextCalBlocks = 0;
                    if (!ct.IsCancellationRequested &&
                        wantCal &&
                        ds != null &&
                        !string.IsNullOrWhiteSpace(ds.mcpCalendarIcsPath) &&
                        _mcpBridge.GetToolPermission(LocalIcsCalendarAdapter.ToolName) == McpPermissionDecision.AllowReadOnly)
                    {
                        DateTime horizon = nowLocal.AddHours(2.0);
                        if (LocalIcsCalendarAdapter.TryListUpcoming(ds.mcpCalendarIcsPath, nowLocal, daysAhead: 1, out List<IcsCalendarEvent> events, out _, out _))
                        {
                            for (int i = 0; i < events.Count; i++)
                            {
                                IcsCalendarEvent e = events[i];
                                if (!e.IsAllDay && e.EndLocal >= nowLocal && e.StartLocal <= horizon)
                                {
                                    nextCalBlocks++;
                                }
                            }
                        }
                    }

                    lock (_gate)
                    {
                        if (_disposed || ct.IsCancellationRequested || !_isArmed || _isDndCached || _isColdHibernated)
                        {
                            _cachedBuildErrors = 0;
                            _cachedBuildWarnings = 0;
                            _cachedCalendarBlocksNext2h = 0;
                            return;
                        }
                        _cachedBuildErrors = _prefs.useGitBuildLogsConsent ? nextErrs : 0;
                        _cachedBuildWarnings = _prefs.useGitBuildLogsConsent ? nextWarns : 0;
                        _cachedCalendarBlocksNext2h = _prefs.useCalendarConsent ? nextCalBlocks : 0;
                    }
                }
                catch (Exception)
                {
                    lock (_gate)
                    {
                        _cachedBuildErrors = 0;
                        _cachedBuildWarnings = 0;
                        _cachedCalendarBlocksNext2h = 0;
                    }
                }
                finally
                {
                    Interlocked.Exchange(ref _workspacePollInFlight, 0);
                }
            }, ct);
        }

        private static void CancelAndDisposeCts(CancellationTokenSource cts)
        {
            if (cts == null) return;
            try { cts.Cancel(); } catch (ObjectDisposedException) { }
            try { cts.Dispose(); } catch (ObjectDisposedException) { }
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

        private void UpdatePreferences(
            Action<FlowGuardianPreferences> mutator,
            bool resetBuildCache = false,
            bool resetCalendarCache = false)
        {
            lock (_gate)
            {
                mutator(_prefs);
                _prefs.updatedAtUtcMs = Math.Max(_clock.UtcNowMs, _prefs.updatedAtUtcMs + 1L);
                _prefs.Sanitize();
                if (resetBuildCache)
                {
                    _cachedBuildErrors = 0;
                    _cachedBuildWarnings = 0;
                }
                if (resetCalendarCache)
                {
                    _cachedCalendarBlocksNext2h = 0;
                }
                PersistPreferencesLocked();
            }
            EvaluateNow(0f);
        }

        private void PersistPreferencesLocked()
        {
            if (_storage == null) return;
            try
            {
                _storage.SaveFlowGuardianPreferences(_prefs.Clone());
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[DeepWorkFlowGuardianService] Failed saving preferences: {ex.Message}");
            }
        }

        private void UpdateStatusSummaryLocked()
        {
            if (!_isArmed)
            {
                _statusSummary = $"Disarmed (Arm Per Session) • Allowlist: {_prefs.allowedProcesses.Count} apps";
                return;
            }
            int streakMins = (int)(_protectedStreakSeconds / 60f);
            _statusSummary = string.Format(
                CultureInfo.InvariantCulture,
                "{0} ({1:0}% load • {2}m streak) • Strip {3:0}%",
                FlowGuardianSolver.ToSafeWidgetReasonLabel(_lastEvaluation.State),
                _lastEvaluation.OverloadScore01 * 100f,
                streakMins,
                _lastEvaluation.DrumStrip01 * 100f);
        }

        private double GetEpochSec() => _clock.UtcNowMs / 1000.0;

        private void PublishStateChanged(
            FlowGuardianPreferences prefs,
            FlowGuardianEvaluation eval,
            FlowShieldWidgetSnapshot widgetSnap,
            bool isArmed,
            string summary)
        {
            if (_disposed || _eventBus == null) return;
            _eventBus.Publish(new FlowGuardianStateChangedEvent(prefs, eval, widgetSnap, isArmed, summary));
        }

        private void HandleAsmrModeChanged(AsmrSpatialModeChangedEvent evt)
        {
            lock (_gate) _isAsmrCached = evt.Enabled;
            if (evt.Enabled) ReleaseActiveRuntimeEffectsIfNeeded();
        }

        private void HandleFullscreenDndChanged(FullscreenDndChangedEvent evt)
        {
            CancellationTokenSource oldCts = null;
            lock (_gate)
            {
                _isDndCached = evt.IsSuppressed;
                if (evt.IsSuppressed)
                {
                    oldCts = _workspacePollCts;
                    _workspacePollCts = null;
                }
            }
            CancelAndDisposeCts(oldCts);
            if (evt.IsSuppressed) ReleaseActiveRuntimeEffectsIfNeeded();
        }

        private void HandleLongevityChanged(LongevityStateChangedEvent evt)
        {
            string tier = evt.Snapshot?.ActiveTier.ToString() ?? "Performance";
            bool cold = string.Equals(tier, "ColdHibernated", StringComparison.OrdinalIgnoreCase);
            CancellationTokenSource oldCts = null;
            lock (_gate)
            {
                _isColdHibernated = cold;
                if (cold)
                {
                    oldCts = _workspacePollCts;
                    _workspacePollCts = null;
                }
            }
            CancelAndDisposeCts(oldCts);
            if (cold) ReleaseActiveRuntimeEffectsIfNeeded();
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Creative;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;

namespace JoyfulPascal.Desktop.Behavior
{
    /// <summary>
    /// Coordinates Roadmap #22 (F2) Silent Micro-Gesture &amp; Haptic Pocket Link ("Quiet Pulse").
    ///
    /// Strict Privacy, Security &amp; ASMR Guardrails:
    ///  - Opt-in (disabled by default); only preferences persisted via DPAPI (zero telemetry stored).
    ///  - Bounded RAM-only indicator ring (&lt;= 64) &amp; outbound LAN pulse queue (&lt;= 16, TTL 30s)
    ///    purged synchronously on opt-out, pause, or dispose.
    ///  - Desktop 30-finger gestures reuse WebcamPoseMirrorService's non-hijack CPU consumer lease
    ///    with exponential backoff (0 MB VRAM, zero full-body hijack).
    ///  - During Option 1 ASMR (AsmrHeadRest), never switches activity, never unhides HoloKeyboard,
    ///    never speaks TTS, and never pops intrusive HUD overlays.
    /// </summary>
    public sealed class QuietPulseService : IDisposable
    {
        public const string WebcamConsumerId = "QuietPulse";
        private const int MaxPendingIncomingActions = 16;

        private readonly IQuietPulseStorage _prefsStorage;
        private readonly ICompanionStorage _companionStorage;
        private readonly MiyukiUnityBridge _bridge;
        private readonly WebcamPoseMirrorService _webcamService;
        private readonly PomodoroFocusController _pomodoro;
        private readonly DesktopVoiceManager _voiceManager;
        private readonly CompanionEventBus _eventBus;
        private readonly IEmgGestureProvider _bleProvider;
        private readonly IHapticPatternDriver _hapticDriver;
        private readonly bool _ownsBleAdapter;
        private readonly ISystemClock _clock;
        private readonly Func<bool> _isDndProbe;

        private readonly object _gate = new object();
        private readonly QuietPulseGestureStateMachine _stateMachine = new QuietPulseGestureStateMachine();
        private readonly Queue<QuietPulseIndicatorEntry> _indicatorRing =
            new Queue<QuietPulseIndicatorEntry>(QuietPulseProtocol.MaxRingBufferIndicators);
        private readonly List<QuietPulseSignalPayload> _outboundPulses =
            new List<QuietPulseSignalPayload>(QuietPulseProtocol.MaxPendingOutboundPulses);
        private readonly Queue<(string Source, QuietPulseGestureKind Gesture, QuietPulseActionKind Action)> _pendingIncoming =
            new Queue<(string, QuietPulseGestureKind, QuietPulseActionKind)>(MaxPendingIncomingActions);

        private QuietPulsePreferences _prefs;
        private bool _holdsWebcamLease;
        private int _webcamFailCount;
        private long _nextWebcamRetryMs;
        private bool _isHostPaused;
        private volatile bool _disposed;
        private bool _outboundQueueDrainedDirty;
        private PomodoroPhase _lastSeenPomodoroPhase = PomodoroPhase.Idle;
        private bool _hasSeenPomodoroPhase;

        public event Action OnStateChanged;

        public bool HoldsWebcamLease => _holdsWebcamLease;

        public int IndicatorCount
        {
            get { lock (_gate) return _indicatorRing.Count; }
        }

        public int PendingOutboundPulseCount
        {
            get
            {
                lock (_gate)
                {
                    PruneExpiredOutboundLocked(_clock.UtcNowMs);
                    return _outboundPulses.Count;
                }
            }
        }

        public QuietPulseService(
            IQuietPulseStorage prefsStorage,
            ICompanionStorage companionStorage = null,
            MiyukiUnityBridge bridge = null,
            WebcamPoseMirrorService webcamService = null,
            PomodoroFocusController pomodoro = null,
            DesktopVoiceManager voiceManager = null,
            CompanionEventBus eventBus = null,
            IEmgGestureProvider bleProvider = null,
            IHapticPatternDriver hapticDriver = null,
            ISystemClock clock = null,
            Func<bool> isDndProbe = null)
        {
            _prefsStorage = prefsStorage;
            _companionStorage = companionStorage;
            _bridge = bridge;
            _webcamService = webcamService;
            _pomodoro = pomodoro;
            _voiceManager = voiceManager;
            _eventBus = eventBus;
            _clock = clock ?? new SystemClock();
            _isDndProbe = isDndProbe;

            if (bleProvider == null && hapticDriver == null)
            {
                var managed = new ManagedQuietPulseBleAdapter();
                _bleProvider = managed;
                _hapticDriver = managed;
                _ownsBleAdapter = true;
            }
            else
            {
                _bleProvider = bleProvider;
                _hapticDriver = hapticDriver;
                _ownsBleAdapter = false;
            }

            _prefs = QuietPulsePreferences.Sanitize(_prefsStorage?.LoadQuietPulsePreferences());

            if (_bleProvider != null)
            {
                _bleProvider.OnWearableGesture += HandleWearableGesture;
            }
            if (_eventBus != null)
            {
                _eventBus.Subscribe<PomodoroPhaseChangedEvent>(HandlePomodoroPhaseChanged);
                _eventBus.Subscribe<AsmrSpatialModeChangedEvent>(HandleAsmrSpatialModeChanged);
            }
            SyncBleArmState();
        }

        public QuietPulsePreferences GetPreferencesSnapshot()
        {
            lock (_gate) return _prefs.Clone();
        }

        public IReadOnlyList<QuietPulseIndicatorEntry> GetIndicatorsSnapshot()
        {
            lock (_gate) return _indicatorRing.ToArray();
        }

        public void SetEnabled(bool enabled)
        {
            if (_disposed) return;
            lock (_gate)
            {
                _prefs.enabled = enabled;
                if (!enabled)
                {
                    PurgeEphemeralRamLocked();
                }
                else
                {
                    _webcamFailCount = 0;
                    _nextWebcamRetryMs = 0L;
                }
            }
            if (!enabled) ReleaseWebcamLeaseSafe();
            SyncBleArmState();
            PersistPreferences();
            OnStateChanged?.Invoke();
        }

        public void SetDesktopWebcamMicroGesturesEnabled(bool enabled)
        {
            if (_disposed) return;
            lock (_gate)
            {
                _prefs.desktopWebcamMicroGesturesEnabled = enabled;
                _webcamFailCount = 0;
                _nextWebcamRetryMs = 0L;
                if (!enabled) _stateMachine.Reset();
            }
            if (!enabled) ReleaseWebcamLeaseSafe();
            PersistPreferences();
            OnStateChanged?.Invoke();
        }

        public void SetPomodoroHapticSyncEnabled(bool enabled)
        {
            if (_disposed) return;
            lock (_gate) _prefs.pomodoroHapticSyncEnabled = enabled;
            PersistPreferences();
            OnStateChanged?.Invoke();
        }

        public void SetAsmrBreathHapticEnabled(bool enabled)
        {
            if (_disposed) return;
            lock (_gate) _prefs.asmrBreathHapticEnabled = enabled;
            PersistPreferences();
            OnStateChanged?.Invoke();
        }

        public void SetBleWearableEnabled(bool enabled)
        {
            if (_disposed) return;
            lock (_gate) _prefs.bleWearableEnabled = enabled;
            SyncBleArmState();
            PersistPreferences();
            OnStateChanged?.Invoke();
        }

        public void SetHapticIntensity(float intensity01)
        {
            if (_disposed) return;
            lock (_gate) _prefs.hapticIntensity01 = QuietPulseProtocol.SanitizeIntensity(intensity01);
            PersistPreferences();
            OnStateChanged?.Invoke();
        }

        public void CycleBindingForGesture(QuietPulseGestureKind gesture)
        {
            if (_disposed) return;
            lock (_gate)
            {
                QuietPulseActionKind cur = _prefs.ResolveActionForGesture(gesture);
                QuietPulseActionKind next = cur switch
                {
                    QuietPulseActionKind.TogglePomodoro => QuietPulseActionKind.SilentCheckIn,
                    QuietPulseActionKind.SilentCheckIn => QuietPulseActionKind.SaveQuietBookmark,
                    QuietPulseActionKind.SaveQuietBookmark => QuietPulseActionKind.ToggleVoiceMute,
                    QuietPulseActionKind.ToggleVoiceMute => QuietPulseActionKind.SendWarmPulse,
                    QuietPulseActionKind.SendWarmPulse => QuietPulseActionKind.None,
                    _ => QuietPulseActionKind.TogglePomodoro
                };
                switch (gesture)
                {
                    case QuietPulseGestureKind.AirPinch: _prefs.AirPinchActionEnum = next; break;
                    case QuietPulseGestureKind.DoublePinch: _prefs.DoublePinchActionEnum = next; break;
                    case QuietPulseGestureKind.PeaceSign: _prefs.PeaceSignActionEnum = next; break;
                    case QuietPulseGestureKind.OpenPalmHold: _prefs.OpenPalmHoldActionEnum = next; break;
                }
            }
            PersistPreferences();
            OnStateChanged?.Invoke();
        }

        public bool EmitTestPulse(QuietPulsePatternKind pattern, float breathHz = 0f)
        {
            if (_disposed) return false;
            QuietPulsePatternKind safe = QuietPulseProtocol.SanitizePattern(pattern);
            if (safe == QuietPulsePatternKind.None) return false;

            bool isAsmrActive = _bridge != null && _bridge.IsAsmrHeadRestActive;
            float intensity;
            lock (_gate)
            {
                if (_disposed || !_prefs.enabled) return false;
                intensity = (isAsmrActive || safe == QuietPulsePatternKind.AsmrBreathPulse)
                    ? Math.Min(_prefs.hapticIntensity01, 0.55f)
                    : _prefs.hapticIntensity01;
                EnqueueOutboundPulseLocked(safe, intensity, breathHz, _clock.UtcNowMs);
                RecordIndicatorLocked("TestPulse", QuietPulseGestureKind.None, safe, QuietPulseActionKind.SendWarmPulse, $"Queued {safe} haptic pulse");
            }
            _hapticDriver?.TryEmitPattern(safe, intensity, breathHz);
            OnStateChanged?.Invoke();
            return true;
        }

        /// <summary>
        /// Thread-safe encrypted LAN v3 handler invoked from LanContinuousMeshSyncService worker threads.
        /// Validates the strict 8-key zero-PII payload, enqueues any phone action onto the main-thread queue,
        /// and drains Desktop's bounded outbound Desktop->Phone haptic pulse queue in the response.
        /// </summary>
        public string HandleIncomingLanSignalJson(string peerId, string rawJson)
        {
            if (_disposed)
            {
                return QuietPulseProtocol.SerializeOutboundQueueResponseJson(false, null, "disposed");
            }

            long nowMs = _clock.UtcNowMs;
            lock (_gate)
            {
                if (_disposed || !_prefs.enabled || _isHostPaused)
                {
                    return QuietPulseProtocol.SerializeOutboundQueueResponseJson(false, null, _disposed ? "disposed" : "disabled");
                }
            }

            if (!QuietPulseProtocol.TryParseSignalWireJson(rawJson, out QuietPulseSignalPayload incoming))
            {
                return QuietPulseProtocol.SerializeOutboundQueueResponseJson(false, null, "invalid_payload");
            }

            List<QuietPulseSignalPayload> drained;
            lock (_gate)
            {
                if (_disposed || !_prefs.enabled || _isHostPaused)
                {
                    return QuietPulseProtocol.SerializeOutboundQueueResponseJson(false, null, _disposed ? "disposed" : "disabled");
                }

                if (string.Equals(incoming.Direction, QuietPulseProtocol.DirectionPhoneToDesktop, StringComparison.Ordinal))
                {
                    QuietPulseActionKind resolvedAction = incoming.Action != QuietPulseActionKind.None
                        ? incoming.Action
                        : _prefs.ResolveActionForGesture(incoming.Gesture);
                    if (resolvedAction != QuietPulseActionKind.None || incoming.Gesture != QuietPulseGestureKind.None)
                    {
                        while (_pendingIncoming.Count >= MaxPendingIncomingActions) _pendingIncoming.Dequeue();
                        _pendingIncoming.Enqueue(("PhoneLAN", incoming.Gesture, resolvedAction));
                    }
                    if (incoming.Pattern != QuietPulsePatternKind.None)
                    {
                        RecordIndicatorLocked("PhoneLAN", incoming.Gesture, incoming.Pattern, resolvedAction, $"Phone pulse: {incoming.Pattern}");
                        _outboundQueueDrainedDirty = true;
                    }
                }

                PruneExpiredOutboundLocked(nowMs);
                drained = new List<QuietPulseSignalPayload>(_outboundPulses);
                if (_outboundPulses.Count > 0)
                {
                    _outboundPulses.Clear();
                    _outboundQueueDrainedDirty = true;
                }
            }

            return QuietPulseProtocol.SerializeOutboundQueueResponseJson(true, drained, "ok");
        }

        /// <summary>
        /// Deterministic pose injection hook for EditMode/PlayMode testing without physical webcam hardware.
        /// </summary>
        public QuietPulseGestureKind EvaluatePoseFrameDirect(LivePoseFrame frame, long nowMs)
        {
            if (_disposed || frame == null) return QuietPulseGestureKind.None;
            bool isEnabled;
            lock (_gate) isEnabled = _prefs.enabled && !_isHostPaused;
            if (!isEnabled) return QuietPulseGestureKind.None;

            DualHandMicroGestureMetrics metrics = QuietPulseFingerExtractor.ExtractFromLivePose(frame);
            if (!metrics.HasAnyValidHand) return QuietPulseGestureKind.None;

            QuietPulseGestureKind fired;
            QuietPulseActionKind action;
            lock (_gate)
            {
                fired = _stateMachine.Step(metrics.AirPinchScore01, metrics.PeaceSignScore01, metrics.OpenPalmScore01, nowMs);
                action = fired != QuietPulseGestureKind.None ? _prefs.ResolveActionForGesture(fired) : QuietPulseActionKind.None;
            }
            if (fired != QuietPulseGestureKind.None)
            {
                ExecuteQuietActionOnMainThread("Webcam30Finger", fired, action);
            }
            return fired;
        }

        /// <summary>
        /// Main-thread drain invoked by LAN Mesh callbacks without re-stepping webcam gesture evaluation.
        /// </summary>
        public void DrainPendingLanActionsOnMainThread()
        {
            if (_disposed) return;
            bool executedAny = false;
            while (true)
            {
                (string Source, QuietPulseGestureKind Gesture, QuietPulseActionKind Action) item;
                lock (_gate)
                {
                    if (_pendingIncoming.Count == 0) break;
                    item = _pendingIncoming.Dequeue();
                }
                executedAny = true;
                ExecuteQuietActionOnMainThread(item.Source, item.Gesture, item.Action);
            }

            bool queueDirty;
            lock (_gate)
            {
                queueDirty = _outboundQueueDrainedDirty;
                _outboundQueueDrainedDirty = false;
            }
            if (queueDirty && !executedAny)
            {
                OnStateChanged?.Invoke();
            }
        }

        public void Tick(float dt)
        {
            if (_disposed) return;

            // 1. Drain any incoming Phone LAN or BLE actions safely on Unity main thread
            DrainPendingLanActionsOnMainThread();

            bool wantsWebcam;
            bool isDnd = _isDndProbe != null && _isDndProbe();
            lock (_gate)
            {
                wantsWebcam = _prefs.enabled && _prefs.desktopWebcamMicroGesturesEnabled && !_isHostPaused && !isDnd;
            }

            if (!wantsWebcam)
            {
                if (_holdsWebcamLease) ReleaseWebcamLeaseSafe();
                return;
            }

            if (_holdsWebcamLease && _webcamService != null && !_webcamService.IsHeadOnlyStreamActive && !_webcamService.IsMirrorEnabled)
            {
                _holdsWebcamLease = false;
                _webcamService.ReleaseHeadOnlyConsumer(WebcamConsumerId);
                RecordWebcamFailure();
            }

            long nowMs = _clock.UtcNowMs;
            if (!_holdsWebcamLease && _webcamService != null && nowMs >= _nextWebcamRetryMs)
            {
                _holdsWebcamLease = _webcamService.AcquireHeadOnlyConsumer(WebcamConsumerId, preferCpuDevice: true);
                if (_holdsWebcamLease)
                {
                    _webcamFailCount = 0;
                    _nextWebcamRetryMs = 0L;
                }
                else
                {
                    RecordWebcamFailure();
                }
            }

            if (_holdsWebcamLease && _webcamService != null &&
                _webcamService.TryPeekLatestRawFrame(out LivePoseFrame pose) &&
                pose != null && pose.HasFingerBones)
            {
                EvaluatePoseFrameDirect(pose, nowMs);
            }
        }

        public void OnHostPaused()
        {
            if (_disposed) return;
            lock (_gate)
            {
                _isHostPaused = true;
                PurgeEphemeralRamLocked();
            }
            ReleaseWebcamLeaseSafe();
            _bleProvider?.Disarm();
            OnStateChanged?.Invoke();
        }

        public void OnHostResumed()
        {
            if (_disposed) return;
            lock (_gate)
            {
                _isHostPaused = false;
                _webcamFailCount = 0;
                _nextWebcamRetryMs = 0L;
            }
            SyncBleArmState();
            OnStateChanged?.Invoke();
        }

        public string BuildIndicatorSummaryLine()
        {
            lock (_gate)
            {
                int count = _indicatorRing.Count;
                if (count == 0)
                {
                    return "RAM-only ring (0/64) • Zero telemetry persisted • ASMR-safe";
                }
                QuietPulseIndicatorEntry latest = default;
                foreach (var entry in _indicatorRing) latest = entry;
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "RAM ring ({0}/{1}) • Last: [{2}] {3}",
                    count,
                    QuietPulseProtocol.MaxRingBufferIndicators,
                    latest.Source,
                    latest.Summary);
            }
        }

        private void ExecuteQuietActionOnMainThread(string source, QuietPulseGestureKind gesture, QuietPulseActionKind action)
        {
            if (_disposed) return;
            bool isEnabled;
            bool pomodoroSyncEnabled;
            float intensity;
            lock (_gate)
            {
                isEnabled = !_disposed && _prefs.enabled && !_isHostPaused;
                pomodoroSyncEnabled = _prefs.pomodoroHapticSyncEnabled;
                intensity = _prefs.hapticIntensity01;
            }
            if (!isEnabled) return;

            bool isAsmrActive = _bridge != null && _bridge.IsAsmrHeadRestActive;
            if (isAsmrActive)
            {
                intensity = Math.Min(intensity, 0.55f);
            }

            QuietPulsePatternKind ackPattern = QuietPulsePatternKind.GentleCheckIn;
            string summary = $"{gesture} -> {action}";

            switch (action)
            {
                case QuietPulseActionKind.TogglePomodoro:
                    if (_pomodoro != null)
                    {
                        if (_pomodoro.IsRunning)
                        {
                            _pomodoro.Pause();
                            summary = "Pomodoro paused silently";
                            ackPattern = QuietPulsePatternKind.SoftHeartbeat;
                        }
                        else if (_pomodoro.IsPaused && _pomodoro.CurrentPhase != PomodoroPhase.Idle)
                        {
                            _pomodoro.Resume();
                            summary = "Pomodoro resumed silently";
                            ackPattern = QuietPulsePatternKind.PomodoroFocusStart;
                        }
                        else
                        {
                            _pomodoro.StartFocus();
                            summary = "Pomodoro focus started silently";
                            // Avoid double-emitting PomodoroFocusStart when PomodoroPhaseChangedEvent already emitted it
                            ackPattern = pomodoroSyncEnabled ? QuietPulsePatternKind.None : QuietPulsePatternKind.PomodoroFocusStart;
                        }
                    }
                    break;

                case QuietPulseActionKind.SaveQuietBookmark:
                    SaveSanitizedQuietBookmark();
                    summary = "Quiet bookmark saved";
                    ackPattern = QuietPulsePatternKind.QuietBookmarkAck;
                    break;

                case QuietPulseActionKind.ToggleVoiceMute:
                    ToggleVoiceMuteSilently();
                    summary = "Voice mute toggled silently";
                    ackPattern = QuietPulsePatternKind.SoftHeartbeat;
                    break;

                case QuietPulseActionKind.SilentCheckIn:
                    summary = isAsmrActive ? "Silent ASMR check-in pulse" : "Silent check-in acknowledged";
                    ackPattern = QuietPulsePatternKind.GentleCheckIn;
                    // Strictly preserve Option 1 ASMR: never switch activity, never unhide HoloKeyboard, never speak TTS.
                    break;

                case QuietPulseActionKind.SendWarmPulse:
                    summary = "Warm heartbeat pulse sent";
                    ackPattern = QuietPulsePatternKind.SoftHeartbeat;
                    break;

                default:
                    summary = $"Observed {gesture} (unbound)";
                    ackPattern = QuietPulsePatternKind.None;
                    break;
            }

            long nowMs = _clock.UtcNowMs;
            lock (_gate)
            {
                if (_disposed) return;
                RecordIndicatorLocked(source, gesture, ackPattern, action, summary);
                if (ackPattern != QuietPulsePatternKind.None)
                {
                    EnqueueOutboundPulseLocked(ackPattern, intensity, 0f, nowMs);
                }
            }
            if (ackPattern != QuietPulsePatternKind.None)
            {
                _hapticDriver?.TryEmitPattern(ackPattern, intensity, 0f);
            }
            OnStateChanged?.Invoke();
        }

        private void SaveSanitizedQuietBookmark()
        {
            if (_companionStorage == null) return;
            long nowMs = _clock.UtcNowMs;
            string timeTag = DateTimeOffset.FromUnixTimeMilliseconds(nowMs).ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture);
            var note = new QuickNoteDto
            {
                id = "qp_bm_" + nowMs.ToString(CultureInfo.InvariantCulture),
                title = $"Quiet Bookmark ({timeTag})",
                body = $"Marked silently via Quiet Pulse at {timeTag}.",
                createdAtMs = nowMs,
                updatedAtMs = nowMs,
                pinned = false,
                deleted = false
            };
            SafeExecution.TryBestEffort(() => _companionStorage.UpsertQuickNote(note));
        }

        private void ToggleVoiceMuteSilently()
        {
            if (_companionStorage == null) return;
            SafeExecution.TryBestEffort(() =>
            {
                CompanionSettingsDto cs = _companionStorage.LoadCompanionSettings();
                cs.ttsEnabled = !cs.ttsEnabled;
                _companionStorage.SaveCompanionSettings(cs);
                if (!cs.ttsEnabled) _voiceManager?.Stop();
            });
        }

        private void HandleWearableGesture(QuietPulseGestureKind gesture, float confidence01)
        {
            if (_disposed || gesture == QuietPulseGestureKind.None) return;
            lock (_gate)
            {
                if (_disposed || !_prefs.enabled || !_prefs.bleWearableEnabled || _isHostPaused) return;
                QuietPulseActionKind action = _prefs.ResolveActionForGesture(gesture);
                while (_pendingIncoming.Count >= MaxPendingIncomingActions) _pendingIncoming.Dequeue();
                _pendingIncoming.Enqueue(("BLE", gesture, action));
            }
        }

        private void HandlePomodoroPhaseChanged(PomodoroPhaseChangedEvent evt)
        {
            if (_disposed) return;
            bool isAsmrActive = _bridge != null && _bridge.IsAsmrHeadRestActive;
            QuietPulsePatternKind pattern = QuietPulsePatternKind.None;
            float intensity;
            lock (_gate)
            {
                bool phaseChanged = !_hasSeenPomodoroPhase || _lastSeenPomodoroPhase != evt.Phase;
                _lastSeenPomodoroPhase = evt.Phase;
                _hasSeenPomodoroPhase = true;
                if (_disposed || !phaseChanged || !_prefs.enabled || !_prefs.pomodoroHapticSyncEnabled || _isHostPaused || evt.IsPaused)
                {
                    return;
                }
                intensity = isAsmrActive ? Math.Min(_prefs.hapticIntensity01, 0.55f) : _prefs.hapticIntensity01;
                if (evt.Phase == PomodoroPhase.FocusWork)
                {
                    pattern = QuietPulsePatternKind.PomodoroFocusStart;
                }
                else if (evt.Phase == PomodoroPhase.ShortBreak || evt.Phase == PomodoroPhase.LongBreak)
                {
                    pattern = QuietPulsePatternKind.PomodoroBreakWave;
                }
                if (pattern != QuietPulsePatternKind.None)
                {
                    EnqueueOutboundPulseLocked(pattern, intensity, 0f, _clock.UtcNowMs);
                    RecordIndicatorLocked("Pomodoro", QuietPulseGestureKind.None, pattern, QuietPulseActionKind.None, $"Phase {evt.Phase} -> {pattern}");
                }
            }
            if (pattern != QuietPulsePatternKind.None)
            {
                _hapticDriver?.TryEmitPattern(pattern, intensity, 0f);
                OnStateChanged?.Invoke();
            }
        }

        private void HandleAsmrSpatialModeChanged(AsmrSpatialModeChangedEvent evt)
        {
            if (_disposed || !evt.Enabled) return;
            float intensity;
            float breathHz = 0.14f;
            if (_bridge != null && _bridge.ActiveSleepBreathRateHz > 0.05f)
            {
                breathHz = QuietPulseProtocol.SanitizeBreathHz(_bridge.ActiveSleepBreathRateHz);
            }
            lock (_gate)
            {
                if (_disposed || !_prefs.enabled || !_prefs.asmrBreathHapticEnabled || _isHostPaused) return;
                intensity = Math.Min(_prefs.hapticIntensity01, 0.55f);
                EnqueueOutboundPulseLocked(QuietPulsePatternKind.AsmrBreathPulse, intensity, breathHz, _clock.UtcNowMs);
                RecordIndicatorLocked("ASMR", QuietPulseGestureKind.None, QuietPulsePatternKind.AsmrBreathPulse, QuietPulseActionKind.None, "ASMR breath pulse synced");
            }
            _hapticDriver?.TryEmitPattern(QuietPulsePatternKind.AsmrBreathPulse, intensity, breathHz);
            OnStateChanged?.Invoke();
        }

        private void EnqueueOutboundPulseLocked(QuietPulsePatternKind pattern, float intensity01, float breathHz, long nowMs)
        {
            PruneExpiredOutboundLocked(nowMs);
            while (_outboundPulses.Count >= QuietPulseProtocol.MaxPendingOutboundPulses)
            {
                _outboundPulses.RemoveAt(0);
            }
            _outboundPulses.Add(new QuietPulseSignalPayload
            {
                Direction = QuietPulseProtocol.DirectionDesktopToPhone,
                Pattern = pattern,
                Gesture = QuietPulseGestureKind.None,
                Action = QuietPulseActionKind.None,
                Intensity01 = QuietPulseProtocol.SanitizeIntensity(intensity01),
                BreathHz = QuietPulseProtocol.SanitizeBreathHz(breathHz),
                TimestampMs = nowMs
            });
        }

        private void PruneExpiredOutboundLocked(long nowMs)
        {
            for (int i = _outboundPulses.Count - 1; i >= 0; i--)
            {
                long ts = _outboundPulses[i].TimestampMs;
                if (ts > 0L && nowMs > ts && (nowMs - ts) > QuietPulseProtocol.OutboundPulseTtlMs)
                {
                    _outboundPulses.RemoveAt(i);
                }
            }
        }

        private void RecordIndicatorLocked(string source, QuietPulseGestureKind gesture, QuietPulsePatternKind pattern, QuietPulseActionKind action, string summary)
        {
            while (_indicatorRing.Count >= QuietPulseProtocol.MaxRingBufferIndicators)
            {
                _indicatorRing.Dequeue();
            }
            _indicatorRing.Enqueue(new QuietPulseIndicatorEntry
            {
                TimestampMs = _clock.UtcNowMs,
                Source = source ?? "System",
                Gesture = gesture,
                Pattern = pattern,
                Action = action,
                Summary = summary ?? string.Empty
            });
        }

        private void PurgeEphemeralRamLocked()
        {
            _indicatorRing.Clear();
            _outboundPulses.Clear();
            _pendingIncoming.Clear();
            _stateMachine.Reset();
        }

        private void SyncBleArmState()
        {
            if (_bleProvider == null) return;
            bool shouldArm;
            lock (_gate) shouldArm = !_disposed && _prefs.enabled && _prefs.bleWearableEnabled && !_isHostPaused;
            if (shouldArm) _bleProvider.TryArm();
            else _bleProvider.Disarm();
        }

        private void ReleaseWebcamLeaseSafe()
        {
            if (_holdsWebcamLease)
            {
                _holdsWebcamLease = false;
                _webcamService?.ReleaseHeadOnlyConsumer(WebcamConsumerId);
            }
            lock (_gate) _stateMachine.Reset();
        }

        private void RecordWebcamFailure()
        {
            _webcamFailCount = Math.Min(_webcamFailCount + 1, 4);
            long delayMs = Math.Min(30_000L, 5_000L * (1L << (_webcamFailCount - 1)));
            _nextWebcamRetryMs = _clock.UtcNowMs + delayMs;
        }

        private void PersistPreferences()
        {
            QuietPulsePreferences snap;
            lock (_gate) snap = _prefs.Clone();
            _prefsStorage?.SaveQuietPulsePreferences(snap);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_eventBus != null)
            {
                _eventBus.Unsubscribe<PomodoroPhaseChangedEvent>(HandlePomodoroPhaseChanged);
                _eventBus.Unsubscribe<AsmrSpatialModeChangedEvent>(HandleAsmrSpatialModeChanged);
            }
            if (_bleProvider != null)
            {
                _bleProvider.OnWearableGesture -= HandleWearableGesture;
                _bleProvider.Disarm();
            }
            ReleaseWebcamLeaseSafe();
            lock (_gate) PurgeEphemeralRamLocked();
            if (_ownsBleAdapter)
            {
                (_bleProvider as IDisposable)?.Dispose();
            }
        }
    }
}

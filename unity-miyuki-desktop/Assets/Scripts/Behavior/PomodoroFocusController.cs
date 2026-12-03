using System;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;

namespace JoyfulPascal.Desktop.Behavior
{
    /// <summary>
    /// Manages Pomodoro focus and break cycles, syncing tray timer status and notifying
    /// Miyuki with celebratory gestures/nudges upon completing work intervals.
    /// </summary>
    public sealed class PomodoroFocusController : ICompanionModule
    {
        private readonly DesktopWindowController _injectedWindowController;

        private CompanionEventBus _eventBus;
        private ISystemClock _clock;
        private MiyukiUnityBridge _bridge;
        private DesktopWindowController _windowController;
        private bool _initialized;

        private PomodoroPhase _phase = PomodoroPhase.Idle;
        private bool _isPaused;
        private float _remainingSeconds;
        private int _completedFocusCycles;
        private bool _isDndSuppressed;
        private float _lastClockRealtime;

        private int _workMinutes = 25;
        private int _shortBreakMinutes = 5;
        private int _longBreakMinutes = 15;
        private int _cyclesBeforeLongBreak = 4;

        public string ModuleId => nameof(PomodoroFocusController);
        public PomodoroPhase CurrentPhase => _phase;
        public bool IsPaused => _isPaused;
        public bool IsRunning => _phase != PomodoroPhase.Idle && !_isPaused;
        public float RemainingSeconds => _remainingSeconds;
        public int CompletedFocusCycles => _completedFocusCycles;
        public int WorkMinutes => _workMinutes;
        public int ShortBreakMinutes => _shortBreakMinutes;
        public int LongBreakMinutes => _longBreakMinutes;
        public int CyclesBeforeLongBreak => _cyclesBeforeLongBreak;

        public PomodoroFocusController(DesktopWindowController windowController = null)
        {
            _injectedWindowController = windowController;
        }

        public void Initialize(CompanionContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));

            _eventBus = context.EventBus;
            _clock = context.Clock;
            _bridge = context.Bridge;
            _windowController = _injectedWindowController
                ?? (context.TryGetService(out DesktopWindowController winCtrl) ? winCtrl : null);

            _lastClockRealtime = _clock.RealtimeSinceStartup;

            _eventBus.Subscribe<TrayFocusTimerRequestedEvent>(HandleTrayFocusRequested);
            _eventBus.Subscribe<FullscreenDndChangedEvent>(HandleFullscreenDndChanged);
            _eventBus.Subscribe<SettingsUpdatedEvent>(HandleSettingsUpdated);
            _initialized = true;
        }

        public void Tick(float deltaTime)
        {
            if (!_initialized) return;

            float dt = ComputeStepDelta(deltaTime);
            if (_phase == PomodoroPhase.Idle || _isPaused || dt <= 0f)
            {
                return;
            }

            _remainingSeconds -= dt;
            if (_remainingSeconds <= 0f)
            {
                AdvancePhase();
            }
        }

        public void Shutdown()
        {
            if (!_initialized) return;
            _initialized = false;

            if (_eventBus != null)
            {
                _eventBus.Unsubscribe<TrayFocusTimerRequestedEvent>(HandleTrayFocusRequested);
                _eventBus.Unsubscribe<FullscreenDndChangedEvent>(HandleFullscreenDndChanged);
                _eventBus.Unsubscribe<SettingsUpdatedEvent>(HandleSettingsUpdated);
            }

            _windowController?.SetFocusTimerRunningState(false);
        }

        /// <summary>
        /// Starts a new focus work interval from Idle or restarts FocusWork.
        /// </summary>
        public void StartFocus()
        {
            _phase = PomodoroPhase.FocusWork;
            _isPaused = false;
            _remainingSeconds = _workMinutes * 60f;
            SyncWindowTimerState();
            PublishPhaseChanged();
        }

        /// <summary>
        /// Pauses the active Pomodoro countdown without losing remaining time.
        /// </summary>
        public void Pause()
        {
            if (_phase == PomodoroPhase.Idle || _isPaused) return;
            _isPaused = true;
            SyncWindowTimerState();
            PublishPhaseChanged();
        }

        /// <summary>
        /// Resumes a paused Pomodoro phase.
        /// </summary>
        public void Resume()
        {
            if (_phase == PomodoroPhase.Idle || !_isPaused) return;
            _isPaused = false;
            SyncWindowTimerState();
            PublishPhaseChanged();
        }

        /// <summary>
        /// Resets the Pomodoro state machine to Idle and clears completed cycle counts.
        /// </summary>
        public void Reset()
        {
            _phase = PomodoroPhase.Idle;
            _isPaused = false;
            _remainingSeconds = 0f;
            _completedFocusCycles = 0;
            SyncWindowTimerState();
            PublishPhaseChanged();
        }

        /// <summary>
        /// Immediately advances from the active focus or break phase to the next phase.
        /// </summary>
        public void SkipPhase()
        {
            if (_phase == PomodoroPhase.Idle) return;
            AdvancePhase();
        }

        /// <summary>
        /// Starts focus when Idle, pauses when running, or resumes when paused.
        /// </summary>
        public void ToggleStartPause()
        {
            if (_phase == PomodoroPhase.Idle)
            {
                StartFocus();
            }
            else if (_isPaused)
            {
                Resume();
            }
            else
            {
                Pause();
            }
        }

        /// <summary>
        /// Updates work, short-break, long-break durations (in minutes) and long-break cycle cadence.
        /// </summary>
        public void Configure(int workMin, int shortBreakMin, int longBreakMin, int cyclesBeforeLongBreak = 4)
        {
            _workMinutes = Math.Clamp(workMin, 1, 120);
            _shortBreakMinutes = Math.Clamp(shortBreakMin, 1, 120);
            _longBreakMinutes = Math.Clamp(longBreakMin, 1, 120);
            _cyclesBeforeLongBreak = Math.Clamp(cyclesBeforeLongBreak, 1, 12);

            _eventBus?.Publish(new PomodoroSettingsUpdatedEvent(
                _workMinutes,
                _shortBreakMinutes,
                _longBreakMinutes,
                _cyclesBeforeLongBreak));
        }

        private float ComputeStepDelta(float deltaTime)
        {
            float now = _clock != null ? _clock.RealtimeSinceStartup : 0f;
            float clockDt = now - _lastClockRealtime;
            _lastClockRealtime = now;

            if (clockDt > 0f) return clockDt;
            return deltaTime > 0f ? deltaTime : 0f;
        }

        private void AdvancePhase()
        {
            if (_phase == PomodoroPhase.FocusWork)
            {
                _completedFocusCycles++;
                bool isLongBreak = (_completedFocusCycles % _cyclesBeforeLongBreak) == 0;
                _phase = isLongBreak ? PomodoroPhase.LongBreak : PomodoroPhase.ShortBreak;
                _remainingSeconds = (isLongBreak ? _longBreakMinutes : _shortBreakMinutes) * 60f;
                _isPaused = false;

                if (!_isDndSuppressed)
                {
                    _bridge?.SetExpression("happy");
                    _bridge?.SetGesture("Peace", 3.0f);
                    string msg = isLongBreak
                        ? $"Great work completing {_completedFocusCycles} focus sessions! Enjoy a {_longBreakMinutes}-minute long break."
                        : $"Focus session complete! Let's take a {_shortBreakMinutes}-minute break and stretch.";
                    _eventBus?.Publish(new CompanionSpeechRequestedEvent(
                        msg,
                        emotion: "happy",
                        gesture: "Peace",
                        speakVoice: true,
                        isAmbient: true,
                        spokenJapaneseText: "集中のお時間お疲れ様でした。少し休憩して背伸びいたしましょう。",
                        curatedLineId: "pomodoro_focus_complete"));
                }

                SyncWindowTimerState();
                PublishPhaseChanged();
                return;
            }

            _phase = PomodoroPhase.FocusWork;
            _remainingSeconds = _workMinutes * 60f;
            _isPaused = false;

            if (!_isDndSuppressed)
            {
                _bridge?.SetExpression("happy");
                _bridge?.SetGesture("Nod", 2.5f);
                _eventBus?.Publish(new CompanionSpeechRequestedEvent(
                    $"Break finished! Starting a fresh {_workMinutes}-minute focus session.",
                    emotion: "happy",
                    gesture: "Nod",
                    speakVoice: true,
                    isAmbient: true,
                    spokenJapaneseText: "休憩が終わりましたわ。次の集中のお時間を始めましょうか。",
                    curatedLineId: "pomodoro_break_finished"));
            }

            SyncWindowTimerState();
            PublishPhaseChanged();
        }

        private void SyncWindowTimerState()
        {
            _windowController?.SetFocusTimerRunningState(IsRunning);
        }

        private void PublishPhaseChanged()
        {
            _eventBus?.Publish(new PomodoroPhaseChangedEvent(
                _phase,
                _remainingSeconds,
                _completedFocusCycles,
                _isPaused));
        }

        private void HandleTrayFocusRequested(TrayFocusTimerRequestedEvent evt)
        {
            ToggleStartPause();
        }

        private void HandleFullscreenDndChanged(FullscreenDndChangedEvent evt)
        {
            _isDndSuppressed = evt.IsSuppressed;
        }

        private void HandleSettingsUpdated(SettingsUpdatedEvent evt)
        {
            if (evt.DesktopSettings == null) return;
            Configure(
                evt.DesktopSettings.pomodoroWorkMinutes,
                evt.DesktopSettings.pomodoroShortBreakMinutes,
                evt.DesktopSettings.pomodoroLongBreakMinutes,
                evt.DesktopSettings.pomodoroCyclesBeforeLongBreak > 0
                    ? evt.DesktopSettings.pomodoroCyclesBeforeLongBreak
                    : _cyclesBeforeLongBreak);
        }
    }
}

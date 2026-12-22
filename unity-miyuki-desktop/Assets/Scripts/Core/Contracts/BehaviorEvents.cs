namespace JoyfulPascal.Desktop.Behavior
{
    /// <summary>
    /// Categories of direct user pointer interaction with the 3D avatar.
    /// </summary>
    public enum AvatarInteractionKind
    {
        Headpat = 0,
        BodyTap = 1,
        Dragged = 2,
        CheekPoke = 3,
        NoseBoop = 4,
        HandHighFive = 5,
        HairBrush = 6,
        ToyCatch = 7,
        PropHandOff = 8,
        RoomObjectClick = 9,
        RoomAnchorWalk = 10
    }

    /// <summary>
    /// Phases of the Pomodoro focus timer state machine.
    /// </summary>
    public enum PomodoroPhase
    {
        Idle = 0,
        FocusWork = 1,
        ShortBreak = 2,
        LongBreak = 3
    }

    /// <summary>
    /// Published when a behavior subsystem or chat reply asks the avatar/voice manager to speak.
    /// </summary>
    public readonly struct CompanionSpeechRequestedEvent
    {
        public readonly string Text;
        public readonly string Emotion;
        public readonly string Gesture;
        public readonly bool SpeakVoice;
        public readonly bool IsAmbient;
        public readonly string SpokenJapaneseText;
        public readonly string CuratedLineId;

        public CompanionSpeechRequestedEvent(
            string text,
            string emotion = "neutral",
            string gesture = "Idle",
            bool speakVoice = true,
            bool isAmbient = false,
            string spokenJapaneseText = null,
            string curatedLineId = null)
        {
            Text = text ?? string.Empty;
            Emotion = string.IsNullOrWhiteSpace(emotion) ? "neutral" : emotion;
            Gesture = string.IsNullOrWhiteSpace(gesture) ? "Idle" : gesture;
            SpeakVoice = speakVoice;
            IsAmbient = isAmbient;
            SpokenJapaneseText = spokenJapaneseText ?? string.Empty;
            CuratedLineId = curatedLineId ?? string.Empty;
        }
    }

    /// <summary>
    /// Published when the user pats, taps, or finishes dragging the avatar window.
    /// </summary>
    public readonly struct AvatarInteractionEvent
    {
        public readonly AvatarInteractionKind InteractionKind;

        public AvatarInteractionEvent(AvatarInteractionKind interactionKind)
        {
            InteractionKind = interactionKind;
        }
    }

    /// <summary>
    /// Published whenever the Pomodoro phase, pause state, or completed cycle count changes.
    /// </summary>
    public readonly struct PomodoroPhaseChangedEvent
    {
        public readonly PomodoroPhase Phase;
        public readonly float RemainingSeconds;
        public readonly int CompletedFocusCycles;
        public readonly bool IsPaused;

        public PomodoroPhaseChangedEvent(
            PomodoroPhase phase,
            float remainingSeconds,
            int completedFocusCycles,
            bool isPaused = false)
        {
            Phase = phase;
            RemainingSeconds = remainingSeconds;
            CompletedFocusCycles = completedFocusCycles;
            IsPaused = isPaused;
        }
    }

    /// <summary>
    /// Published when a local timed or recurring reminder fires.
    /// </summary>
    public readonly struct ReminderTriggeredEvent
    {
        public readonly string ReminderId;
        public readonly string Title;
        public readonly bool IsRecurring;

        public ReminderTriggeredEvent(string reminderId, string title, bool isRecurring)
        {
            ReminderId = reminderId ?? string.Empty;
            Title = title ?? string.Empty;
            IsRecurring = isRecurring;
        }
    }

    /// <summary>
    /// Published when Pomodoro durations or cycle configuration are updated.
    /// </summary>
    public readonly struct PomodoroSettingsUpdatedEvent
    {
        public readonly int WorkMinutes;
        public readonly int ShortBreakMinutes;
        public readonly int LongBreakMinutes;
        public readonly int CyclesBeforeLongBreak;

        public PomodoroSettingsUpdatedEvent(
            int workMinutes,
            int shortBreakMinutes,
            int longBreakMinutes,
            int cyclesBeforeLongBreak)
        {
            WorkMinutes = workMinutes;
            ShortBreakMinutes = shortBreakMinutes;
            LongBreakMinutes = longBreakMinutes;
            CyclesBeforeLongBreak = cyclesBeforeLongBreak;
        }
    }
}

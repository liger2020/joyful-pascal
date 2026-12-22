using System;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;

namespace JoyfulPascal.Desktop.Behavior
{
    /// <summary>
    /// Drives natural randomized eye blinking (automatically suppressed on happy/relaxed
    /// smile expressions) and gentle idle ambient thoughts/gestures when the user is idle.
    /// </summary>
    public sealed class IdleAutonomyController : ICompanionModule
    {
        public const float MinBlinkIntervalSeconds = 2.4f;
        public const float MaxBlinkIntervalSeconds = 5.8f;
        public const float BlinkDurationSeconds = 0.14f;
        public const float DoubleBlinkGapSeconds = 0.085f;
        public const double DoubleBlinkProbability = 0.18;
        public const float DefaultMinThoughtIntervalSeconds = 240f; // 4 min
        public const float DefaultMaxThoughtIntervalSeconds = 480f; // 8 min
        public const float DefaultQuietStretchIntervalSeconds = 2700f; // 45 min

        private static readonly (string LineId, string Text, string JapaneseText, string Emotion, string Gesture)[] AmbientNudges =
        {
            ("idle_nudge_0", "How is everything going so far? Remember to keep your shoulders relaxed.", "進み具合はいかがですか？肩の力を抜いてくださいね。", "relaxed", "Nod"),
            ("idle_nudge_1", "Take a deep breath when you need a moment—I'm right here beside you.", "一息つきたい時は深呼吸してくださいね。ずっとお側にいますわ。", "happy", "Wave"),
            ("idle_nudge_2", "I was just reviewing our notes quietly. Let me know if you'd like to chat!", "メモを静かに確認しておりました。お話ししたい時はいつでもどうぞ。", "neutral", "Think"),
            ("idle_nudge_3", "Don't forget to rest your eyes for a few seconds every now and then.", "時々数秒だけでも目を休めるのを忘れないでくださいね。", "happy", "Nod")
        };

        private static readonly (string LineId, string Text, string JapaneseText)[] AsmrWhisperNudges =
        {
            ("asmr_whisper_breath", "Close your eyes for a little while... just listen to the soft rain outside and let your shoulders drop.", "少しだけ目を閉じて……窓の外の雨音を聞きながら、肩の力を抜いてくださいませ。"),
            ("asmr_whisper_presence", "Shh... no need to hurry. I'll stay right beside you until you feel completely calm.", "しーっ……急がなくて大丈夫ですわ。心が落ち着くまで、私がずっとお側におりますから。")
        };

        private static readonly (string LineId, string Text, string JapaneseText, string Emotion, string Gesture, string Activity)[] MorningNudges =
        {
            ("routine_morning_stretch", "Good morning! Let's take a bright stretch together before we begin.", "おはようございます！始める前に気持ちよく背伸びいたしましょう。", "happy", "Seated_Overhead_Stretch_Yawn", "BreakStretch"),
            ("routine_morning_tea", "Good morning! I brewed a warm cup of morning tea—shall we ease into the day?", "おはようございます！温かい朝のお茶を淹れましたわ。穏やかに一日を始めましょう。", "happy", "Seated_Sip_Tea", "SipTea")
        };

        private static readonly (string LineId, string Text, string JapaneseText, string Emotion, string Gesture, string Activity)[] DaytimeFocusNudges =
        {
            ("routine_daytime_focus", "Our focus pace is looking steady. Let me know whenever you'd like to start a Pomodoro session!", "集中ペースが安定していますね。ポモドーロを始める時はいつでもお声がけください。", "neutral", "Nod", "WorkingFocus"),
            ("routine_daytime_posture", "Staying sharp at the desk! Remember to uncross your shoulders and take a sip of water.", "机に向かって頑張っていらっしゃいますね！肩の力を抜いて水分補給も忘れずに。", "happy", "Nod", "SeatedIdle")
        };

        private static readonly (string LineId, string Text, string JapaneseText, string Emotion, string Gesture, string Activity)[] EveningChillNudges =
        {
            ("routine_evening_chill", "The evening sky looks so cozy... let's unwind a little and enjoy the quiet glow.", "夕暮れの空が心地よいですね……少し肩の力を抜いて、穏やかな時間を過ごしましょう。", "relaxed", "Seated_Idle_Breathe", "SeatedIdle"),
            ("routine_evening_glance", "You worked hard today. Want to listen to soft lo-fi or talk about how your day went?", "今日もお疲れ様でしたわ。柔らかな音楽を聴きながら、今日のお話を聞かせてくださいますか？", "happy", "Seated_Chat_Listen", "SeatedIdle")
        };

        private static readonly (string LineId, string Text, string JapaneseText) LateNightAsmrInvitation =
            ("routine_latenight_asmr", "It's getting late and my eyelids are feeling heavy... shall we rest our heads quietly at the desk together?", "夜も更けて、少し眠くなってきましたわ……机の上で静かに寄り添って休みましょうか？");

        private readonly Func<string> _emotionReader;
        private readonly Action<float> _blinkWriter;
        private readonly Func<bool> _speakingReader;
        private readonly System.Random _rng;

        private CompanionEventBus _eventBus;
        private ISystemClock _clock;
        private MiyukiUnityBridge _bridge;
        private CompanionBondAndRoutineService _bondService;
        private bool _initialized;

        private bool _autonomyEnabled = true;
        private float _minThoughtIntervalSeconds = DefaultMinThoughtIntervalSeconds;
        private float _maxThoughtIntervalSeconds = DefaultMaxThoughtIntervalSeconds;

        private float _lastClockRealtime;
        private float _blinkCountdown;
        private bool _isBlinking;
        private bool _isDoubleBlinkPending;
        private float _doubleBlinkGapRemaining;
        private float _blinkElapsed;
        private float _currentBlinkWeight;

        private float _thoughtCountdown;
        private int _nudgeIndex;
        private bool _isUserTyping;
        private bool _isFocusWorkActive;
        private bool _isFocusPaused;
        private bool _isDndSuppressed;
        private bool _quietCompanionReactionsEnabled;
        private float _quietStretchIntervalSeconds = DefaultQuietStretchIntervalSeconds;
        private float _uninterruptedFocusSeconds;

        public string ModuleId => nameof(IdleAutonomyController);
        public bool IsAutonomyEnabled => _autonomyEnabled;
        public bool IsUserTyping => _isUserTyping;
        public bool IsBlinking => _isBlinking;
        public float CurrentBlinkWeight => _currentBlinkWeight;
        public float MinThoughtIntervalSeconds => _minThoughtIntervalSeconds;
        public float MaxThoughtIntervalSeconds => _maxThoughtIntervalSeconds;
        public bool QuietCompanionReactionsEnabled => _quietCompanionReactionsEnabled;
        public float QuietStretchIntervalSeconds => _quietStretchIntervalSeconds;
        public float UninterruptedFocusSeconds => _uninterruptedFocusSeconds;
        public CircadianRoutineSlot ActiveRoutineSlot => _bondService != null
            ? _bondService.CurrentRoutineSlot
            : CircadianRoutineSchedule.ResolveSlot(_clock != null ? _clock.LocalNow : DateTime.Now);

        public void BindBondAndRoutineService(CompanionBondAndRoutineService bondService)
        {
            _bondService = bondService;
        }

        public IdleAutonomyController(
            Func<string> emotionReader = null,
            Action<float> blinkWriter = null,
            Func<bool> speakingReader = null,
            int? randomSeed = null)
        {
            _emotionReader = emotionReader;
            _blinkWriter = blinkWriter;
            _speakingReader = speakingReader;
            _rng = randomSeed.HasValue ? new System.Random(randomSeed.Value) : new System.Random();
        }

        public void Initialize(CompanionContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));

            _eventBus = context.EventBus;
            _clock = context.Clock;
            _bridge = context.Bridge;
            if (_bondService == null)
            {
                context.TryGetService(out _bondService);
            }
            _lastClockRealtime = _clock.RealtimeSinceStartup;

            ScheduleNextBlink();
            ScheduleNextThought();

            _eventBus.Subscribe<FullscreenDndChangedEvent>(HandleFullscreenDndChanged);
            _eventBus.Subscribe<PomodoroPhaseChangedEvent>(HandlePomodoroPhaseChanged);
            _eventBus.Subscribe<SettingsUpdatedEvent>(HandleSettingsUpdated);
            _eventBus.Subscribe<AvatarInteractionEvent>(HandleAvatarInteraction);
            _initialized = true;
        }

        public void Tick(float deltaTime)
        {
            if (!_initialized) return;

            float dt = ComputeStepDelta(deltaTime);
            UpdateBlink(dt);
            UpdateAmbientThoughts(dt);
            UpdateQuietCompanionReactions(dt);
        }

        public void Shutdown()
        {
            if (!_initialized) return;
            _initialized = false;

            if (_eventBus != null)
            {
                _eventBus.Unsubscribe<FullscreenDndChangedEvent>(HandleFullscreenDndChanged);
                _eventBus.Unsubscribe<PomodoroPhaseChangedEvent>(HandlePomodoroPhaseChanged);
                _eventBus.Unsubscribe<SettingsUpdatedEvent>(HandleSettingsUpdated);
                _eventBus.Unsubscribe<AvatarInteractionEvent>(HandleAvatarInteraction);
            }

            ApplyBlinkWeight(0f);
            _isBlinking = false;
        }

        /// <summary>
        /// Sets whether the user is currently typing in chat or another input field so ambient nudges pause.
        /// </summary>
        public void SetUserTyping(bool isTyping)
        {
            if (_isUserTyping == isTyping) return;
            _isUserTyping = isTyping;
            if (!isTyping)
            {
                ScheduleNextThought();
            }
        }

        /// <summary>
        /// Updates ambient thought enablement and interval bounds in seconds.
        /// </summary>
        public void Configure(bool enabled, float minIntervalSeconds, float maxIntervalSeconds)
        {
            _autonomyEnabled = enabled;
            float safeMin = Mathf.Max(1f, float.IsNaN(minIntervalSeconds) ? DefaultMinThoughtIntervalSeconds : minIntervalSeconds);
            float safeMax = Mathf.Max(safeMin, float.IsNaN(maxIntervalSeconds) ? safeMin : maxIntervalSeconds);
            _minThoughtIntervalSeconds = safeMin;
            _maxThoughtIntervalSeconds = safeMax;
            ScheduleNextThought();
        }

        public void ConfigureFromSettings(DesktopSettingsDto settings)
        {
            if (settings == null) return;

            _quietCompanionReactionsEnabled = settings.quietCompanionReactionsEnabled;
            if (!_quietCompanionReactionsEnabled)
            {
                _uninterruptedFocusSeconds = 0f;
            }

            if (settings.idleThoughtIntervalMinutes <= 0)
            {
                Configure(settings.idleAutonomyEnabled, DefaultMinThoughtIntervalSeconds, DefaultMaxThoughtIntervalSeconds);
                return;
            }

            float targetSec = Math.Clamp(settings.idleThoughtIntervalMinutes, 1, 240) * 60f;
            Configure(settings.idleAutonomyEnabled, targetSec * 0.75f, targetSec);
        }

        public void ConfigureQuietReactions(bool enabled, float stretchIntervalSeconds = DefaultQuietStretchIntervalSeconds)
        {
            _quietCompanionReactionsEnabled = enabled;
            _quietStretchIntervalSeconds = Mathf.Max(1f, float.IsNaN(stretchIntervalSeconds) ? DefaultQuietStretchIntervalSeconds : stretchIntervalSeconds);
            if (!enabled)
            {
                _uninterruptedFocusSeconds = 0f;
            }
        }

        private float ComputeStepDelta(float deltaTime)
        {
            float now = _clock != null ? _clock.RealtimeSinceStartup : 0f;
            float clockDt = now - _lastClockRealtime;
            _lastClockRealtime = now;

            if (clockDt > 0f) return clockDt;
            return deltaTime > 0f ? deltaTime : 0f;
        }

        private void UpdateBlink(float dt)
        {
            string emotion = GetActiveEmotion();
            if (IsBlinkSuppressedEmotion(emotion))
            {
                if (_isBlinking || _currentBlinkWeight > 0f)
                {
                    _isBlinking = false;
                    _blinkElapsed = 0f;
                    ApplyBlinkWeight(0f);
                }
                return;
            }

            if (_isBlinking || _isDoubleBlinkPending)
            {
                if (_isDoubleBlinkPending)
                {
                    _doubleBlinkGapRemaining -= dt;
                    if (_doubleBlinkGapRemaining > 0f)
                    {
                        ApplyBlinkWeight(0f);
                        return;
                    }
                    _isDoubleBlinkPending = false;
                    _isBlinking = true;
                    _blinkElapsed = 0f;
                    ApplyBlinkWeight(0.05f);
                    return;
                }

                float blinkDur = GetEffectiveBlinkDurationSeconds();
                _blinkElapsed += dt;
                if (_blinkElapsed >= blinkDur)
                {
                    _isBlinking = false;
                    _blinkElapsed = 0f;
                    ApplyBlinkWeight(0f);
                    if (_doubleBlinkGapRemaining == 0f && _rng.NextDouble() < DoubleBlinkProbability)
                    {
                        _isDoubleBlinkPending = true;
                        _doubleBlinkGapRemaining = DoubleBlinkGapSeconds;
                    }
                    else
                    {
                        _doubleBlinkGapRemaining = 0f;
                        ScheduleNextBlink();
                    }
                    return;
                }

                float t = Mathf.Clamp01(_blinkElapsed / blinkDur);
                float weight = Mathf.Sin(t * Mathf.PI);
                ApplyBlinkWeight(weight);
                return;
            }

            _blinkCountdown -= dt;
            if (_blinkCountdown <= 0f)
            {
                _isBlinking = true;
                _isDoubleBlinkPending = false;
                _doubleBlinkGapRemaining = 0f;
                _blinkElapsed = 0f;
                ApplyBlinkWeight(0.05f);
            }
        }

        private void UpdateAmbientThoughts(float dt)
        {
            if (!_autonomyEnabled || _isDndSuppressed || _isFocusWorkActive || _isUserTyping || IsCurrentlySpeaking())
            {
                return;
            }

            _thoughtCountdown -= dt;
            if (_thoughtCountdown > 0f)
            {
                return;
            }

            ScheduleNextThought();
            EmitAmbientNudge();
        }

        private void UpdateQuietCompanionReactions(float dt)
        {
            if (!_quietCompanionReactionsEnabled || !_isFocusWorkActive || _isFocusPaused)
            {
                _uninterruptedFocusSeconds = 0f;
                return;
            }

            _uninterruptedFocusSeconds += dt;
            if (_uninterruptedFocusSeconds < _quietStretchIntervalSeconds)
            {
                return;
            }

            if (_isDndSuppressed || _isUserTyping || IsCurrentlySpeaking())
            {
                return;
            }

            if (_bridge == null || !_bridge.IsSeatedMode)
            {
                return;
            }

            if (_bridge.DanceController != null && _bridge.DanceController.IsDanceActive)
            {
                return;
            }

            if (_bridge.ActivityController != null)
            {
                MiyukiActivityState act = _bridge.ActivityController.CurrentActivity;
                if (act != MiyukiActivityState.SeatedIdle && act != MiyukiActivityState.WorkingFocus)
                {
                    return;
                }
            }

            _uninterruptedFocusSeconds = 0f;
            _bridge.SetActivity("BreakStretch", syncCamera: false);
        }

        /// <summary>
        /// Triggers the active circadian routine idle behavior immediately (used by routine transitions and tests).
        /// Preserves Option 1 Visible-Hands ASMR (HoloKeyboard hidden, resting hands on desk pillow, unobstructed subtitles)
        /// when entering LateNightSleepy ASMR.
        /// </summary>
        public bool TriggerCircadianRoutineActionNow(bool allowAsmrInvitation = true)
        {
            if (_isDndSuppressed || _isUserTyping || IsCurrentlySpeaking())
            {
                return false;
            }
            if (_bridge != null && _bridge.DanceController != null && _bridge.DanceController.IsDanceActive)
            {
                return false;
            }

            if (_bondService == null)
            {
                EmitAmbientNudge();
                return true;
            }

            _bondService.RefreshCircadianSlot(publishIfChanged: false);
            CircadianRoutineSlot slot = _bondService.CurrentRoutineSlot;
            bool canDriveSeatedActivity = _bridge != null && _bridge.IsSeatedMode && !_bridge.IsDesktopOverlayMode;

            switch (slot)
            {
                case CircadianRoutineSlot.Morning:
                {
                    var m = MorningNudges[_nudgeIndex % MorningNudges.Length];
                    _nudgeIndex++;
                    _bridge?.SetExpression(m.Emotion);
                    if (canDriveSeatedActivity)
                    {
                        _bridge.SetActivity(m.Activity, syncCamera: false);
                    }
                    else
                    {
                        _bridge?.SetGesture("Wave", 3.0f);
                    }
                    _eventBus?.Publish(new CompanionSpeechRequestedEvent(
                        m.Text, m.Emotion, m.Gesture, speakVoice: true, isAmbient: true,
                        spokenJapaneseText: m.JapaneseText, curatedLineId: m.LineId));
                    return true;
                }
                case CircadianRoutineSlot.DaytimeFocus:
                {
                    var d = DaytimeFocusNudges[_nudgeIndex % DaytimeFocusNudges.Length];
                    _nudgeIndex++;
                    _bridge?.SetExpression(d.Emotion);
                    if (canDriveSeatedActivity)
                    {
                        _bridge.SetActivity(_isFocusWorkActive ? "WorkingFocus" : d.Activity, syncCamera: false);
                    }
                    else
                    {
                        _bridge?.SetGesture(d.Gesture, 2.8f);
                    }
                    _eventBus?.Publish(new CompanionSpeechRequestedEvent(
                        d.Text, d.Emotion, d.Gesture, speakVoice: true, isAmbient: true,
                        spokenJapaneseText: d.JapaneseText, curatedLineId: d.LineId));
                    return true;
                }
                case CircadianRoutineSlot.EveningChill:
                {
                    var e = EveningChillNudges[_nudgeIndex % EveningChillNudges.Length];
                    _nudgeIndex++;
                    _bridge?.SetExpression(e.Emotion);
                    _bridge?.SetMicroExpression("softCatSmile", 0.35f);
                    if (canDriveSeatedActivity)
                    {
                        _bridge.SetActivity(e.Activity, syncCamera: false);
                    }
                    else
                    {
                        _bridge?.SetGesture("Nod", 2.8f);
                    }
                    _eventBus?.Publish(new CompanionSpeechRequestedEvent(
                        e.Text, e.Emotion, e.Gesture, speakVoice: true, isAmbient: true,
                        spokenJapaneseText: e.JapaneseText, curatedLineId: e.LineId));
                    return true;
                }
                case CircadianRoutineSlot.LateNightSleepy:
                default:
                {
                    if (allowAsmrInvitation && canDriveSeatedActivity)
                    {
                        _bridge.SetExpression("neutral");
                        _bridge.SetActivity("AsmrHeadRest", syncCamera: true);
                        _eventBus?.Publish(new CompanionSpeechRequestedEvent(
                            LateNightAsmrInvitation.Text,
                            emotion: "neutral",
                            gesture: "Desk_HeadRest_ASMR_Loop",
                            speakVoice: true,
                            isAmbient: true,
                            spokenJapaneseText: LateNightAsmrInvitation.JapaneseText,
                            curatedLineId: LateNightAsmrInvitation.LineId));
                        return true;
                    }
                    _bridge?.SetExpression("relaxed");
                    _bridge?.SetGesture("Nod", 2.8f);
                    _eventBus?.Publish(new CompanionSpeechRequestedEvent(
                        LateNightAsmrInvitation.Text,
                        emotion: "relaxed",
                        gesture: "Nod",
                        speakVoice: true,
                        isAmbient: true,
                        spokenJapaneseText: LateNightAsmrInvitation.JapaneseText,
                        curatedLineId: LateNightAsmrInvitation.LineId));
                    return true;
                }
            }
        }

        private void EmitAmbientNudge()
        {
            if (_bridge != null && string.Equals(_bridge.CurrentGesture, "Desk_HeadRest_ASMR_Loop", StringComparison.OrdinalIgnoreCase))
            {
                var whisper = AsmrWhisperNudges[_nudgeIndex % AsmrWhisperNudges.Length];
                _nudgeIndex++;
                _eventBus?.Publish(new CompanionSpeechRequestedEvent(
                    whisper.Text,
                    emotion: "neutral",
                    gesture: "Desk_HeadRest_ASMR_Loop",
                    speakVoice: true,
                    isAmbient: true,
                    spokenJapaneseText: whisper.JapaneseText,
                    curatedLineId: whisper.LineId));
                return;
            }

            if (_bondService != null)
            {
                TriggerCircadianRoutineActionNow(allowAsmrInvitation: true);
                return;
            }

            var nudge = AmbientNudges[_nudgeIndex % AmbientNudges.Length];
            _nudgeIndex++;

            _bridge?.SetExpression(nudge.Emotion);
            _bridge?.SetGesture(nudge.Gesture, 3.0f);
            _eventBus?.Publish(new CompanionSpeechRequestedEvent(
                nudge.Text,
                nudge.Emotion,
                nudge.Gesture,
                speakVoice: true,
                isAmbient: true,
                spokenJapaneseText: nudge.JapaneseText,
                curatedLineId: nudge.LineId));
        }

        private float GetEffectiveBlinkCadenceMultiplier()
        {
            if (_bondService == null) return 1.0f;
            return _bondService.ComputeCurrentVisualBias().BlinkCadenceMultiplier;
        }

        private float GetEffectiveBlinkDurationSeconds()
        {
            float cadence = GetEffectiveBlinkCadenceMultiplier();
            float drowsyRatio = Mathf.Clamp01((cadence - 1.0f) / 0.65f);
            return BlinkDurationSeconds * Mathf.Lerp(1.0f, 1.48f, drowsyRatio);
        }

        private void ScheduleNextBlink()
        {
            float cadence = Mathf.Clamp(GetEffectiveBlinkCadenceMultiplier(), 0.85f, 1.65f);
            _blinkCountdown = NextRange(MinBlinkIntervalSeconds, MaxBlinkIntervalSeconds) / cadence;
        }

        private void ScheduleNextThought()
        {
            _thoughtCountdown = NextRange(_minThoughtIntervalSeconds, _maxThoughtIntervalSeconds);
        }

        private float NextRange(float min, float max)
        {
            double t = _rng.NextDouble();
            return min + (float)((max - min) * t);
        }

        private string GetActiveEmotion()
        {
            if (_emotionReader != null) return _emotionReader();
            return _bridge != null ? _bridge.CurrentEmotion : "neutral";
        }

        private bool IsCurrentlySpeaking()
        {
            if (_speakingReader != null && _speakingReader()) return true;
            return _bridge != null && _bridge.IsSpeaking;
        }

        private void ApplyBlinkWeight(float weight)
        {
            _currentBlinkWeight = Mathf.Clamp01(weight);
            _blinkWriter?.Invoke(_currentBlinkWeight);
            _bridge?.SetBlinkWeight(_currentBlinkWeight);
        }

        private static bool IsBlinkSuppressedEmotion(string emotion)
        {
            return string.Equals(emotion, "happy", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(emotion, "relaxed", StringComparison.OrdinalIgnoreCase);
        }

        private void HandleFullscreenDndChanged(FullscreenDndChangedEvent evt)
        {
            _isDndSuppressed = evt.IsSuppressed;
        }

        private void HandlePomodoroPhaseChanged(PomodoroPhaseChangedEvent evt)
        {
            _isFocusWorkActive = evt.Phase == PomodoroPhase.FocusWork;
            _isFocusPaused = evt.IsPaused;
            if (!_isFocusWorkActive || _isFocusPaused)
            {
                _uninterruptedFocusSeconds = 0f;
            }
        }

        private void HandleSettingsUpdated(SettingsUpdatedEvent evt)
        {
            ConfigureFromSettings(evt.DesktopSettings);
        }

        private void HandleAvatarInteraction(AvatarInteractionEvent evt)
        {
            ScheduleNextThought();
            _uninterruptedFocusSeconds = 0f;
        }
    }
}

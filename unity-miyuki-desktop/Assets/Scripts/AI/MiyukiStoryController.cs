using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.AI
{
    public enum StoryTriggerKind
    {
        ManualIndicator = 0,
        FocusMilestone = 1,
        TimeOfDay = 2,
        AsmrCompanion = 3
    }

    public sealed class StoryChoiceOption
    {
        public string Label { get; }
        public int NextBeatIndex { get; } // -1 = end or handoff to live LLM chat
        public bool ContinueIntoLlmChat { get; }
        public string LlmContinuationPrompt { get; }
        public string ReactionEmotion { get; }
        public string ReactionGesture { get; }
        public string ReactionCameraAngle { get; }

        public StoryChoiceOption(
            string label,
            int nextBeatIndex,
            bool continueIntoLlmChat = false,
            string llmContinuationPrompt = null,
            string reactionEmotion = "happy",
            string reactionGesture = "Nod",
            string reactionCameraAngle = null)
        {
            Label = label ?? string.Empty;
            NextBeatIndex = nextBeatIndex;
            ContinueIntoLlmChat = continueIntoLlmChat;
            LlmContinuationPrompt = llmContinuationPrompt ?? string.Empty;
            ReactionEmotion = reactionEmotion ?? "happy";
            ReactionGesture = reactionGesture ?? "Nod";
            ReactionCameraAngle = reactionCameraAngle;
        }
    }

    public sealed class StoryBeat
    {
        public string EnglishLine { get; }
        public string JapaneseLine { get; }
        public string Emotion { get; }
        public string Gesture { get; }
        public string CameraAngle { get; }
        public string Activity { get; }
        public bool IsAsmrWhisper { get; }
        public IReadOnlyList<StoryChoiceOption> Choices { get; }

        public StoryBeat(
            string englishLine,
            string japaneseLine,
            string emotion,
            string gesture,
            string cameraAngle = null,
            string activity = null,
            bool isAsmrWhisper = false,
            IReadOnlyList<StoryChoiceOption> choices = null)
        {
            EnglishLine = englishLine ?? string.Empty;
            JapaneseLine = japaneseLine ?? string.Empty;
            Emotion = emotion ?? "neutral";
            Gesture = gesture ?? "Idle";
            CameraAngle = cameraAngle;
            Activity = activity;
            IsAsmrWhisper = isAsmrWhisper;
            Choices = choices ?? Array.Empty<StoryChoiceOption>();
        }
    }

    public sealed class StoryEpisode
    {
        public string EpisodeId { get; }
        public string Title { get; }
        public StoryTriggerKind TriggerKind { get; }
        public IReadOnlyList<StoryBeat> Beats { get; }

        public StoryEpisode(string episodeId, string title, StoryTriggerKind triggerKind, IReadOnlyList<StoryBeat> beats)
        {
            EpisodeId = episodeId ?? string.Empty;
            Title = title ?? string.Empty;
            TriggerKind = triggerKind;
            Beats = beats ?? Array.Empty<StoryBeat>();
        }
    }

    public readonly struct StoryStateChangedEvent
    {
        public readonly bool IsStoryActive;
        public readonly bool HasPendingIndicator;
        public readonly string EpisodeId;
        public readonly string EpisodeTitle;
        public readonly int BeatIndex;
        public readonly StoryBeat CurrentBeat;

        public StoryStateChangedEvent(
            bool isStoryActive,
            bool hasPendingIndicator,
            string episodeId,
            string episodeTitle,
            int beatIndex,
            StoryBeat currentBeat)
        {
            IsStoryActive = isStoryActive;
            HasPendingIndicator = hasPendingIndicator;
            EpisodeId = episodeId ?? string.Empty;
            EpisodeTitle = episodeTitle ?? string.Empty;
            BeatIndex = beatIndex;
            CurrentBeat = currentBeat;
        }
    }

    public readonly struct StoryChatContinuationRequestedEvent
    {
        public readonly string EpisodeId;
        public readonly string ChoiceLabel;
        public readonly string PromptText;

        public StoryChatContinuationRequestedEvent(string episodeId, string choiceLabel, string promptText)
        {
            EpisodeId = episodeId ?? string.Empty;
            ChoiceLabel = choiceLabel ?? string.Empty;
            PromptText = promptText ?? string.Empty;
        }
    }

    /// <summary>
    /// Phase 6 Hybrid Story Engine: curated offline-ready bilingual EN/JP companion & ASMR mini-stories
    /// triggered by focus milestones, time-of-day, or clicking the floating speech indicator,
    /// with 2-3 clickable reply choice pills and seamless continuation into live LocalLlmClient chat.
    /// </summary>
    public sealed class MiyukiStoryController : ICompanionModule
    {
        private readonly List<StoryEpisode> _episodes = new List<StoryEpisode>();
        private readonly Dictionary<string, StoryEpisode> _episodeById = new Dictionary<string, StoryEpisode>(StringComparer.OrdinalIgnoreCase);

        private CompanionContext _context;
        private CompanionEventBus _eventBus;
        private ISystemClock _clock;
        private MiyukiUnityBridge _bridge;
        private DesktopVoiceManager _voiceManager;
        private ICompanionStorage _storage;

        private StoryEpisode _activeEpisode;
        private int _currentBeatIndex = -1;
        private string _pendingEpisodeId = "cozy_study_check_in";
        private bool _hasPendingIndicator = true;
        private int _lastMilestoneCycle;
        private int _manualCycleCursor;
        private bool _initialized;

        public string ModuleId => nameof(MiyukiStoryController);
        public IReadOnlyList<StoryEpisode> Episodes => _episodes;
        public StoryEpisode ActiveEpisode => _activeEpisode;
        public int CurrentBeatIndex => _currentBeatIndex;
        public StoryBeat CurrentBeat => (_activeEpisode != null && _currentBeatIndex >= 0 && _currentBeatIndex < _activeEpisode.Beats.Count)
            ? _activeEpisode.Beats[_currentBeatIndex]
            : null;
        public bool IsStoryActive => _activeEpisode != null && CurrentBeat != null;
        public bool HasPendingIndicator => _hasPendingIndicator;
        public string PendingEpisodeId => _pendingEpisodeId;

        public MiyukiStoryController()
        {
            BuildCuratedEpisodes();
        }

        public void Initialize(CompanionContext context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
            _eventBus = context.EventBus;
            _clock = context.Clock;
            _bridge = context.Bridge;
            context.TryGetService(out _voiceManager);
            context.TryGetService(out _storage);

            _pendingEpisodeId = ResolveTimeOfDayEpisodeId(_clock != null ? _clock.LocalNow : DateTime.Now);
            _hasPendingIndicator = true;

            _eventBus?.Subscribe<PomodoroPhaseChangedEvent>(HandlePomodoroPhaseChanged);
            _initialized = true;
            PublishStoryState();
        }

        public void Tick(float deltaTime)
        {
            // Story beats progress on explicit user choice clicks or milestone/time triggers.
        }

        public void Shutdown()
        {
            if (!_initialized) return;
            _initialized = false;
            _eventBus?.Unsubscribe<PomodoroPhaseChangedEvent>(HandlePomodoroPhaseChanged);
            _activeEpisode = null;
            _currentBeatIndex = -1;
        }

        public string ResolveTimeOfDayEpisodeId(DateTime localNow)
        {
            int hour = localNow.Hour;
            if (hour >= 5 && hour < 11) return "morning_desk_greeting";
            if (hour >= 17 && hour < 20) return "sunset_window_reflection";
            if (hour >= 20 || hour < 5) return "late_night_asmr_rest";
            return "cozy_study_check_in";
        }

        public bool TriggerFloatingIndicatorStory()
        {
            string targetId = !string.IsNullOrEmpty(_pendingEpisodeId)
                ? _pendingEpisodeId
                : _episodes[_manualCycleCursor % _episodes.Count].EpisodeId;
            _manualCycleCursor++;
            return StartEpisode(targetId);
        }

        public bool StartEpisode(string episodeId)
        {
            if (string.IsNullOrWhiteSpace(episodeId) ||
                !_episodeById.TryGetValue(episodeId.Trim(), out StoryEpisode episode) ||
                episode.Beats.Count == 0)
            {
                return false;
            }

            _activeEpisode = episode;
            _currentBeatIndex = 0;
            _hasPendingIndicator = false;
            ApplyBeatPresentation(episode.Beats[0]);
            PublishStoryState();
            return true;
        }

        public bool SelectChoice(int choiceIndex)
        {
            StoryBeat beat = CurrentBeat;
            if (_activeEpisode == null || beat == null) return false;
            if (choiceIndex < 0 || choiceIndex >= beat.Choices.Count) return false;

            StoryChoiceOption choice = beat.Choices[choiceIndex];

            bool wasAsmrWhisper = beat.IsAsmrWhisper ||
                                  string.Equals(beat.Activity, "AsmrHeadRest", StringComparison.OrdinalIgnoreCase);
            bool stayingInAsmr = string.Equals(choice.ReactionGesture, "Desk_HeadRest_ASMR_Loop", StringComparison.OrdinalIgnoreCase);
            if (wasAsmrWhisper && !stayingInAsmr && (choice.NextBeatIndex < 0 || choice.ContinueIntoLlmChat))
            {
                _bridge?.SetActivity(
                    choice.ContinueIntoLlmChat ? "ChatListening" : "SeatedIdle",
                    syncCamera: string.IsNullOrWhiteSpace(choice.ReactionCameraAngle));
            }

            if (!string.IsNullOrWhiteSpace(choice.ReactionCameraAngle))
            {
                _bridge?.SetCameraPreset(choice.ReactionCameraAngle);
            }
            if (!string.IsNullOrWhiteSpace(choice.ReactionEmotion))
            {
                _bridge?.TransitionExpression(choice.ReactionEmotion, 0.16f);
            }
            if (!string.IsNullOrWhiteSpace(choice.ReactionGesture))
            {
                _bridge?.SetGesture(choice.ReactionGesture, 2.5f);
            }

            if (choice.ContinueIntoLlmChat)
            {
                string epId = _activeEpisode.EpisodeId;
                string enrichedPrompt = BuildEnrichedContinuationPrompt(epId, beat, choice);
                DismissStory();
                _eventBus?.Publish(new StoryChatContinuationRequestedEvent(epId, choice.Label, enrichedPrompt));
                return true;
            }

            if (choice.NextBeatIndex >= 0 && choice.NextBeatIndex < _activeEpisode.Beats.Count)
            {
                _currentBeatIndex = choice.NextBeatIndex;
                ApplyBeatPresentation(_activeEpisode.Beats[_currentBeatIndex]);
                PublishStoryState();
                return true;
            }

            DismissStory();
            return true;
        }

        public void DismissStory()
        {
            _activeEpisode = null;
            _currentBeatIndex = -1;
            _pendingEpisodeId = ResolveTimeOfDayEpisodeId(_clock != null ? _clock.LocalNow : DateTime.Now);
            _hasPendingIndicator = true;
            PublishStoryState();
        }

        public void QueuePendingEpisode(string episodeId)
        {
            if (string.IsNullOrWhiteSpace(episodeId) || !_episodeById.ContainsKey(episodeId.Trim())) return;
            _pendingEpisodeId = episodeId.Trim();
            _hasPendingIndicator = true;
            PublishStoryState();
        }

        public string BuildEnrichedContinuationPrompt(string episodeId, StoryBeat beat, StoryChoiceOption choice)
        {
            string basePrompt = !string.IsNullOrWhiteSpace(choice?.LlmContinuationPrompt)
                ? choice.LlmContinuationPrompt.Trim()
                : (choice?.Label ?? string.Empty).Trim();

            var contextParts = new List<string>(5);
            if (!string.IsNullOrWhiteSpace(episodeId))
            {
                contextParts.Add($"Episode={episodeId.Trim()}");
            }

            DesktopSettingsDto desktop = _storage?.LoadDesktopSettings();
            CompanionSettingsDto companion = _storage?.LoadCompanionSettings();

            string todayIso = (_clock != null ? _clock.LocalNow : DateTime.Now).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (desktop != null)
            {
                int todayMinutes = string.Equals(desktop.lastFocusDateIso, todayIso, StringComparison.Ordinal)
                    ? Math.Max(0, desktop.todayFocusMinutes)
                    : 0;
                int totalSessions = Math.Max(0, desktop.totalFocusSessions);
                contextParts.Add($"TodayFocus={todayMinutes}m");
                contextParts.Add($"TotalFocusSessions={totalSessions}");
            }

            string workPeriod = _bridge?.EnvironmentDirector != null
                ? MiyukiEnvironmentDirector.ToWorkPeriodName(_bridge.EnvironmentDirector.ResolvedWorkPeriod)
                : (!string.IsNullOrWhiteSpace(_bridge?.CurrentWorkPeriod)
                    ? _bridge.CurrentWorkPeriod
                    : companion?.workPeriod);
            if (!string.IsNullOrWhiteSpace(workPeriod))
            {
                contextParts.Add($"WorkPeriod={workPeriod}");
            }

            string weatherPreset = _bridge?.EnvironmentDirector != null
                ? _bridge.EnvironmentDirector.CurrentWeatherPresetName
                : (!string.IsNullOrWhiteSpace(_bridge?.CurrentWeatherPreset)
                    ? _bridge.CurrentWeatherPreset
                    : companion?.weatherPreset);
            if (!string.IsNullOrWhiteSpace(weatherPreset))
            {
                contextParts.Add($"Weather={weatherPreset}");
            }

            IReadOnlyList<string> memories = _storage?.LoadPinnedMemories();
            if (memories != null && memories.Count > 0)
            {
                var memList = new List<string>(5);
                for (int i = 0; i < memories.Count && memList.Count < 5; i++)
                {
                    if (!string.IsNullOrWhiteSpace(memories[i]))
                    {
                        memList.Add(memories[i].Trim());
                    }
                }

                if (memList.Count > 0)
                {
                    contextParts.Add($"PinnedMemories=[{string.Join(" | ", memList)}]");
                }
            }

            if (contextParts.Count == 0)
            {
                return basePrompt;
            }

            var sb = new StringBuilder(basePrompt.Length + 180);
            sb.Append(basePrompt);
            if (sb.Length > 0) sb.Append("\n");
            sb.Append("[Story Context: ").Append(string.Join("; ", contextParts)).Append("]");
            return sb.ToString();
        }

        private void HandlePomodoroPhaseChanged(PomodoroPhaseChangedEvent evt)
        {
            if ((evt.Phase == PomodoroPhase.ShortBreak || evt.Phase == PomodoroPhase.LongBreak) &&
                evt.CompletedFocusCycles > _lastMilestoneCycle)
            {
                _lastMilestoneCycle = evt.CompletedFocusCycles;
                QueuePendingEpisode("first_focus_milestone");
            }
        }

        private void ApplyBeatPresentation(StoryBeat beat)
        {
            if (beat == null) return;

            if (!string.IsNullOrWhiteSpace(beat.Activity))
            {
                _bridge?.SetActivity(beat.Activity, syncCamera: false);
            }
            if (!string.IsNullOrWhiteSpace(beat.CameraAngle))
            {
                _bridge?.SetCameraPreset(beat.CameraAngle);
            }
            if (_voiceManager != null)
            {
                bool asmr = beat.IsAsmrWhisper ||
                            string.Equals(beat.CameraAngle, "Desk Head-Rest ASMR Close-Up", StringComparison.OrdinalIgnoreCase);
                _voiceManager.SetSpatialAsmrMode(asmr);
            }

            _bridge?.TransitionExpression(beat.Emotion, 0.18f);
            if (!string.IsNullOrWhiteSpace(beat.Gesture))
            {
                _bridge?.SetGesture(beat.Gesture, 0f);
            }

            _eventBus?.Publish(new CompanionSpeechRequestedEvent(
                beat.EnglishLine,
                beat.Emotion,
                beat.Gesture,
                speakVoice: true,
                isAmbient: false,
                spokenJapaneseText: beat.JapaneseLine));
        }

        private void PublishStoryState()
        {
            _eventBus?.Publish(new StoryStateChangedEvent(
                IsStoryActive,
                _hasPendingIndicator,
                _activeEpisode != null ? _activeEpisode.EpisodeId : string.Empty,
                _activeEpisode != null ? _activeEpisode.Title : string.Empty,
                _currentBeatIndex,
                CurrentBeat));
        }

        private void BuildCuratedEpisodes()
        {
            _episodes.Clear();
            _episodeById.Clear();

            AddEpisode(new StoryEpisode(
                "first_focus_milestone",
                "Warm Tea After Focus",
                StoryTriggerKind.FocusMilestone,
                new[]
                {
                    new StoryBeat(
                        "You stayed so focused through that whole session! I brewed fresh sencha—would you like to rest your eyes for a moment?",
                        "とても集中して頑張りましたね。温かい煎茶を淹れましたので、少し目を休めませんか？",
                        "happy",
                        "Seated_Sip_Tea",
                        cameraAngle: "Front Seated",
                        activity: "SipTea",
                        choices: new[]
                        {
                            new StoryChoiceOption("Sip tea quietly together", 1, reactionEmotion: "relaxed", reactionGesture: "Seated_Sip_Tea"),
                            new StoryChoiceOption("Let's do a quick ASMR rest", 2, reactionEmotion: "neutral", reactionGesture: "Desk_HeadRest_ASMR_Loop", reactionCameraAngle: "Desk Head-Rest ASMR Close-Up"),
                            new StoryChoiceOption("Tell Miyuki what I'm working on", -1, continueIntoLlmChat: true, llmContinuationPrompt: "I just finished a focus session! Let's talk briefly about what I worked on.", reactionEmotion: "happy", reactionGesture: "Nod")
                        }),
                    new StoryBeat(
                        "The steam feels so peaceful against the quiet room. Take your time—there is no rush when we pace our work gently.",
                        "湯気を見ていると心が落ち着きますね。焦らず、あなたのペースで進めていきましょう。",
                        "relaxed",
                        "Seated_Idle_Breathe",
                        cameraAngle: "Front Seated",
                        activity: "SeatedIdle",
                        choices: new[]
                        {
                            new StoryChoiceOption("Continue chatting with Miyuki", -1, continueIntoLlmChat: true, llmContinuationPrompt: "That tea break was lovely. Let's chat for a minute before my next focus block!", reactionEmotion: "happy", reactionGesture: "Wave"),
                            new StoryChoiceOption("Back to desk", -1, reactionEmotion: "happy", reactionGesture: "Nod")
                        }),
                    new StoryBeat(
                        "Mmm... resting my cheek on my arms like this lets me hear how calm the evening is. Put on headphones if you want to stay close while you breathe.",
                        "ん……こうして机に頬を預けると、夜の静けさがよく聞こえますね。よろしければヘッドホンをつけて、少しだけ一緒にお休みしましょう。",
                        "neutral",
                        "Desk_HeadRest_ASMR_Loop",
                        cameraAngle: "Desk Head-Rest ASMR Close-Up",
                        activity: "AsmrHeadRest",
                        isAsmrWhisper: true,
                        choices: new[]
                        {
                            new StoryChoiceOption("Stay in ASMR close-up", -1, reactionEmotion: "neutral", reactionGesture: "Desk_HeadRest_ASMR_Loop", reactionCameraAngle: "Desk Head-Rest ASMR Close-Up"),
                            new StoryChoiceOption("Whisper back in live chat", -1, continueIntoLlmChat: true, llmContinuationPrompt: "Miyuki, your quiet ASMR rest is so soothing. Can you share a gentle thought with me?", reactionEmotion: "relaxed", reactionGesture: "Seated_Chat_Listen")
                        })
                }));

            AddEpisode(new StoryEpisode(
                "morning_desk_greeting",
                "Crisp Morning Check-In",
                StoryTriggerKind.TimeOfDay,
                new[]
                {
                    new StoryBeat(
                        "Good morning! The morning light through the academy window is crystal clear today. Shall we set one clear goal before we begin?",
                        "おはようございます。窓からの朝日がとても清々しいですね。始める前に、今日の目標をひとつ決めましょうか？",
                        "happy",
                        "Wave",
                        cameraAngle: "Front Seated",
                        activity: "SeatedIdle",
                        choices: new[]
                        {
                            new StoryChoiceOption("Plan today's focus with Miyuki", -1, continueIntoLlmChat: true, llmContinuationPrompt: "Good morning Miyuki! Help me organize my top goal for this morning's work session.", reactionEmotion: "happy", reactionGesture: "Nod"),
                            new StoryChoiceOption("Start working right beside me", 1, reactionEmotion: "happy", reactionGesture: "Seated_Typing_CAD", reactionCameraAngle: "3/4 Side Work")
                        }),
                    new StoryBeat(
                        "Understood! I will keep my terminal open and work quietly beside you. Tap me anytime if you want tea or a break.",
                        "承知いたしました。私もお隣で静かに作業を進めておりますね。お茶や休憩が必要な時はいつでもお声がけください。",
                        "happy",
                        "Seated_Typing_CAD",
                        cameraAngle: "3/4 Side Work",
                        activity: "WorkingFocus",
                        choices: new[]
                        {
                            new StoryChoiceOption("Sounds good!", -1, reactionEmotion: "happy", reactionGesture: "Nod")
                        })
                }));

            AddEpisode(new StoryEpisode(
                "sunset_window_reflection",
                "Golden Hour by the Window",
                StoryTriggerKind.TimeOfDay,
                new[]
                {
                    new StoryBeat(
                        "Look outside—the sky is turning amber and violet. It's my favorite hour to pause and stretch our shoulders together.",
                        "外をご覧ください。空が茜色から菫色に染まってきましたよ。少し背伸びをして肩をほぐすのにぴったりの時間ですね。",
                        "relaxed",
                        "Seated_Overhead_Stretch_Yawn",
                        cameraAngle: "Front Seated",
                        activity: "BreakStretch",
                        choices: new[]
                        {
                            new StoryChoiceOption("Stretch & unwind with Miyuki", 1, reactionEmotion: "happy", reactionGesture: "Seated_Sip_Tea"),
                            new StoryChoiceOption("Talk about how today went", -1, continueIntoLlmChat: true, llmContinuationPrompt: "The sunset looks so peaceful. Let's reflect on how my day is going so far!", reactionEmotion: "relaxed", reactionGesture: "Seated_Chat_Listen")
                        }),
                    new StoryBeat(
                        "There—doesn't that feel lighter? Whenever you're ready, we can light the desk lamp and coast gently into the evening.",
                        "ふぅ、少し軽くなりましたか？準備ができたらデスクランプを灯して、夜の時間を穏やかに過ごしましょう。",
                        "happy",
                        "Seated_Idle_Breathe",
                        cameraAngle: "Front Seated",
                        activity: "SeatedIdle",
                        choices: new[]
                        {
                            new StoryChoiceOption("Thank you, Miyuki", -1, reactionEmotion: "happy", reactionGesture: "Bow")
                        })
                }));

            AddEpisode(new StoryEpisode(
                "late_night_asmr_rest",
                "Quiet Desk Whisper (ASMR)",
                StoryTriggerKind.AsmrCompanion,
                new[]
                {
                    new StoryBeat(
                        "It's getting late... let me lean right here on the desk beside you. Put on your headphones and take three slow, unhurried breaths.",
                        "夜も更けてきましたね……お隣の机に少し寄りかかりますわ。ヘッドホンをつけて、ゆっくり三回だけ深呼吸いたしましょう。",
                        "neutral",
                        "Desk_HeadRest_ASMR_Loop",
                        cameraAngle: "Desk Head-Rest ASMR Close-Up",
                        activity: "AsmrHeadRest",
                        isAsmrWhisper: true,
                        choices: new[]
                        {
                            new StoryChoiceOption("Listen closely (ASMR mode)", 1, reactionEmotion: "neutral", reactionGesture: "Desk_HeadRest_ASMR_Loop", reactionCameraAngle: "Desk Head-Rest ASMR Close-Up"),
                            new StoryChoiceOption("Chat softly with Miyuki", -1, continueIntoLlmChat: true, llmContinuationPrompt: "It's late and I'm unwinding at my desk. Keep your tone gentle and comforting.", reactionEmotion: "relaxed", reactionGesture: "Seated_Chat_Listen"),
                            new StoryChoiceOption("Return to upright view", -1, reactionEmotion: "happy", reactionGesture: "Seated_Idle_Breathe", reactionCameraAngle: "Front Seated")
                        }),
                    new StoryBeat(
                        "Good... I'm right here, keeping watch over the quiet room so you don't have to carry everything alone tonight.",
                        "ええ、それでいいのですわ……今夜は私が静かにお側で見守っておりますから、一人で抱え込まないでくださいね。",
                        "neutral",
                        "Desk_HeadRest_ASMR_Loop",
                        cameraAngle: "Desk Head-Rest ASMR Close-Up",
                        activity: "AsmrHeadRest",
                        isAsmrWhisper: true,
                        choices: new[]
                        {
                            new StoryChoiceOption("Talk to Miyuki in chat", -1, continueIntoLlmChat: true, llmContinuationPrompt: "Thank you for staying beside me tonight, Miyuki.", reactionEmotion: "happy", reactionGesture: "Nod"),
                            new StoryChoiceOption("Close story bar", -1, reactionEmotion: "neutral", reactionGesture: "Desk_HeadRest_ASMR_Loop")
                        })
                }));

            AddEpisode(new StoryEpisode(
                "cozy_study_check_in",
                "Study Desk Check-In",
                StoryTriggerKind.ManualIndicator,
                new[]
                {
                    new StoryBeat(
                        "Yes? I was just organizing our study notes! Would you like some company while typing, a warm cup of tea, or a close-up rest?",
                        "はい、ただいまノートの整理をしておりましたわ。ご一緒に作業を進めますか？それともお茶や小休止になさいますか？",
                        "happy",
                        "Seated_Chat_Listen",
                        cameraAngle: "Front Seated",
                        activity: "ChatListening",
                        choices: new[]
                        {
                            new StoryChoiceOption("Work side-by-side (3/4 View)", -1, reactionEmotion: "happy", reactionGesture: "Seated_Typing_CAD", reactionCameraAngle: "3/4 Side Work"),
                            new StoryChoiceOption("Close-mic ASMR rest", 1, reactionEmotion: "neutral", reactionGesture: "Desk_HeadRest_ASMR_Loop", reactionCameraAngle: "Desk Head-Rest ASMR Close-Up"),
                            new StoryChoiceOption("Open free chat with Miyuki", -1, continueIntoLlmChat: true, llmContinuationPrompt: "Hi Miyuki! Let's talk about what I'm working on right now.", reactionEmotion: "happy", reactionGesture: "Wave")
                        }),
                    new StoryBeat(
                        "Alright, just for a quiet moment... let's rest our eyes together at the desk.",
                        "では、少しだけ……机の上で一緒に目を閉じましょうか。",
                        "neutral",
                        "Desk_HeadRest_ASMR_Loop",
                        cameraAngle: "Desk Head-Rest ASMR Close-Up",
                        activity: "AsmrHeadRest",
                        isAsmrWhisper: true,
                        choices: new[]
                        {
                            new StoryChoiceOption("Continue in chat", -1, continueIntoLlmChat: true, llmContinuationPrompt: "I feel much calmer now. What should we focus on next?", reactionEmotion: "happy", reactionGesture: "Nod"),
                            new StoryChoiceOption("Done", -1, reactionEmotion: "happy", reactionGesture: "Seated_Idle_Breathe", reactionCameraAngle: "Front Seated")
                        })
                }));
        }

        private void AddEpisode(StoryEpisode ep)
        {
            _episodes.Add(ep);
            _episodeById[ep.EpisodeId] = ep;
        }
    }
}

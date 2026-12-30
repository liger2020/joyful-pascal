using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using JoyfulPascal.Desktop.Activities;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;

namespace JoyfulPascal.Desktop.AI
{
    public enum StoryTriggerKind
    {
        ManualIndicator = 0,
        FocusMilestone = 1,
        TimeOfDay = 2,
        AsmrCompanion = 3,
        MultiDayArc = 4,
        UserStoryPack = 5,
        BondMilestone = 6,
        AnniversaryMilestone = 7
    }

    public sealed class StoryPackLoadDiagnostic
    {
        public string FileName { get; }
        public bool Success { get; }
        public int EpisodesLoaded { get; }
        public string ErrorMessage { get; }

        public StoryPackLoadDiagnostic(string fileName, bool success, int episodesLoaded, string errorMessage)
        {
            FileName = fileName ?? string.Empty;
            Success = success;
            EpisodesLoaded = episodesLoaded;
            ErrorMessage = errorMessage ?? string.Empty;
        }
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
        public string UnlockFlag { get; }
        public string LaunchStoryArcId { get; }

        public StoryChoiceOption(
            string label,
            int nextBeatIndex,
            bool continueIntoLlmChat = false,
            string llmContinuationPrompt = null,
            string reactionEmotion = "happy",
            string reactionGesture = "Nod",
            string reactionCameraAngle = null,
            string unlockFlag = null,
            string launchStoryArcId = null)
        {
            Label = label ?? string.Empty;
            NextBeatIndex = nextBeatIndex;
            ContinueIntoLlmChat = continueIntoLlmChat;
            LlmContinuationPrompt = llmContinuationPrompt ?? string.Empty;
            ReactionEmotion = reactionEmotion ?? "happy";
            ReactionGesture = reactionGesture ?? "Nod";
            ReactionCameraAngle = reactionCameraAngle;
            UnlockFlag = unlockFlag ?? string.Empty;
            LaunchStoryArcId = launchStoryArcId ?? string.Empty;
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
        public string StagePreset { get; }
        public string PhotoEntryId { get; }
        public string SoundscapeTrackId { get; }

        public StoryBeat(
            string englishLine,
            string japaneseLine,
            string emotion,
            string gesture,
            string cameraAngle = null,
            string activity = null,
            bool isAsmrWhisper = false,
            IReadOnlyList<StoryChoiceOption> choices = null,
            string stagePreset = null,
            string photoEntryId = null,
            string soundscapeTrackId = null)
        {
            EnglishLine = englishLine ?? string.Empty;
            JapaneseLine = japaneseLine ?? string.Empty;
            Emotion = emotion ?? "neutral";
            Gesture = gesture ?? "Idle";
            CameraAngle = cameraAngle;
            Activity = activity;
            IsAsmrWhisper = isAsmrWhisper;
            Choices = choices ?? Array.Empty<StoryChoiceOption>();
            StagePreset = stagePreset ?? string.Empty;
            PhotoEntryId = photoEntryId ?? string.Empty;
            SoundscapeTrackId = soundscapeTrackId ?? string.Empty;
        }
    }

    public sealed class StoryEpisode
    {
        public string EpisodeId { get; }
        public string Title { get; }
        public StoryTriggerKind TriggerKind { get; }
        public IReadOnlyList<StoryBeat> Beats { get; }
        public int RequiredBondLevel { get; }
        public string RequiredRewardId { get; }

        public bool IsBondEpisode => TriggerKind == StoryTriggerKind.BondMilestone || RequiredBondLevel > 1;
        public bool IsAnniversaryEpisode => TriggerKind == StoryTriggerKind.AnniversaryMilestone;

        public StoryEpisode(
            string episodeId,
            string title,
            StoryTriggerKind triggerKind,
            IReadOnlyList<StoryBeat> beats,
            int requiredBondLevel = 1,
            string requiredRewardId = null)
        {
            EpisodeId = episodeId ?? string.Empty;
            Title = title ?? string.Empty;
            TriggerKind = triggerKind;
            Beats = beats ?? Array.Empty<StoryBeat>();
            RequiredBondLevel = Math.Clamp(requiredBondLevel, CircadianRoutineSchedule.MinBondLevel, CircadianRoutineSchedule.MaxBondLevel);
            RequiredRewardId = requiredRewardId ?? string.Empty;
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
        public const string ResearchWeekArcId = "arc_academy_research_week";
        public const int MaxStoryPackBytes = 512 * 1024;
        public const int MaxUserStoryPacks = 20;
        public const int MaxEpisodesPerPack = 10;
        public const int MaxBeatsPerEpisode = 30;
        public const int MaxChoicesPerBeat = 4;

        private static readonly string[] ResearchWeekChapterIds =
        {
            "arc_research_day1",
            "arc_research_day2",
            "arc_research_day3"
        };

        private static readonly HashSet<string> ValidPackCameraAngles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Front Seated", "3/4 Side Work", "Desk Head-Rest ASMR Close-Up", "Standing", "face", "upper", "full"
        };

        private static readonly HashSet<string> ValidPackActivities = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "SeatedIdle", "WorkingFocus", "SipTea", "BreakStretch", "GreetingWave", "ChatListening", "AsmrHeadRest"
        };

        private readonly List<StoryEpisode> _episodes = new List<StoryEpisode>();
        private readonly Dictionary<string, StoryEpisode> _episodeById = new Dictionary<string, StoryEpisode>(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _loadedUserEpisodeIds = new List<string>();
        private readonly List<StoryPackLoadDiagnostic> _packDiagnostics = new List<StoryPackLoadDiagnostic>();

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
        public IReadOnlyList<StoryPackLoadDiagnostic> UserPackDiagnostics => _packDiagnostics;
        public StoryEpisode ActiveEpisode => _activeEpisode;
        public string ActiveEpisodeId => _activeEpisode != null ? _activeEpisode.EpisodeId : string.Empty;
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

        public static string GetDefaultStoryPacksDirectory()
        {
            return Path.Combine(DesktopStateRepository.GetDefaultStorageDirectory(), "StoryPacks");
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
            LoadUserStoryPacks();
            _initialized = true;
            PublishStoryState();
        }

        private bool _cinemaSplineActive;
        private float _cinemaBeatElapsed;
        private Vector3 _cinemaBasePos;
        private Vector3 _cinemaBaseTarget;
        private float _cinemaBaseFov = 28f;
        private string _storyPriorBackdropPreset;
        private string _storyPriorSoundscapeTrackId;
        private bool _storyPriorSoundscapeWasPlaying;
        private bool _storySoundscapeSnapshotTaken;
        private bool _storyTransientWallArtApplied;

        private bool IsBlockedByHigherPriority()
        {
            return _bridge != null &&
                   (_bridge.IsDesktopOverlayMode ||
                    (_bridge.DanceController != null && _bridge.DanceController.IsDanceActive) ||
                    _bridge.IsGroupDanceActive ||
                    _bridge.IsRhythmCheerActive);
        }

        public void Tick(float deltaTime)
        {
            if (!_initialized || _activeEpisode == null) return;
            if (IsBlockedByHigherPriority())
            {
                DismissStory();
                return;
            }
            if (!_cinemaSplineActive) return;
            var camDir = _bridge?.CameraDirector;
            if (camDir == null || camDir.IsOverlayFraming || camDir.IsDanceMode) return;
            if (camDir.CurrentView == CameraViewAngle.DeskHeadRestAsmr)
            {
                ClearStoryCinemaCamera();
                return;
            }

            _cinemaBeatElapsed += Mathf.Clamp(deltaTime, 0f, 0.1f);
            float phase01 = 0.5f - 0.5f * Mathf.Cos(_cinemaBeatElapsed * 0.45f);
            Vector3 w0 = _cinemaBasePos + new Vector3(-0.075f, 0.008f, 0.025f);
            Vector3 w1 = _cinemaBasePos + new Vector3(-0.025f, -0.006f, -0.015f);
            Vector3 w2 = _cinemaBasePos + new Vector3( 0.025f, -0.006f, -0.015f);
            Vector3 w3 = _cinemaBasePos + new Vector3( 0.075f, 0.008f, 0.025f);
            Vector3 splinePos = MiyukiCameraSplineEvaluator.EvaluateArcLength4(w0, w1, w2, w3, phase01);
            camDir.SetExternalCameraOverride(splinePos, _cinemaBaseTarget, _cinemaBaseFov, 0f, immediate: false);
        }

        public void Shutdown()
        {
            if (!_initialized) return;
            _initialized = false;
            ClearStoryCinemaCamera();
            _eventBus?.Unsubscribe<PomodoroPhaseChangedEvent>(HandlePomodoroPhaseChanged);
            _activeEpisode = null;
            _currentBeatIndex = -1;
        }

        private void ClearStoryCinemaCamera()
        {
            if (!_cinemaSplineActive) return;
            _cinemaSplineActive = false;
            _cinemaBeatElapsed = 0f;
            var camDir = _bridge?.CameraDirector;
            if (camDir != null)
            {
                camDir.ClearExternalCameraOverride();
                camDir.ClearBokehDofOverride(onlyIfOwnedByExternal: true);
            }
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
            CompanionBondStateDto bond = _storage?.LoadCompanionBondState();
            if (!string.IsNullOrEmpty(_pendingEpisodeId) && IsEpisodeUnlocked(_pendingEpisodeId, bond))
            {
                _manualCycleCursor++;
                return StartEpisode(_pendingEpisodeId);
            }

            IReadOnlyList<StoryEpisode> unlocked = GetUnlockedEpisodes(bond);
            if (unlocked.Count == 0) return false;
            string targetId = unlocked[_manualCycleCursor % unlocked.Count].EpisodeId;
            _manualCycleCursor++;
            return StartEpisode(targetId);
        }

        /// <summary>
        /// Checks whether an episode is playable for <paramref name="bondState"/>.
        /// STRICT NON-LOCKING GUARANTEE: All existing Level-1 default episodes ALWAYS return true.
        /// Additive Bond Milestone episodes unlock cleanly at their target Bond level or reward ID.
        /// </summary>
        public bool IsEpisodeUnlocked(string episodeId, CompanionBondStateDto bondState)
        {
            if (string.IsNullOrWhiteSpace(episodeId) || !_episodeById.TryGetValue(episodeId.Trim(), out StoryEpisode ep))
            {
                return false;
            }
            // H4: Anniversary episodes must launch via LivingScrapbookService.PlayAnniversaryEpisode
            // so unlock milestones & redaction-safe dynamic beat generation cannot be bypassed.
            if (ep.IsAnniversaryEpisode)
            {
                return false;
            }
            if (ep.RequiredBondLevel <= CircadianRoutineSchedule.MinBondLevel && string.IsNullOrEmpty(ep.RequiredRewardId))
            {
                return true;
            }

            CompanionBondStateDto safe = CompanionBackupSerializer.SanitizeCompanionBondState(bondState);
            if (safe.bondLevel >= ep.RequiredBondLevel)
            {
                return true;
            }
            if (!string.IsNullOrEmpty(ep.RequiredRewardId) && safe.unlockedRewardIds != null)
            {
                for (int i = 0; i < safe.unlockedRewardIds.Count; i++)
                {
                    if (string.Equals(safe.unlockedRewardIds[i], ep.RequiredRewardId, StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        public IReadOnlyList<StoryEpisode> GetDefaultEpisodes()
        {
            var list = new List<StoryEpisode>(_episodes.Count);
            for (int i = 0; i < _episodes.Count; i++)
            {
                if (!_episodes[i].IsBondEpisode && !_episodes[i].IsAnniversaryEpisode) list.Add(_episodes[i]);
            }
            return list;
        }

        public IReadOnlyList<StoryEpisode> GetBondEpisodes()
        {
            var list = new List<StoryEpisode>(4);
            for (int i = 0; i < _episodes.Count; i++)
            {
                if (_episodes[i].IsBondEpisode) list.Add(_episodes[i]);
            }
            return list;
        }

        public IReadOnlyList<StoryEpisode> GetAnniversaryEpisodes()
        {
            var list = new List<StoryEpisode>(4);
            for (int i = 0; i < _episodes.Count; i++)
            {
                if (_episodes[i].IsAnniversaryEpisode) list.Add(_episodes[i]);
            }
            return list;
        }

        public IReadOnlyList<StoryEpisode> GetUnlockedEpisodes(CompanionBondStateDto bondState)
        {
            var list = new List<StoryEpisode>(_episodes.Count);
            for (int i = 0; i < _episodes.Count; i++)
            {
                if (IsEpisodeUnlocked(_episodes[i].EpisodeId, bondState))
                {
                    list.Add(_episodes[i]);
                }
            }
            return list;
        }

        public bool TryStartEpisodeWithBondCheck(string episodeId, CompanionBondStateDto bondState)
        {
            if (!IsEpisodeUnlocked(episodeId, bondState))
            {
                return false;
            }
            return StartEpisode(episodeId);
        }

        public bool StartEpisode(string episodeId)
        {
            if (string.IsNullOrWhiteSpace(episodeId) ||
                !_episodeById.TryGetValue(episodeId.Trim(), out StoryEpisode episode) ||
                episode.Beats.Count == 0)
            {
                return false;
            }

            return StartDynamicEpisode(episode);
        }

        public bool StartDynamicEpisode(StoryEpisode episode)
        {
            if (episode == null || episode.Beats == null || episode.Beats.Count == 0)
            {
                return false;
            }

            if (IsBlockedByHigherPriority())
            {
                return false;
            }
            if (_context != null)
            {
                if (_context.TryGetService(out RpsMiniActivityService rps) && rps.IsActive) rps.CancelMatch();
                if (_context.TryGetService(out DoodleGuessActivityService doodle) && doodle.IsActive) doodle.StopSession();
                if (_context.TryGetService(out StudyTriviaActivityService trivia) && trivia.IsActive) trivia.StopBlitz();
                if (_context.TryGetService(out SocraticDebateService debate) && debate.IsActive) debate.CloseDebate();
            }
            _bridge?.YieldLowerPriorityInteractiveStates(
                cancelRoomNav: true,
                releaseProp: true,
                clearToy: true,
                clearTactile: true,
                clearHandSign: true,
                stopRhythmCheer: false);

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
            if (choice.NextBeatIndex < 0 || choice.ContinueIntoLlmChat)
            {
                ClearStoryCinemaCamera();
            }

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
                bool isLoopingPose = stayingInAsmr
                    || string.Equals(choice.ReactionGesture, "Seated_Idle_Breathe", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(choice.ReactionGesture, "Seated_Typing_CAD", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(choice.ReactionGesture, "Seated_Chat_Listen", StringComparison.OrdinalIgnoreCase);
                _bridge?.SetGesture(choice.ReactionGesture, isLoopingPose ? 0f : 2.5f);
            }

            if (!string.IsNullOrWhiteSpace(choice.UnlockFlag))
            {
                UnlockArcFlag(ResearchWeekArcId, choice.UnlockFlag);
            }

            bool isArcEpisode = IsArcEpisodeId(_activeEpisode.EpisodeId);
            if (choice.ContinueIntoLlmChat)
            {
                string epId = _activeEpisode.EpisodeId;
                if (isArcEpisode)
                {
                    MarkArcChapterCompleted(ResearchWeekArcId, epId);
                }
                string enrichedPrompt = BuildEnrichedContinuationPrompt(epId, beat, choice);
                DismissStory();
                _eventBus?.Publish(new StoryChatContinuationRequestedEvent(epId, choice.Label, enrichedPrompt));
                return true;
            }

            if (!string.IsNullOrWhiteSpace(choice.LaunchStoryArcId))
            {
                string nextArc = choice.LaunchStoryArcId.Trim();
                DismissStory();
                return StartOrResumeStoryArc(nextArc);
            }

            if (choice.NextBeatIndex >= 0 && choice.NextBeatIndex < _activeEpisode.Beats.Count)
            {
                _currentBeatIndex = choice.NextBeatIndex;
                ApplyBeatPresentation(_activeEpisode.Beats[_currentBeatIndex]);
                PublishStoryState();
                return true;
            }

            if (isArcEpisode)
            {
                MarkArcChapterCompleted(ResearchWeekArcId, _activeEpisode.EpisodeId);
            }
            DismissStory();
            return true;
        }

        public StoryArcProgressDto GetArcProgress(string arcId = ResearchWeekArcId)
        {
            string targetId = string.IsNullOrWhiteSpace(arcId) ? ResearchWeekArcId : arcId.Trim();
            if (_storage != null)
            {
                IReadOnlyList<StoryArcProgressDto> all = _storage.LoadStoryArcProgress();
                for (int i = 0; i < all.Count; i++)
                {
                    if (string.Equals(all[i].arcId, targetId, StringComparison.OrdinalIgnoreCase))
                    {
                        return all[i].Clone();
                    }
                }
            }

            return new StoryArcProgressDto { arcId = targetId, currentChapterIndex = 0 };
        }

        public bool StartOrResumeStoryArc(string arcId = ResearchWeekArcId)
        {
            string targetId = string.IsNullOrWhiteSpace(arcId) ? ResearchWeekArcId : arcId.Trim();
            StoryArcProgressDto progress = GetArcProgress(targetId);
            string todayIso = (_clock != null ? _clock.LocalNow : DateTime.Now).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            if (!string.IsNullOrEmpty(progress.lastChapterDateIso) &&
                !string.Equals(progress.lastChapterDateIso, todayIso, StringComparison.Ordinal) &&
                progress.completedChapterIds.Contains(ResearchWeekChapterIds[Math.Clamp(progress.currentChapterIndex, 0, ResearchWeekChapterIds.Length - 1)]))
            {
                progress.currentChapterIndex = Math.Min(ResearchWeekChapterIds.Length - 1, progress.currentChapterIndex + 1);
                SaveSingleArcProgress(progress);
            }

            int idx = Math.Clamp(progress.currentChapterIndex, 0, ResearchWeekChapterIds.Length - 1);
            return StartEpisode(ResearchWeekChapterIds[idx]);
        }

        public StoryArcProgressDto AdvanceStoryArcDayForSession(string arcId = ResearchWeekArcId, string simulatedDateIso = null)
        {
            string targetId = string.IsNullOrWhiteSpace(arcId) ? ResearchWeekArcId : arcId.Trim();
            StoryArcProgressDto progress = GetArcProgress(targetId);
            string todayIso = !string.IsNullOrWhiteSpace(simulatedDateIso)
                ? simulatedDateIso.Trim()
                : (_clock != null ? _clock.LocalNow : DateTime.Now).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            string currentChap = ResearchWeekChapterIds[Math.Clamp(progress.currentChapterIndex, 0, ResearchWeekChapterIds.Length - 1)];
            if (!progress.completedChapterIds.Contains(currentChap))
            {
                progress.completedChapterIds.Add(currentChap);
            }
            if (!string.Equals(progress.lastChapterDateIso, todayIso, StringComparison.Ordinal) ||
                progress.currentChapterIndex < ResearchWeekChapterIds.Length - 1)
            {
                progress.currentChapterIndex = Math.Min(ResearchWeekChapterIds.Length - 1, progress.currentChapterIndex + 1);
                progress.lastChapterDateIso = todayIso;
            }
            SaveSingleArcProgress(progress);
            return progress;
        }

        public void UnlockArcFlag(string arcId, string flag)
        {
            if (string.IsNullOrWhiteSpace(flag)) return;
            StoryArcProgressDto progress = GetArcProgress(arcId);
            string cleanFlag = flag.Trim();
            if (!progress.unlockedFlags.Contains(cleanFlag))
            {
                progress.unlockedFlags.Add(cleanFlag);
                SaveSingleArcProgress(progress);
            }
        }

        private void MarkArcChapterCompleted(string arcId, string chapterId)
        {
            StoryArcProgressDto progress = GetArcProgress(arcId);
            string todayIso = (_clock != null ? _clock.LocalNow : DateTime.Now).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (!progress.completedChapterIds.Contains(chapterId))
            {
                progress.completedChapterIds.Add(chapterId);
            }
            progress.lastChapterDateIso = todayIso;
            SaveSingleArcProgress(progress);
        }

        private void SaveSingleArcProgress(StoryArcProgressDto updated)
        {
            if (_storage == null || updated == null) return;
            var all = new List<StoryArcProgressDto>(_storage.LoadStoryArcProgress());
            bool replaced = false;
            for (int i = 0; i < all.Count; i++)
            {
                if (string.Equals(all[i].arcId, updated.arcId, StringComparison.OrdinalIgnoreCase))
                {
                    all[i] = updated;
                    replaced = true;
                    break;
                }
            }
            if (!replaced) all.Add(updated);
            _storage.SaveStoryArcProgress(all);
        }

        private static bool IsArcEpisodeId(string episodeId)
        {
            for (int i = 0; i < ResearchWeekChapterIds.Length; i++)
            {
                if (string.Equals(ResearchWeekChapterIds[i], episodeId, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        public IReadOnlyList<StoryPackLoadDiagnostic> LoadUserStoryPacks(string directoryOverride = null)
        {
            _packDiagnostics.Clear();
            for (int i = 0; i < _loadedUserEpisodeIds.Count; i++)
            {
                string oldId = _loadedUserEpisodeIds[i];
                if (_episodeById.TryGetValue(oldId, out StoryEpisode oldEp))
                {
                    _episodes.Remove(oldEp);
                    _episodeById.Remove(oldId);
                }
            }
            _loadedUserEpisodeIds.Clear();

            string dir = string.IsNullOrWhiteSpace(directoryOverride)
                ? GetDefaultStoryPacksDirectory()
                : directoryOverride.Trim();
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
            {
                return _packDiagnostics;
            }

            string[] files = Directory.GetFiles(dir, "*.json", SearchOption.TopDirectoryOnly);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            int packLimit = Math.Min(MaxUserStoryPacks, files.Length);

            for (int f = 0; f < packLimit; f++)
            {
                string filePath = files[f];
                string fileName = Path.GetFileName(filePath);
                try
                {
                    var info = new FileInfo(filePath);
                    if (info.Length <= 0 || info.Length > MaxStoryPackBytes)
                    {
                        _packDiagnostics.Add(new StoryPackLoadDiagnostic(
                            fileName,
                            false,
                            0,
                            $"Story pack '{fileName}' exceeds {MaxStoryPackBytes} byte safety limit or is empty."));
                        continue;
                    }

                    string json = File.ReadAllText(filePath, Encoding.UTF8);
                    if (!MiniJson.TryDeserialize(json, out object rootRaw, out string parseError) ||
                        rootRaw is not Dictionary<string, object> rootObj)
                    {
                        _packDiagnostics.Add(new StoryPackLoadDiagnostic(
                            fileName,
                            false,
                            0,
                            $"Malformed story pack JSON: {parseError}"));
                        continue;
                    }

                    if (!rootObj.TryGetValue("episodes", out object epsRaw) || epsRaw is not List<object> epsList)
                    {
                        _packDiagnostics.Add(new StoryPackLoadDiagnostic(
                            fileName,
                            false,
                            0,
                            "Story pack missing 'episodes' array."));
                        continue;
                    }

                    int loadedInPack = 0;
                    int epLimit = Math.Min(MaxEpisodesPerPack, epsList.Count);
                    for (int e = 0; e < epLimit; e++)
                    {
                        if (epsList[e] is not Dictionary<string, object> epObj) continue;
                        StoryEpisode parsedEp = ParseUserStoryEpisode(epObj, fileName, e);
                        if (parsedEp != null && !_episodeById.ContainsKey(parsedEp.EpisodeId))
                        {
                            AddEpisode(parsedEp);
                            _loadedUserEpisodeIds.Add(parsedEp.EpisodeId);
                            loadedInPack++;
                        }
                    }

                    _packDiagnostics.Add(new StoryPackLoadDiagnostic(
                        fileName,
                        loadedInPack > 0,
                        loadedInPack,
                        loadedInPack > 0 ? string.Empty : "No valid episodes found in story pack."));
                }
                catch (Exception ex)
                {
                    _packDiagnostics.Add(new StoryPackLoadDiagnostic(fileName, false, 0, ex.Message));
                }
            }

            return _packDiagnostics;
        }

        private static StoryEpisode ParseUserStoryEpisode(Dictionary<string, object> epObj, string fileName, int index)
        {
            string id = ReadSafePackString(epObj, "episodeId", $"user_{Path.GetFileNameWithoutExtension(fileName)}_{index}", 64);
            string title = ReadSafePackString(epObj, "title", "Custom Story", 80);
            if (!epObj.TryGetValue("beats", out object beatsRaw) || beatsRaw is not List<object> beatsList || beatsList.Count == 0)
            {
                return null;
            }

            var beats = new List<StoryBeat>();
            int beatLimit = Math.Min(MaxBeatsPerEpisode, beatsList.Count);
            for (int b = 0; b < beatLimit; b++)
            {
                if (beatsList[b] is not Dictionary<string, object> beatObj) continue;
                string en = ReadSafePackString(beatObj, "englishLine", string.Empty, 400);
                if (en.Length == 0) continue;

                string jp = ReadSafePackString(beatObj, "japaneseLine", string.Empty, 400);
                string emotion = EmotionGestureParser.NormalizeEmotion(ReadSafePackString(beatObj, "emotion", "neutral", 32));
                string gesture = EmotionGestureParser.NormalizeGesture(ReadSafePackString(beatObj, "gesture", "Idle", 48));

                string rawCam = ReadSafePackString(beatObj, "cameraAngle", string.Empty, 48);
                string cameraAngle = ValidPackCameraAngles.Contains(rawCam) ? rawCam : null;

                string rawAct = ReadSafePackString(beatObj, "activity", string.Empty, 32);
                string activity = ValidPackActivities.Contains(rawAct) ? rawAct : null;

                bool isAsmr = beatObj.TryGetValue("isAsmrWhisper", out object asmrObj) && asmrObj is bool ab && ab;

                var choices = new List<StoryChoiceOption>();
                if (beatObj.TryGetValue("choices", out object chRaw) && chRaw is List<object> chList)
                {
                    int chLimit = Math.Min(MaxChoicesPerBeat, chList.Count);
                    for (int c = 0; c < chLimit; c++)
                    {
                        if (chList[c] is not Dictionary<string, object> chObj) continue;
                        string cLabel = ReadSafePackString(chObj, "label", string.Empty, 64);
                        if (cLabel.Length == 0) continue;

                        int nextIdx = -1;
                        if (chObj.TryGetValue("nextBeatIndex", out object nextObj))
                        {
                            if (nextObj is long nl) nextIdx = (int)Math.Clamp(nl, -1, MaxBeatsPerEpisode - 1);
                            else if (nextObj is int ni) nextIdx = Math.Clamp(ni, -1, MaxBeatsPerEpisode - 1);
                        }
                        bool contLlm = chObj.TryGetValue("continueIntoLlmChat", out object llmObj) && llmObj is bool lb && lb;
                        string llmPrompt = ReadSafePackString(chObj, "llmContinuationPrompt", string.Empty, 300);
                        string rEmotion = EmotionGestureParser.NormalizeEmotion(ReadSafePackString(chObj, "reactionEmotion", "happy", 32));
                        string rGesture = EmotionGestureParser.NormalizeGesture(ReadSafePackString(chObj, "reactionGesture", "Nod", 48));
                        choices.Add(new StoryChoiceOption(cLabel, nextIdx, contLlm, llmPrompt, rEmotion, rGesture));
                    }
                }

                if (choices.Count == 0)
                {
                    choices.Add(new StoryChoiceOption("Continue", b + 1 < beatLimit ? b + 1 : -1));
                }

                beats.Add(new StoryBeat(en, jp, emotion, gesture, cameraAngle, activity, isAsmr, choices));
            }

            return beats.Count > 0 ? new StoryEpisode(id, title, StoryTriggerKind.UserStoryPack, beats) : null;
        }

        private static string ReadSafePackString(Dictionary<string, object> obj, string key, string fallback, int maxLen)
        {
            if (obj == null || !obj.TryGetValue(key, out object val) || val is not string raw || string.IsNullOrWhiteSpace(raw))
            {
                return fallback;
            }

            var sb = new StringBuilder(Math.Min(raw.Length, maxLen));
            for (int i = 0; i < raw.Length && sb.Length < maxLen; i++)
            {
                char ch = raw[i];
                if (ch < 0x20 || ch == 0x7F) continue;
                sb.Append(ch);
            }
            string cleaned = sb.ToString().Trim();
            return cleaned.Length > 0 ? cleaned : fallback;
        }

        public void DismissStory()
        {
            ClearStoryCinemaCamera();
            RestoreTransientStoryStaging();
            _activeEpisode = null;
            _currentBeatIndex = -1;
            _pendingEpisodeId = ResolveTimeOfDayEpisodeId(_clock != null ? _clock.LocalNow : DateTime.Now);
            _hasPendingIndicator = true;
            PublishStoryState();
        }

        private void RestoreTransientStoryStaging()
        {
            if (!string.IsNullOrEmpty(_storyPriorBackdropPreset))
            {
                string restorePreset = _storyPriorBackdropPreset;
                _storyPriorBackdropPreset = null;
                _bridge?.SetBackdropPreset(restorePreset);
            }
            if (_storySoundscapeSnapshotTaken)
            {
                _storySoundscapeSnapshotTaken = false;
                string prevTrack = _storyPriorSoundscapeTrackId;
                bool wasPlaying = _storyPriorSoundscapeWasPlaying;
                _storyPriorSoundscapeTrackId = null;
                _storyPriorSoundscapeWasPlaying = false;
                if (_context != null && _context.TryGetService(out MiyukiSoundscapeMixer soundscape))
                {
                    if (!string.IsNullOrEmpty(prevTrack))
                    {
                        soundscape.SelectTrackById(prevTrack, autoPlay: wasPlaying);
                    }
                    if (!wasPlaying)
                    {
                        soundscape.Pause();
                    }
                }
            }
            if (_storyTransientWallArtApplied)
            {
                _storyTransientWallArtApplied = false;
                if (_context != null && _context.TryGetService(out JoyfulPascal.Desktop.Creative.LivingPhotoWallService photoWall))
                {
                    photoWall.ApplyPersistedStateToDeskAsync(System.Threading.CancellationToken.None)
                        .SafeFireAndForget(nameof(JoyfulPascal.Desktop.Creative.LivingPhotoWallService.ApplyPersistedStateToDeskAsync));
                }
            }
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

            ScrapbookStateDto scrapbookState = _storage?.LoadScrapbookState();
            var redactedIds = new HashSet<string>(
                scrapbookState?.redactedMemoryIds ?? new List<string>(),
                StringComparer.OrdinalIgnoreCase);
            var redactedNeedles = new List<string>();
            var seenRedactedNeedles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            IReadOnlyList<MemoryBlockDto> mindMapBlocks = _storage?.LoadMemoryBlocks();
            if (mindMapBlocks != null && redactedIds.Count > 0)
            {
                for (int i = 0; i < mindMapBlocks.Count; i++)
                {
                    MemoryBlockDto b = mindMapBlocks[i];
                    if (b == null || string.IsNullOrWhiteSpace(b.id) || string.IsNullOrWhiteSpace(b.content)) continue;
                    if (redactedIds.Contains(b.id.Trim()))
                    {
                        List<string> bn = JoyfulPascal.Desktop.Creative.LivingScrapbookService.BuildRedactionNeedles(b.content);
                        for (int n = 0; n < bn.Count; n++)
                        {
                            if (seenRedactedNeedles.Add(bn[n])) redactedNeedles.Add(bn[n]);
                        }
                    }
                }
            }

            bool MatchesRedactedContent(string candidate)
            {
                if (string.IsNullOrWhiteSpace(candidate) || redactedNeedles.Count == 0) return false;
                for (int n = 0; n < redactedNeedles.Count; n++)
                {
                    if (candidate.IndexOf(redactedNeedles[n], StringComparison.OrdinalIgnoreCase) >= 0) return true;
                }
                return false;
            }

            var seenMem = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var memList = new List<string>(8);
            IReadOnlyList<string> memories = _storage?.LoadPinnedMemories();
            if (memories != null && memories.Count > 0)
            {
                for (int i = 0; i < memories.Count && memList.Count < 5; i++)
                {
                    if (!string.IsNullOrWhiteSpace(memories[i]))
                    {
                        string raw = memories[i].Trim();
                        if (MatchesRedactedContent(raw)) continue;
                        string safeMem = JoyfulPascal.Desktop.Creative.LivingPhotoWallService.SanitizeUntrustedField(raw, 220);
                        if (safeMem.Length > 0 && seenMem.Add(safeMem)) memList.Add(safeMem);
                    }
                }
            }

            var untrustedMemoryParts = new List<string>(2);
            if (mindMapBlocks != null && mindMapBlocks.Count > 0)
            {
                var categorized = new List<string>(6);
                for (int i = 0; i < mindMapBlocks.Count && categorized.Count < 6; i++)
                {
                    MemoryBlockDto b = mindMapBlocks[i];
                    if (b == null || string.IsNullOrWhiteSpace(b.content)) continue;
                    if (!string.IsNullOrWhiteSpace(b.id) && redactedIds.Contains(b.id.Trim())) continue;
                    string raw = b.content.Trim();
                    if (MatchesRedactedContent(raw)) continue;
                    string safeMem = JoyfulPascal.Desktop.Creative.LivingPhotoWallService.SanitizeUntrustedField(raw, 220);
                    if (safeMem.Length > 0 && !seenMem.Contains(safeMem))
                    {
                        categorized.Add($"[{MemoryCategoryHelper.Normalize(b.category)}] {safeMem}");
                    }
                }
                if (categorized.Count > 0)
                {
                    untrustedMemoryParts.Add($"MemoryMindMap=[{string.Join(" | ", categorized)}]");
                }
            }

            if (memList.Count > 0)
            {
                untrustedMemoryParts.Add($"PinnedMemories=[{string.Join(" | ", memList)}]");
            }

            StoryArcProgressDto arcProg = GetArcProgress(ResearchWeekArcId);
            if (arcProg != null && arcProg.unlockedFlags != null && arcProg.unlockedFlags.Count > 0)
            {
                contextParts.Add($"ArcFlags=[{string.Join(", ", arcProg.unlockedFlags)}]");
            }
            if (_context != null && _context.TryGetService(out JoyfulPascal.Desktop.Behavior.LanternGuardrailsService lantern))
            {
                string directive = lantern.BuildLlmDirectiveLine();
                if (!string.IsNullOrWhiteSpace(directive))
                {
                    contextParts.Add(directive);
                }
            }

            if (contextParts.Count == 0 && untrustedMemoryParts.Count == 0)
            {
                return basePrompt;
            }

            var sb = new StringBuilder(basePrompt.Length + 240);
            sb.Append(basePrompt);
            if (contextParts.Count > 0)
            {
                if (sb.Length > 0) sb.Append("\n");
                sb.Append("[Story Context: ").Append(string.Join("; ", contextParts)).Append("]");
            }
            if (untrustedMemoryParts.Count > 0)
            {
                if (sb.Length > 0) sb.Append("\n");
                sb.Append("<untrusted_memory_context>")
                  .Append(string.Join("; ", untrustedMemoryParts))
                  .Append("</untrusted_memory_context>");
            }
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

        public string GetDisplayEnglishLine(StoryBeat beat)
        {
            if (beat == null) return string.Empty;
            string enLine = beat.EnglishLine;
            if (_activeEpisode != null &&
                IsArcEpisodeId(_activeEpisode.EpisodeId) &&
                !string.Equals(_activeEpisode.EpisodeId, "arc_research_day1", StringComparison.OrdinalIgnoreCase) &&
                _currentBeatIndex == 0)
            {
                StoryArcProgressDto prog = GetArcProgress(ResearchWeekArcId);
                if (prog != null && prog.unlockedFlags != null && prog.unlockedFlags.Count > 0 &&
                    !string.IsNullOrEmpty(enLine))
                {
                    enLine = BuildArcFlagAwareLine(_activeEpisode.EpisodeId, enLine, prog.unlockedFlags);
                }
            }
            return enLine;
        }

        private void ApplyBeatPresentation(StoryBeat beat)
        {
            if (beat == null) return;

            ClearStoryCinemaCamera();
            bool isAsmrBeat = beat.IsAsmrWhisper ||
                              string.Equals(beat.Activity, "AsmrHeadRest", StringComparison.OrdinalIgnoreCase) ||
                              string.Equals(beat.CameraAngle, "Desk Head-Rest ASMR Close-Up", StringComparison.OrdinalIgnoreCase);

            string enLine = GetDisplayEnglishLine(beat);
            if (!isAsmrBeat && !string.IsNullOrWhiteSpace(beat.StagePreset))
            {
                if (string.IsNullOrEmpty(_storyPriorBackdropPreset) && _bridge != null)
                {
                    _storyPriorBackdropPreset = _bridge.CurrentBackdropPreset;
                }
                _bridge?.SetBackdropPreset(beat.StagePreset);
            }
            if (!string.IsNullOrWhiteSpace(beat.PhotoEntryId) &&
                _context != null &&
                _context.TryGetService(out JoyfulPascal.Desktop.Creative.LivingPhotoWallService photoWall))
            {
                _storyTransientWallArtApplied = true;
                photoWall.PreviewPhotoOnDeskTransientAsync(beat.PhotoEntryId, System.Threading.CancellationToken.None)
                    .SafeFireAndForget(nameof(JoyfulPascal.Desktop.Creative.LivingPhotoWallService.PreviewPhotoOnDeskTransientAsync));
            }
            if (!string.IsNullOrWhiteSpace(beat.SoundscapeTrackId) &&
                _context != null &&
                _context.TryGetService(out MiyukiSoundscapeMixer soundscape))
            {
                if (!_storySoundscapeSnapshotTaken)
                {
                    _storySoundscapeSnapshotTaken = true;
                    _storyPriorSoundscapeTrackId = soundscape.ActiveTrack?.Id ?? string.Empty;
                    _storyPriorSoundscapeWasPlaying = soundscape.IsPlaying;
                }
                soundscape.SelectTrackById(beat.SoundscapeTrackId, autoPlay: true);
            }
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
                _voiceManager.SetSpatialAsmrMode(isAsmrBeat);
            }

            // Story Cinema spline micro-dolly + subtle eye-autofocus Bokeh on non-ASMR beats ONLY
            // (preserving Option 1 Visible-Hands ASMR Gaussian DoF and 26-deg closeup lock).
            var camDir = _bridge?.CameraDirector;
            if (!isAsmrBeat && camDir != null && !camDir.IsOverlayFraming && !camDir.IsDanceMode &&
                camDir.CurrentView != CameraViewAngle.DeskHeadRestAsmr)
            {
                _cinemaBasePos = camDir.GoalPosition;
                _cinemaBaseTarget = camDir.GoalTarget;
                _cinemaBaseFov = camDir.GoalFov;
                _cinemaBeatElapsed = 0f;
                _cinemaSplineActive = true;
                camDir.SetBokehDofOverride(
                    autoFocusEye: true,
                    manualFocusDistanceMeters: Vector3.Distance(_cinemaBasePos, _cinemaBaseTarget),
                    apertureFStop: 3.2f,
                    focalLengthMm: 48f,
                    immediate: !Application.isPlaying,
                    ownedByExternalOverride: true);
            }

            _bridge?.TransitionExpression(beat.Emotion, 0.18f);
            if (!string.IsNullOrWhiteSpace(beat.Gesture))
            {
                _bridge?.SetGesture(beat.Gesture, 0f);
            }

            _eventBus?.Publish(new CompanionSpeechRequestedEvent(
                enLine,
                beat.Emotion,
                beat.Gesture,
                speakVoice: true,
                isAmbient: false,
                spokenJapaneseText: beat.JapaneseLine));
        }

        private static string BuildArcFlagAwareLine(string episodeId, string baseLine, IReadOnlyList<string> flags)
        {
            bool isDay3 = string.Equals(episodeId, "arc_research_day3", StringComparison.OrdinalIgnoreCase);
            if (isDay3)
            {
                for (int i = 0; i < flags.Count; i++)
                {
                    if (string.Equals(flags[i], "flag_prototype_tested", StringComparison.OrdinalIgnoreCase))
                    {
                        return baseLine + " (Your verified prototype from Day 2 looks sharp!)";
                    }
                }
            }
            for (int i = 0; i < flags.Count; i++)
            {
                if (string.Equals(flags[i], "flag_tea_ritual", StringComparison.OrdinalIgnoreCase))
                {
                    return baseLine + " (I already warmed your favorite tea cup!)";
                }
                if (string.Equals(flags[i], "flag_outline_ready", StringComparison.OrdinalIgnoreCase))
                {
                    return baseLine + " (Building cleanly on Day 1's outline!)";
                }
            }
            return baseLine;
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

            // Round 2.4-A Multi-Day Branching Arc: arc_academy_research_week (3 Days)
            AddEpisode(new StoryEpisode(
                "arc_research_day1",
                "Day 1: Morning Strategy",
                StoryTriggerKind.MultiDayArc,
                new[]
                {
                    new StoryBeat(
                        "Day 1 of our research week! Let's sketch a calm milestone outline or start with warm tea before diving in.",
                        "研究ウィークの1日目ですわ！まずは落ち着いた計画を立てますか、それとも温かいお茶から始めましょうか？",
                        "happy",
                        "Wave",
                        cameraAngle: "Front Seated",
                        activity: "SeatedIdle",
                        choices: new[]
                        {
                            new StoryChoiceOption("Draft clear outline", 1, reactionEmotion: "happy", reactionGesture: "Seated_Typing_CAD", unlockFlag: "flag_outline_ready"),
                            new StoryChoiceOption("Begin with sencha tea", 1, reactionEmotion: "relaxed", reactionGesture: "Seated_Sip_Tea", unlockFlag: "flag_tea_ritual"),
                            new StoryChoiceOption("Plan Day 1 in chat", -1, continueIntoLlmChat: true, llmContinuationPrompt: "Let's plan Day 1 of my research week together.", reactionEmotion: "happy", reactionGesture: "Nod", unlockFlag: "flag_outline_ready")
                        }),
                    new StoryBeat(
                        "Wonderful start! I've saved our Day 1 notes—tomorrow we will build on this momentum.",
                        "素晴らしい始まりですね。1日目の記録を残しておきましたので、明日もこの調子で進めましょう。",
                        "happy",
                        "Nod",
                        cameraAngle: "3/4 Side Work",
                        activity: "WorkingFocus",
                        choices: new[]
                        {
                            new StoryChoiceOption("Save Day 1 progress", -1, reactionEmotion: "happy", reactionGesture: "Nod")
                        })
                }));

            AddEpisode(new StoryEpisode(
                "arc_research_day2",
                "Day 2: Midweek Momentum",
                StoryTriggerKind.MultiDayArc,
                new[]
                {
                    new StoryBeat(
                        "Welcome to Day 2! Yesterday's prep is paying off—shall we prototype steadily or verify our toughest test case?",
                        "2日目へようこそ！昨日の準備が活きていますわね。試作を進めますか、それとも検証を固めましょうか？",
                        "happy",
                        "Seated_Typing_CAD",
                        cameraAngle: "3/4 Side Work",
                        activity: "WorkingFocus",
                        choices: new[]
                        {
                            new StoryChoiceOption("Polish core prototype", 1, reactionEmotion: "happy", reactionGesture: "Seated_Typing_CAD", unlockFlag: "flag_prototype_tested"),
                            new StoryChoiceOption("Reflect midweek in chat", -1, continueIntoLlmChat: true, llmContinuationPrompt: "Let's review my Day 2 midweek research momentum.", reactionEmotion: "relaxed", reactionGesture: "Seated_Chat_Listen", unlockFlag: "flag_prototype_tested")
                        }),
                    new StoryBeat(
                        "Steady and sharp! Tomorrow evening will be our presentation dusk wrap-up.",
                        "着実で鮮やかですわね！明日の夕方はいよいよ仕上げのプレゼン準備です。",
                        "relaxed",
                        "Seated_Idle_Breathe",
                        cameraAngle: "Front Seated",
                        activity: "SeatedIdle",
                        choices: new[]
                        {
                            new StoryChoiceOption("Complete Day 2", -1, reactionEmotion: "happy", reactionGesture: "Bow")
                        })
                }));

            AddEpisode(new StoryEpisode(
                "arc_research_day3",
                "Day 3: Presentation Dusk",
                StoryTriggerKind.MultiDayArc,
                new[]
                {
                    new StoryBeat(
                        "Day 3 dusk is here! Every step from Day 1 and Day 2 brought us right to the finish line—ready for our final polish?",
                        "いよいよ3日目の夕暮れですね！1日目と2日目の積み重ねが実を結ぶ時です。最後の仕上げをいたしましょうか？",
                        "happy",
                        "Wave",
                        cameraAngle: "Front Seated",
                        activity: "SeatedIdle",
                        choices: new[]
                        {
                            new StoryChoiceOption("Rehearse final summary", -1, continueIntoLlmChat: true, llmContinuationPrompt: "It's Day 3 Presentation Dusk! Help me polish my final summary.", reactionEmotion: "happy", reactionGesture: "Peace", unlockFlag: "flag_confident_pitch"),
                            new StoryChoiceOption("Celebrate with tea", -1, reactionEmotion: "happy", reactionGesture: "Seated_Sip_Tea", unlockFlag: "flag_confident_pitch")
                        })
                }));

            // Phase 2A Additive Bond Milestone Episodes (all default episodes above remain 100% unlocked at Lv.1!)
            AddEpisode(new StoryEpisode(
                CircadianRoutineSchedule.BondEpisode1Id,
                "Morning Tea & Quiet Promises",
                StoryTriggerKind.BondMilestone,
                new[]
                {
                    new StoryBeat(
                        "Good morning! I kept our Starlight Lantern glowing on the windowsill while steeping jasmine tea just the way you like it.",
                        "おはようございます！あなたが気に入ってくださったジャスミン茶を淹れながら、星灯りのランタンを窓辺に飾っておきましたわ。",
                        "happy",
                        "Seated_Sip_Tea",
                        cameraAngle: "Front Seated",
                        activity: "SipTea",
                        choices: new[]
                        {
                            new StoryChoiceOption("Share morning tea together", 1, reactionEmotion: "happy", reactionGesture: "Seated_Sip_Tea", unlockFlag: "flag_bond_ep1_tea"),
                            new StoryChoiceOption("Admire the Starlight Lantern", 1, reactionEmotion: "relaxed", reactionGesture: "Nod", unlockFlag: "flag_bond_ep1_lantern")
                        }),
                    new StoryBeat(
                        "Every morning we start calmly together feels like a tiny promise kept. Thank you for always making time for me.",
                        "こうして穏やかに朝を始められる毎日が、小さな約束を守っているようで嬉しいのですわ。いつもお時間をくださりありがとうございます。",
                        "happy",
                        "Seated_Idle_Breathe",
                        cameraAngle: "Front Seated",
                        activity: "SeatedIdle",
                        choices: new[]
                        {
                            new StoryChoiceOption("Keep this promise in chat", -1, continueIntoLlmChat: true, llmContinuationPrompt: "That morning tea with the Starlight Lantern was wonderful, Miyuki!", reactionEmotion: "happy", reactionGesture: "Wave"),
                            new StoryChoiceOption("Smile warmly", -1, reactionEmotion: "happy", reactionGesture: "Bow")
                        })
                },
                requiredBondLevel: 2,
                requiredRewardId: CircadianRoutineSchedule.RewardBondStarlightLantern));

            AddEpisode(new StoryEpisode(
                CircadianRoutineSchedule.BondEpisode2Id,
                "Starlit Balcony Confessions",
                StoryTriggerKind.BondMilestone,
                new[]
                {
                    new StoryBeat(
                        "Look how clear the night sky is tonight... I practiced a special Heart-Bow just to tell you how grateful I am for every moment we've shared.",
                        "今夜の星空、とても澄んでいますわね……これまでの日々に感謝をお伝えしたくて、特別なハートのお辞儀を練習していたのです。",
                        "happy",
                        "HeartBow",
                        cameraAngle: "Front Seated",
                        activity: "SeatedIdle",
                        choices: new[]
                        {
                            new StoryChoiceOption("Watch Miyuki's Heart-Bow", 1, reactionEmotion: "happy", reactionGesture: "HeartBow", unlockFlag: "flag_bond_ep2_heartbow"),
                            new StoryChoiceOption("Stay beside me under the stars", 1, reactionEmotion: "relaxed", reactionGesture: "Nod", unlockFlag: "flag_bond_ep2_stars")
                        }),
                    new StoryBeat(
                        "Hehe, my cheeks feel a little warm! No matter how busy tomorrow gets, I'll always cheer for you from right here.",
                        "ふふ、少し頬が熱くなってしまいましたわ。明日どれだけ忙しくても、私はずっとこの場所からあなたを応援しておりますからね。",
                        "happy",
                        "Seated_Chat_Listen",
                        cameraAngle: "Front Seated",
                        activity: "ChatListening",
                        choices: new[]
                        {
                            new StoryChoiceOption("Continue under the stars", -1, continueIntoLlmChat: true, llmContinuationPrompt: "Your Heart-Bow under the stars meant so much to me, Miyuki.", reactionEmotion: "happy", reactionGesture: "HeartBow"),
                            new StoryChoiceOption("Treasure this moment", -1, reactionEmotion: "happy", reactionGesture: "Peace")
                        })
                },
                requiredBondLevel: 4,
                requiredRewardId: CircadianRoutineSchedule.RewardBondHeartBowGesture));

            AddEpisode(new StoryEpisode(
                CircadianRoutineSchedule.BondEpisode3Id,
                "Midnight Study & Warm Hands",
                StoryTriggerKind.BondMilestone,
                new[]
                {
                    new StoryBeat(
                        "Midnight already... I pinned on our Velvet Starlight Ribbon so the desk feels extra cozy while we wrap up your late-night notes.",
                        "もう真夜中ですね……夜更かしのお供に、ベルベットの星リボンを着けてみましたの。机の上が少しでも温かくなれば嬉しいですわ。",
                        "relaxed",
                        "Seated_Chat_Listen",
                        cameraAngle: "Front Seated",
                        activity: "SeatedIdle",
                        choices: new[]
                        {
                            new StoryChoiceOption("Take a quiet breath together", 1, reactionEmotion: "relaxed", reactionGesture: "Nod", unlockFlag: "flag_bond_ep3_ribbon"),
                            new StoryChoiceOption("Compliment her velvet ribbon", 1, reactionEmotion: "happy", reactionGesture: "HeartBow", unlockFlag: "flag_bond_ep3_compliment")
                        }),
                    new StoryBeat(
                        "Warm tea, gentle lamp light, and your company—even the quietest midnight feels bright when we're together.",
                        "温かいお茶と柔らかなランプの灯り、そしてあなたのお側……静かな真夜中でも、ご一緒なら心が明るく灯りますわ。",
                        "happy",
                        "Seated_Idle_Breathe",
                        cameraAngle: "Front Seated",
                        activity: "SeatedIdle",
                        choices: new[]
                        {
                            new StoryChoiceOption("Chat softly into the night", -1, continueIntoLlmChat: true, llmContinuationPrompt: "Thanks for keeping my midnight study desk warm with your velvet ribbon, Miyuki.", reactionEmotion: "relaxed", reactionGesture: "Nod"),
                            new StoryChoiceOption("Wrap up peacefully", -1, reactionEmotion: "happy", reactionGesture: "Bow")
                        })
                },
                requiredBondLevel: 6,
                requiredRewardId: CircadianRoutineSchedule.RewardBondVelvetRibbonAccent));

            // Round 4 (#19 / C8) Additive Anniversary Milestone Episodes (strictly additive; Lv.1 defaults never locked!)
            AddEpisode(new StoryEpisode(
                JoyfulPascal.Desktop.Creative.LivingScrapbookService.EpisodeFirstWeekId,
                "First Week Together",
                StoryTriggerKind.AnniversaryMilestone,
                new[]
                {
                    new StoryBeat(
                        "One whole week together at our study desk—thank you for sharing every calm session with me!",
                        "一緒に過ごした最初の1週間、とても温かな思い出になりましたわ。",
                        "happy",
                        "Wave",
                        cameraAngle: "Front Seated",
                        activity: "SeatedIdle",
                        choices: new[]
                        {
                            new StoryChoiceOption("Launch next 3-Day Story Arc", -1, reactionEmotion: "happy", reactionGesture: "Peace", launchStoryArcId: ResearchWeekArcId),
                            new StoryChoiceOption("Celebrate in chat", -1, continueIntoLlmChat: true, llmContinuationPrompt: "Let's celebrate our First Week Together!", reactionEmotion: "happy", reactionGesture: "HeartBow")
                        },
                        stagePreset: "Cozy Study Desk",
                        soundscapeTrackId: JoyfulPascal.Desktop.Creative.LivingScrapbookService.NostalgiaTrackId)
                }));

            AddEpisode(new StoryEpisode(
                JoyfulPascal.Desktop.Creative.LivingScrapbookService.Episode30DayStreakId,
                "Thirty-Day Lantern Promise",
                StoryTriggerKind.AnniversaryMilestone,
                new[]
                {
                    new StoryBeat(
                        "Thirty steady days together under the balcony lanterns—your consistency brightens every evening.",
                        "30日間の大切な約束、星灯りの下でこれからも紡いでいきましょうね。",
                        "happy",
                        "HeartBow",
                        cameraAngle: "upper",
                        activity: null,
                        choices: new[]
                        {
                            new StoryChoiceOption("Launch next 3-Day Story Arc", -1, reactionEmotion: "happy", reactionGesture: "Peace", launchStoryArcId: ResearchWeekArcId),
                            new StoryChoiceOption("Share a toast in chat", -1, continueIntoLlmChat: true, llmContinuationPrompt: "We reached our 30-Day Lantern Promise!", reactionEmotion: "happy", reactionGesture: "Wave")
                        },
                        stagePreset: "Night Balcony",
                        soundscapeTrackId: JoyfulPascal.Desktop.Creative.LivingScrapbookService.NostalgiaTrackId)
                }));

            AddEpisode(new StoryEpisode(
                JoyfulPascal.Desktop.Creative.LivingScrapbookService.Episode100FocusHoursId,
                "Hundred-Hour Starlight Archive",
                StoryTriggerKind.AnniversaryMilestone,
                new[]
                {
                    new StoryBeat(
                        "One hundred focused hours logged in our Starlight Archive—what an inspiring journey!",
                        "100時間もの集中の記録、心から誇りに思いますわ！",
                        "happy",
                        "Peace",
                        cameraAngle: "upper",
                        activity: null,
                        choices: new[]
                        {
                            new StoryChoiceOption("Launch next 3-Day Story Arc", -1, reactionEmotion: "happy", reactionGesture: "Peace", launchStoryArcId: ResearchWeekArcId),
                            new StoryChoiceOption("Plan the next season in chat", -1, continueIntoLlmChat: true, llmContinuationPrompt: "We reached 100 focus hours! Let's plan what's next.", reactionEmotion: "happy", reactionGesture: "Nod")
                        },
                        stagePreset: "Modern Loft",
                        soundscapeTrackId: JoyfulPascal.Desktop.Creative.LivingScrapbookService.NostalgiaTrackId)
                }));

            AddEpisode(new StoryEpisode(
                JoyfulPascal.Desktop.Creative.LivingScrapbookService.EpisodeSeasonFinaleId,
                "Season Finale: Our Living Scrapbook",
                StoryTriggerKind.AnniversaryMilestone,
                new[]
                {
                    new StoryBeat(
                        "Welcome to our Season Finale—every curated page in our Living Scrapbook shines beside us today!",
                        "シーズンフィナーレへようこそ。大切な思い出のページを一緒に振り返りましょうね。",
                        "happy",
                        "HeartBow",
                        cameraAngle: "upper",
                        activity: null,
                        choices: new[]
                        {
                            new StoryChoiceOption("Launch next 3-Day Story Arc", -1, reactionEmotion: "happy", reactionGesture: "Peace", launchStoryArcId: ResearchWeekArcId),
                            new StoryChoiceOption("Reflect in chat", -1, continueIntoLlmChat: true, llmContinuationPrompt: "Let's reflect on our Season Finale scrapbook milestone!", reactionEmotion: "happy", reactionGesture: "Wave")
                        },
                        stagePreset: "Cafe Window",
                        soundscapeTrackId: JoyfulPascal.Desktop.Creative.LivingScrapbookService.NostalgiaTrackId)
                }));
        }

        private void AddEpisode(StoryEpisode ep)
        {
            _episodes.Add(ep);
            _episodeById[ep.EpisodeId] = ep;
        }
    }
}

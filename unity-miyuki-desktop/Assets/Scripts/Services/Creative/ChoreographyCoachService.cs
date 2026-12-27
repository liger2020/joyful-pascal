using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;

namespace JoyfulPascal.Desktop.Creative
{
    public readonly struct ChoreographyCoachLiveStatus
    {
        public readonly bool IsActive;
        public readonly string RoutineId;
        public readonly string RoutineDisplayName;
        public readonly float RemainingSeconds;
        public readonly float DurationSeconds;
        public readonly int TotalScore;
        public readonly int CurrentCombo;
        public readonly int MaxCombo;
        public readonly float LiveSimilarity01;
        public readonly float SessionAccuracy01;
        public readonly ChoreographyCoachJudgment LastJudgment;
        public readonly ChoreographyCoachLimbGroup WeakestLimb;
        public readonly string CoachingHint;
        public readonly int ScoredBeats;
        public readonly int PerfectCount;
        public readonly int GreatCount;
        public readonly int GoodCount;
        public readonly int MissCount;
        public readonly int LatencyOffsetMs;
        public readonly bool MirrorModeEnabled;
        public readonly bool WebcamStreaming;

        public ChoreographyCoachLiveStatus(
            bool isActive,
            string routineId,
            string routineDisplayName,
            float remainingSeconds,
            float durationSeconds,
            int totalScore,
            int currentCombo,
            int maxCombo,
            float liveSimilarity01,
            float sessionAccuracy01,
            ChoreographyCoachJudgment lastJudgment,
            ChoreographyCoachLimbGroup weakestLimb,
            string coachingHint,
            int scoredBeats,
            int perfectCount,
            int greatCount,
            int goodCount,
            int missCount,
            int latencyOffsetMs,
            bool mirrorModeEnabled,
            bool webcamStreaming)
        {
            IsActive = isActive;
            RoutineId = routineId ?? string.Empty;
            RoutineDisplayName = routineDisplayName ?? string.Empty;
            RemainingSeconds = Mathf.Max(0f, remainingSeconds);
            DurationSeconds = Mathf.Max(1f, durationSeconds);
            TotalScore = Math.Max(0, totalScore);
            CurrentCombo = Math.Max(0, currentCombo);
            MaxCombo = Math.Max(0, maxCombo);
            LiveSimilarity01 = Mathf.Clamp01(liveSimilarity01);
            SessionAccuracy01 = Mathf.Clamp01(sessionAccuracy01);
            LastJudgment = lastJudgment;
            WeakestLimb = weakestLimb;
            CoachingHint = coachingHint ?? string.Empty;
            ScoredBeats = Math.Max(0, scoredBeats);
            PerfectCount = Math.Max(0, perfectCount);
            GreatCount = Math.Max(0, greatCount);
            GoodCount = Math.Max(0, goodCount);
            MissCount = Math.Max(0, missCount);
            LatencyOffsetMs = latencyOffsetMs;
            MirrorModeEnabled = mirrorModeEnabled;
            WebcamStreaming = webcamStreaming;
        }
    }

    /// <summary>
    /// Roadmap #18 (C7) Live Webcam Choreography Coach &amp; Rhythm Showdown service.
    /// Runs strictly in RAM (zero raw webcam frames written to disk), compares the player's live
    /// smoothed webcam upper-body rotations against Miyuki's active reference choreography at beat
    /// accents (with user-calibratable latency offset [-250..+250 ms]), drives Rhythm Cheer stage
    /// VFX bursts + idol winks, awards Bond XP, and persists synced personal-best records.
    /// </summary>
    public sealed class ChoreographyCoachService : IDisposable
    {
        private readonly MiyukiUnityBridge _bridge;
        private readonly WebcamPoseMirrorService _webcamService;
        private readonly ICompanionStorage _storage;
        private readonly CompanionBondAndRoutineService _bondService;
        private readonly MiyukiSoundscapeMixer _soundscapeMixer;
        private readonly MiyukiStoryController _storyController;
        private readonly CompanionEventBus _eventBus;
        private readonly ISystemClock _clock;

        private readonly Dictionary<HumanBodyBones, Quaternion> _refPoseScratch = new Dictionary<HumanBodyBones, Quaternion>(16);
        private ChoreographyCoachStateDto _persistedState;

        private bool _isActive;
        private bool _isStartingAsync;
        private int _sessionGeneration;
        private CancellationTokenSource _startCts;
        private bool _startedWebcamForSession;
        private int _ownedWebcamSessionSeq = -1;
        private bool _startedDanceForSession;
        private string _activeRoutineId = MiyukiDanceController.CrystalIdolStepId;
        private string _activeRoutineDisplayName = "Crystal Idol Step";
        private float _sessionDurationSec = ChoreographyCoachEvaluator.DefaultSessionDurationSec;
        private float _sessionElapsedSec;
        private float _sessionRemainingSec;
        private bool _mirrorModeEnabled = true;

        private int _totalScore;
        private int _currentCombo;
        private int _maxCombo;
        private int _perfectCount;
        private int _greatCount;
        private int _goodCount;
        private int _missCount;
        private int _lastScoredBeatIndex = int.MinValue;
        private float _lastScoredBeatFloat = -999f;
        private float _liveSimilarity01;
        private ChoreographyCoachJudgment _lastJudgment = ChoreographyCoachJudgment.None;
        private ChoreographyCoachLimbGroup _weakestLimb = ChoreographyCoachLimbGroup.None;
        private string _coachingHint = "Press Start Showdown and dance along with Miyuki!";
        private float _fallbackBeatClock;
        private bool _disposed;

        public event Action<ChoreographyCoachBeatResult> OnBeatScored;
        public event Action<ChoreographyCoachSessionSummary> OnSessionCompleted;

        public bool IsActive => _isActive;
        public int LatencyOffsetMs => _persistedState != null ? _persistedState.latencyOffsetMs : 0;
        public bool MirrorModeEnabled
        {
            get => _mirrorModeEnabled;
            set => _mirrorModeEnabled = value;
        }
        public ChoreographyCoachStateDto PersistedState =>
            _persistedState != null ? _persistedState.Clone() : ChoreographyCoachStateDto.CreateDefault();

        public ChoreographyCoachService(
            MiyukiUnityBridge bridge,
            WebcamPoseMirrorService webcamService,
            ICompanionStorage storage,
            CompanionBondAndRoutineService bondService = null,
            MiyukiSoundscapeMixer soundscapeMixer = null,
            CompanionEventBus eventBus = null,
            ISystemClock clock = null,
            MiyukiStoryController storyController = null)
        {
            _bridge = bridge;
            _webcamService = webcamService;
            _storage = storage;
            _bondService = bondService;
            _soundscapeMixer = soundscapeMixer;
            _storyController = storyController;
            _eventBus = eventBus;
            _clock = clock ?? new SystemClock();
            _persistedState = _storage != null
                ? _storage.LoadChoreographyCoachState()
                : ChoreographyCoachStateDto.CreateDefault();

            if (_eventBus != null)
            {
                _eventBus.Subscribe<ChoreographyCoachStateUpdatedEvent>(HandleExternalStateUpdated);
            }
        }

        public void SetLatencyOffsetMs(int offsetMs)
        {
            if (_disposed) return;
            int clamped = ChoreographyCoachEvaluator.ClampLatencyOffsetMs(offsetMs);
            if (_persistedState == null) _persistedState = ChoreographyCoachStateDto.CreateDefault();
            if (_persistedState.latencyOffsetMs == clamped) return;

            _persistedState.latencyOffsetMs = clamped;
            _persistedState.updatedAtUtcMs = _clock.UtcNowMs;
            _storage?.SaveChoreographyCoachState(_persistedState);
            _eventBus?.Publish(new ChoreographyCoachStateUpdatedEvent(
                _persistedState.Clone(),
                $"Coach latency calibrated to {(clamped >= 0 ? "+" : "")}{clamped} ms.",
                isExternalSync: false));
        }

        public ChoreographyCoachRecordDto GetBestRecordForRoutine(string routineId)
        {
            if (_persistedState?.records == null || string.IsNullOrWhiteSpace(routineId)) return null;
            string clean = routineId.Trim();
            for (int i = 0; i < _persistedState.records.Count; i++)
            {
                ChoreographyCoachRecordDto rec = _persistedState.records[i];
                if (rec != null && string.Equals(rec.routineId, clean, StringComparison.OrdinalIgnoreCase))
                {
                    return rec.Clone();
                }
            }
            return null;
        }

        /// <summary>
        /// Async Showdown launcher for UI callers: awaits <see cref="WebcamPoseMirrorService.StartMirrorAsync"/>
        /// so <see cref="GpuVramBudgetScheduler"/> parks Slot-2 LLM cleanly BEFORE spawning the Python CUDA process.
        /// </summary>
        public async Task<bool> StartShowdownAsync(
            string routineId = null,
            float durationSeconds = ChoreographyCoachEvaluator.DefaultSessionDurationSec,
            bool startWebcamIfIdle = true,
            string webcamSource = "0",
            int webcamFps = 30,
            CancellationToken ct = default)
        {
            if (_disposed || _isStartingAsync) return false;
            if (!CanStartShowdown(out string blockedReason))
            {
                _coachingHint = blockedReason;
                return false;
            }

            if (_isActive)
            {
                StopShowdown(emitSummary: false);
            }

            _isStartingAsync = true;
            int myGen = ++_sessionGeneration;
            CancelStartCts();
            _startCts = new CancellationTokenSource();
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(_startCts.Token, ct);

            bool startedWebcam = false;
            int ownedSeq = -1;
            try
            {
                if (startWebcamIfIdle && _webcamService != null && !_webcamService.IsMirrorEnabled)
                {
                    startedWebcam = await _webcamService.StartMirrorAsync(webcamSource, webcamFps, ct: linkedCts.Token);
                    ownedSeq = startedWebcam ? _webcamService.ActiveMirrorSessionSeq : -1;
                }

                if (_disposed || myGen != _sessionGeneration || linkedCts.IsCancellationRequested || !CanStartShowdown(out _))
                {
                    if (startedWebcam && _webcamService != null && _webcamService.ActiveMirrorSessionSeq == ownedSeq)
                    {
                        _webcamService.StopMirror();
                    }
                    return false;
                }

                return ActivateShowdownSession(routineId, durationSeconds, startedWebcam, ownedSeq);
            }
            catch (OperationCanceledException)
            {
                if (startedWebcam && _webcamService != null && _webcamService.ActiveMirrorSessionSeq == ownedSeq)
                {
                    _webcamService.StopMirror();
                }
                return false;
            }
            finally
            {
                if (myGen == _sessionGeneration)
                {
                    _isStartingAsync = false;
                }
            }
        }

        /// <summary>
        /// Starts a Live Webcam Choreography Coach &amp; Rhythm Showdown session synchronously
        /// (preserving deterministic EditMode/PlayMode test compatibility).
        /// </summary>
        public bool StartShowdown(
            string routineId = null,
            float durationSeconds = ChoreographyCoachEvaluator.DefaultSessionDurationSec,
            bool startWebcamIfIdle = true,
            string webcamSource = "0",
            int webcamFps = 30)
        {
            if (_disposed) return false;
            if (!CanStartShowdown(out string blockedReason))
            {
                _coachingHint = blockedReason;
                return false;
            }

            if (_isActive)
            {
                StopShowdown(emitSummary: false);
            }

            _sessionGeneration++;
            CancelStartCts();
            _isStartingAsync = false;

            bool startedWebcam = false;
            int ownedSeq = -1;
            if (startWebcamIfIdle && _webcamService != null && !_webcamService.IsMirrorEnabled)
            {
                startedWebcam = _webcamService.StartMirror(webcamSource, webcamFps);
                ownedSeq = startedWebcam ? _webcamService.ActiveMirrorSessionSeq : -1;
            }

            return ActivateShowdownSession(routineId, durationSeconds, startedWebcam, ownedSeq);
        }

        private bool CanStartShowdown(out string blockedReason)
        {
            if (_bridge != null)
            {
                if (_bridge.IsAsmrHeadRestActive)
                {
                    blockedReason = "Exit ASMR Head-Rest before starting Choreography Showdown.";
                    return false;
                }
                if (_bridge.IsGroupDanceActive)
                {
                    blockedReason = "Exit Group Dance before starting solo Choreography Showdown.";
                    return false;
                }
                if (_bridge.IsDesktopOverlayMode)
                {
                    blockedReason = "Switch to Studio Mode to launch Choreography Showdown.";
                    return false;
                }
            }
            blockedReason = string.Empty;
            return true;
        }

        private static bool IsBuiltInRoutineId(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return false;
            for (int i = 0; i < MiyukiDanceController.BuiltInRoutineIds.Length; i++)
            {
                if (string.Equals(MiyukiDanceController.BuiltInRoutineIds[i], id, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private bool ActivateShowdownSession(
            string routineId,
            float durationSeconds,
            bool startedWebcam,
            int ownedWebcamSeq)
        {
            // Yield lower-priority/conflicting sessions cleanly before starting Showdown
            if (_webcamService != null && _webcamService.PracticeState.IsActive)
            {
                _webcamService.StopPractice();
            }
            if (_bridge != null && _bridge.IsRhythmCheerActive)
            {
                _bridge.StopRhythmCheerSession(emitSummary: false);
            }
            if (_storyController != null && _storyController.IsStoryActive)
            {
                _storyController.DismissStory();
            }

            _startedDanceForSession = false;
            _startedWebcamForSession = startedWebcam;
            _ownedWebcamSessionSeq = ownedWebcamSeq;

            MiyukiDanceController dance = _bridge?.DanceController;
            if (dance != null)
            {
                string requested = !string.IsNullOrWhiteSpace(routineId)
                    ? routineId.Trim()
                    : (dance.IsDanceActive && !string.IsNullOrWhiteSpace(dance.ActiveRoutineId)
                        ? dance.ActiveRoutineId
                        : MiyukiDanceController.CrystalIdolStepId);

                if (!dance.IsDanceActive)
                {
                    dance.EnterDanceMode(requested);
                    _startedDanceForSession = true;
                }
                else if (!string.IsNullOrWhiteSpace(routineId) &&
                         !string.Equals(dance.ActiveRoutineId, requested, StringComparison.OrdinalIgnoreCase) &&
                         IsBuiltInRoutineId(requested))
                {
                    dance.SelectBuiltInRoutine(requested, autoPlayMusic: true);
                }

                _activeRoutineId = !string.IsNullOrWhiteSpace(dance.ActiveRoutineId) ? dance.ActiveRoutineId : requested;
                _activeRoutineDisplayName = !string.IsNullOrWhiteSpace(dance.ActiveDisplayName) ? dance.ActiveDisplayName : _activeRoutineId;
            }
            else
            {
                _activeRoutineId = !string.IsNullOrWhiteSpace(routineId) ? routineId.Trim() : MiyukiDanceController.CrystalIdolStepId;
                _activeRoutineDisplayName = FormatBuiltInDisplayName(_activeRoutineId);
            }

            _sessionDurationSec = Mathf.Clamp(
                float.IsFinite(durationSeconds) ? durationSeconds : ChoreographyCoachEvaluator.DefaultSessionDurationSec,
                ChoreographyCoachEvaluator.MinSessionDurationSec,
                ChoreographyCoachEvaluator.MaxSessionDurationSec);
            _sessionElapsedSec = 0f;
            _sessionRemainingSec = _sessionDurationSec;
            _totalScore = 0;
            _currentCombo = 0;
            _maxCombo = 0;
            _perfectCount = 0;
            _greatCount = 0;
            _goodCount = 0;
            _missCount = 0;
            _lastScoredBeatIndex = int.MinValue;
            _lastScoredBeatFloat = -999f;
            _liveSimilarity01 = 0f;
            _lastJudgment = ChoreographyCoachJudgment.None;
            _weakestLimb = ChoreographyCoachLimbGroup.None;
            _coachingHint = "Dance with Miyuki! Match her arms and torso on each beat.";
            _fallbackBeatClock = 0f;
            _isActive = true;

            _eventBus?.Publish(new ChoreographyCoachStateUpdatedEvent(
                PersistedState,
                $"Showdown started: {_activeRoutineDisplayName}",
                isExternalSync: false));
            return true;
        }

        /// <summary>
        /// Stops the active Showdown session, releases ONLY the exact webcam Slot-3 session sequence
        /// started by this Showdown (never killing a user's unrelated .vrma recording),
        /// persists personal-best scores, and awards Bond XP if beats were scored.
        /// </summary>
        public ChoreographyCoachSessionSummary StopShowdown(bool emitSummary = true)
        {
            _sessionGeneration++;
            CancelStartCts();
            _isStartingAsync = false;

            bool wasActive = _isActive;
            _isActive = false;

            if (_startedWebcamForSession && _webcamService != null)
            {
                int expectedSeq = _ownedWebcamSessionSeq;
                _startedWebcamForSession = false;
                _ownedWebcamSessionSeq = -1;
                if (_webcamService.IsMirrorEnabled &&
                    expectedSeq >= 0 &&
                    _webcamService.ActiveMirrorSessionSeq == expectedSeq)
                {
                    _webcamService.StopMirror();
                }
            }
            else
            {
                _startedWebcamForSession = false;
                _ownedWebcamSessionSeq = -1;
            }

            if (_startedDanceForSession && _bridge?.DanceController != null && _bridge.DanceController.IsDanceActive)
            {
                _startedDanceForSession = false;
                _bridge.DanceController.ExitDanceMode();
            }
            else
            {
                _startedDanceForSession = false;
            }

            int totalBeats = _perfectCount + _greatCount + _goodCount + _missCount;
            float accuracy = ChoreographyCoachEvaluator.ComputeSessionAccuracy01(_perfectCount, _greatCount, _goodCount, _missCount);
            int bondXp = emitSummary
                ? ChoreographyCoachEvaluator.ComputeBondXpPayout(_totalScore, _maxCombo, accuracy, totalBeats)
                : 0;
            bool isNewBest = false;

            if (wasActive && emitSummary && totalBeats > 0)
            {
                isNewBest = PersistSessionOutcome(accuracy);
                if (bondXp > 0 && _bondService != null)
                {
                    _bondService.RecordInteraction("choreography_coach", xpOverride: bondXp);
                }
            }

            var summary = new ChoreographyCoachSessionSummary(
                routineId: _activeRoutineId,
                routineDisplayName: _activeRoutineDisplayName,
                totalScore: _totalScore,
                maxCombo: _maxCombo,
                accuracy01: accuracy,
                perfectCount: _perfectCount,
                greatCount: _greatCount,
                goodCount: _goodCount,
                missCount: _missCount,
                durationSeconds: _sessionElapsedSec,
                bondXpAwarded: bondXp,
                isNewPersonalBest: isNewBest);

            if (wasActive && emitSummary)
            {
                _coachingHint = totalBeats > 0
                    ? $"Showdown complete! Score {_totalScore} • {Mathf.RoundToInt(accuracy * 100f)}% • Max x{_maxCombo}"
                    : "Showdown stopped.";
                OnSessionCompleted?.Invoke(summary);
                _eventBus?.Publish(new ChoreographyCoachStateUpdatedEvent(
                    PersistedState,
                    _coachingHint,
                    isExternalSync: false));
            }
            return summary;
        }

        public void Tick(float dt)
        {
            if (_disposed || !_isActive) return;

            float safeDt = (float.IsFinite(dt) && dt > 0f) ? Mathf.Min(dt, 0.1f) : 0f;

            // Yield immediately if ASMR, Group Dance, Overlay, Story, or standalone Rhythm Cheer preempts Showdown
            if (_bridge != null && (_bridge.IsAsmrHeadRestActive || _bridge.IsGroupDanceActive || _bridge.IsDesktopOverlayMode || _bridge.IsRhythmCheerActive))
            {
                StopShowdown(emitSummary: false);
                return;
            }
            if (_storyController != null && _storyController.IsStoryActive)
            {
                StopShowdown(emitSummary: false);
                return;
            }
            MiyukiDanceController dance = _bridge?.DanceController;
            if (dance != null && !dance.IsDanceActive)
            {
                StopShowdown(emitSummary: (_perfectCount + _greatCount + _goodCount + _missCount) > 0);
                return;
            }
            if (_startedWebcamForSession && _webcamService != null &&
                (!_webcamService.IsMirrorEnabled || _webcamService.ActiveMirrorSessionSeq != _ownedWebcamSessionSeq))
            {
                _startedWebcamForSession = false;
                _ownedWebcamSessionSeq = -1;
            }

            _sessionElapsedSec += safeDt;
            _sessionRemainingSec = Mathf.Max(0f, _sessionRemainingSec - safeDt);

            float rawBeatFloat;
            float bpm;
            if (dance != null && dance.IsDanceActive)
            {
                rawBeatFloat = dance.CurrentBeatFloat;
                bpm = dance.EffectiveBpm;
                if (!string.IsNullOrWhiteSpace(dance.ActiveRoutineId))
                {
                    _activeRoutineId = dance.ActiveRoutineId;
                    _activeRoutineDisplayName = dance.ActiveDisplayName;
                }
            }
            else
            {
                bpm = MiyukiDanceController.BuiltInDanceAuthoringBpm;
                _fallbackBeatClock += safeDt * (bpm / 60f);
                rawBeatFloat = _fallbackBeatClock;
            }

            float effectiveBeatFloat = ChoreographyCoachEvaluator.ApplyLatencyOffsetToBeat(
                rawBeatFloat, bpm, LatencyOffsetMs);

            // Sample live RAM-only webcam pose (zero disk writes) and Miyuki's current reference pose
            LivePoseFrame userPose = null;
            bool hasUserPose = _webcamService != null &&
                _webcamService.TryPeekLatestSmoothedPose(out userPose, applyMirror: _mirrorModeEnabled) &&
                userPose != null &&
                userPose.BoneLocalRotations != null &&
                userPose.BoneLocalRotations.Count > 0;

            bool hasRefPose = dance != null
                ? dance.TryCopyReferenceNormalizedRotations(_refPoseScratch)
                : SampleFallbackRefPose(Mathf.FloorToInt(effectiveBeatFloat));

            if (hasUserPose && hasRefPose)
            {
                ChoreographyPoseScoreResult liveEval = ChoreographyCoachEvaluator.EvaluateUpperBodyPose(
                    userPose.BoneLocalRotations, _refPoseScratch);
                _liveSimilarity01 = liveEval.Similarity01;

                // Score cleanly once per integer beat accent (handling loop wrap-around safely)
                int beatIdx = Mathf.FloorToInt(effectiveBeatFloat);
                bool beatWrapped = effectiveBeatFloat < _lastScoredBeatFloat - 0.5f;
                if (beatIdx >= 1 && (beatIdx != _lastScoredBeatIndex || beatWrapped))
                {
                    EvaluateBeatPose(beatIdx, effectiveBeatFloat, userPose.BoneLocalRotations, _refPoseScratch);
                }
            }
            else if (!hasUserPose)
            {
                _liveSimilarity01 = 0f;
                if (_lastJudgment == ChoreographyCoachJudgment.None)
                {
                    _coachingHint = "Step into webcam view so Miyuki can score your moves!";
                }
            }

            if (_sessionRemainingSec <= 0f)
            {
                StopShowdown(emitSummary: true);
            }
        }

        /// <summary>
        /// Deterministic beat evaluation entrypoint (also callable directly from unit/PlayMode tests
        /// with injected poses without needing a live USB camera).
        /// </summary>
        public ChoreographyCoachBeatResult EvaluateBeatPose(
            int beatIndex,
            float effectiveBeatFloat,
            IReadOnlyDictionary<HumanBodyBones, Quaternion> userBones,
            IReadOnlyDictionary<HumanBodyBones, Quaternion> refBones = null)
        {
            IReadOnlyDictionary<HumanBodyBones, Quaternion> targetRef = refBones;
            if (targetRef == null)
            {
                MiyukiDanceController dance = _bridge?.DanceController;
                if (dance == null || !dance.TryCopyReferenceNormalizedRotations(_refPoseScratch))
                {
                    ChoreographyCoachEvaluator.SampleBuiltInBeatReferencePose(_activeRoutineId, beatIndex, _refPoseScratch);
                }
                targetRef = _refPoseScratch;
            }

            ChoreographyPoseScoreResult score = ChoreographyCoachEvaluator.EvaluateUpperBodyPose(userBones, targetRef);
            _lastScoredBeatIndex = beatIndex;
            _lastScoredBeatFloat = effectiveBeatFloat;
            _liveSimilarity01 = score.Similarity01;
            _lastJudgment = score.Judgment;
            _weakestLimb = score.WeakestLimb;
            _coachingHint = score.CoachingHint;

            switch (score.Judgment)
            {
                case ChoreographyCoachJudgment.Perfect:
                    _perfectCount++;
                    _currentCombo++;
                    break;
                case ChoreographyCoachJudgment.Great:
                    _greatCount++;
                    _currentCombo++;
                    break;
                case ChoreographyCoachJudgment.Good:
                    _goodCount++;
                    _currentCombo++;
                    break;
                default:
                    _missCount++;
                    _currentCombo = 0;
                    break;
            }

            if (_currentCombo > _maxCombo) _maxCombo = _currentCombo;
            int scoreDelta = ChoreographyCoachEvaluator.ComputeScoreDelta(score.Judgment, _currentCombo);
            _totalScore += scoreDelta;
            int milestoneTier = ChoreographyCoachEvaluator.ResolveComboMilestoneTier(_currentCombo);
            float sessionAcc = ChoreographyCoachEvaluator.ComputeSessionAccuracy01(_perfectCount, _greatCount, _goodCount, _missCount);

            if (_bridge?.RhythmCheerController != null && score.Judgment != ChoreographyCoachJudgment.Miss)
            {
                _bridge.RhythmCheerController.TriggerExternalCoachFeedback(
                    ChoreographyCoachEvaluator.ToRhythmHitJudgment(score.Judgment),
                    _currentCombo,
                    _bridge.AvatarRoot != null ? _bridge.AvatarRoot.transform : null);
            }

            var beatResult = new ChoreographyCoachBeatResult(
                beatIndex: beatIndex,
                poseScore: score,
                scoreDelta: scoreDelta,
                totalScore: _totalScore,
                currentCombo: _currentCombo,
                maxCombo: _maxCombo,
                sessionAccuracy01: sessionAcc,
                comboMilestoneTier: milestoneTier);

            OnBeatScored?.Invoke(beatResult);
            return beatResult;
        }

        public ChoreographyCoachLiveStatus GetLiveStatus()
        {
            int totalBeats = _perfectCount + _greatCount + _goodCount + _missCount;
            float sessionAcc = totalBeats > 0
                ? ChoreographyCoachEvaluator.ComputeSessionAccuracy01(_perfectCount, _greatCount, _goodCount, _missCount)
                : _liveSimilarity01;
            return new ChoreographyCoachLiveStatus(
                isActive: _isActive,
                routineId: _activeRoutineId,
                routineDisplayName: _activeRoutineDisplayName,
                remainingSeconds: _sessionRemainingSec,
                durationSeconds: _sessionDurationSec,
                totalScore: _totalScore,
                currentCombo: _currentCombo,
                maxCombo: _maxCombo,
                liveSimilarity01: _liveSimilarity01,
                sessionAccuracy01: sessionAcc,
                lastJudgment: _lastJudgment,
                weakestLimb: _weakestLimb,
                coachingHint: _coachingHint,
                scoredBeats: totalBeats,
                perfectCount: _perfectCount,
                greatCount: _greatCount,
                goodCount: _goodCount,
                missCount: _missCount,
                latencyOffsetMs: LatencyOffsetMs,
                mirrorModeEnabled: _mirrorModeEnabled,
                webcamStreaming: _webcamService != null && _webcamService.IsMirrorEnabled);
        }

        private bool SampleFallbackRefPose(int beatIndex)
        {
            ChoreographyCoachEvaluator.SampleBuiltInBeatReferencePose(_activeRoutineId, beatIndex, _refPoseScratch);
            return _refPoseScratch.Count > 0;
        }

        private bool PersistSessionOutcome(float accuracy01)
        {
            long nowMs = _clock.UtcNowMs;
            if (_persistedState == null) _persistedState = ChoreographyCoachStateDto.CreateDefault();

            _persistedState.totalSessionsCompleted = Math.Min(1_000_000, _persistedState.totalSessionsCompleted + 1);
            _persistedState.totalPerfectBeats = Math.Min(10_000_000, _persistedState.totalPerfectBeats + _perfectCount);
            _persistedState.updatedAtUtcMs = nowMs;

            ChoreographyCoachRecordDto existing = null;
            for (int i = 0; i < _persistedState.records.Count; i++)
            {
                ChoreographyCoachRecordDto rec = _persistedState.records[i];
                if (rec != null && string.Equals(rec.routineId, _activeRoutineId, StringComparison.OrdinalIgnoreCase))
                {
                    existing = rec;
                    break;
                }
            }

            bool isNewBest;
            if (existing == null)
            {
                isNewBest = _totalScore > 0;
                _persistedState.records.Add(new ChoreographyCoachRecordDto
                {
                    routineId = _activeRoutineId,
                    routineDisplayName = _activeRoutineDisplayName,
                    bestScore = _totalScore,
                    bestAccuracy01 = accuracy01,
                    bestMaxCombo = _maxCombo,
                    sessionsCompleted = 1,
                    lastPlayedAtUtcMs = nowMs,
                    updatedAtUtcMs = nowMs
                });
            }
            else
            {
                isNewBest = _totalScore > existing.bestScore;
                existing.routineDisplayName = _activeRoutineDisplayName;
                if (_totalScore > existing.bestScore) existing.bestScore = _totalScore;
                if (accuracy01 > existing.bestAccuracy01) existing.bestAccuracy01 = accuracy01;
                if (_maxCombo > existing.bestMaxCombo) existing.bestMaxCombo = _maxCombo;
                existing.sessionsCompleted = Math.Min(1_000_000, existing.sessionsCompleted + 1);
                existing.lastPlayedAtUtcMs = nowMs;
                existing.updatedAtUtcMs = nowMs;
            }

            _persistedState = CompanionBackupSerializer.SanitizeChoreographyCoachState(_persistedState);
            _storage?.SaveChoreographyCoachState(_persistedState);
            return isNewBest;
        }

        private void HandleExternalStateUpdated(ChoreographyCoachStateUpdatedEvent evt)
        {
            if (_disposed || !evt.IsExternalSync || evt.State == null) return;
            _persistedState = CompanionBackupSerializer.SanitizeChoreographyCoachState(evt.State);
        }

        private static string FormatBuiltInDisplayName(string routineId)
        {
            if (string.Equals(routineId, MiyukiDanceController.CozyPopGrooveId, StringComparison.OrdinalIgnoreCase)) return "Cozy Pop Groove";
            if (string.Equals(routineId, MiyukiDanceController.MellowSwayId, StringComparison.OrdinalIgnoreCase)) return "Mellow Sway";
            if (string.Equals(routineId, MiyukiDanceController.CrystalIdolStepId, StringComparison.OrdinalIgnoreCase)) return "Crystal Idol Step";
            return routineId;
        }

        private void CancelStartCts()
        {
            CancellationTokenSource existing = _startCts;
            _startCts = null;
            if (existing == null) return;
            try { existing.Cancel(); } catch (ObjectDisposedException) { }
            try { existing.Dispose(); } catch (ObjectDisposedException) { }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _sessionGeneration++;
            CancelStartCts();
            if (_isActive)
            {
                StopShowdown(emitSummary: false);
            }
            if (_eventBus != null)
            {
                _eventBus.Unsubscribe<ChoreographyCoachStateUpdatedEvent>(HandleExternalStateUpdated);
            }
        }
    }
}

using System;
using System.Collections.Generic;
using UniVRM10;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    public enum RhythmHitJudgment
    {
        None = 0,
        Perfect = 1,
        Great = 2,
        Good = 3,
        Miss = 4
    }

    public readonly struct RhythmCheerTapResult
    {
        public readonly RhythmHitJudgment Judgment;
        public readonly float ErrorMs;
        public readonly int ScoreDelta;
        public readonly int TotalScore;
        public readonly int CurrentCombo;
        public readonly int MaxCombo;
        public readonly float Accuracy01;
        public readonly int ComboMilestoneTier; // 0 = none, 1 = 5+, 2 = 10+, 3 = 20+
        public readonly bool IgnoredDuplicateBeat;

        public RhythmCheerTapResult(
            RhythmHitJudgment judgment,
            float errorMs,
            int scoreDelta,
            int totalScore,
            int currentCombo,
            int maxCombo,
            float accuracy01,
            int comboMilestoneTier,
            bool ignoredDuplicateBeat = false)
        {
            Judgment = judgment;
            ErrorMs = errorMs;
            ScoreDelta = scoreDelta;
            TotalScore = totalScore;
            CurrentCombo = currentCombo;
            MaxCombo = maxCombo;
            Accuracy01 = Mathf.Clamp01(accuracy01);
            ComboMilestoneTier = comboMilestoneTier;
            IgnoredDuplicateBeat = ignoredDuplicateBeat;
        }
    }

    public readonly struct RhythmCheerSessionSummary
    {
        public readonly int TotalScore;
        public readonly int MaxCombo;
        public readonly float Accuracy01;
        public readonly int PerfectCount;
        public readonly int GreatCount;
        public readonly int GoodCount;
        public readonly int MissCount;
        public readonly float DurationSeconds;
        public readonly int BondXpAwarded;

        public RhythmCheerSessionSummary(
            int totalScore,
            int maxCombo,
            float accuracy01,
            int perfectCount,
            int greatCount,
            int goodCount,
            int missCount,
            float durationSeconds,
            int bondXpAwarded)
        {
            TotalScore = totalScore;
            MaxCombo = maxCombo;
            Accuracy01 = Mathf.Clamp01(accuracy01);
            PerfectCount = perfectCount;
            GreatCount = greatCount;
            GoodCount = goodCount;
            MissCount = missCount;
            DurationSeconds = durationSeconds;
            BondXpAwarded = bondXpAwarded;
        }
    }

    /// <summary>
    /// Live Rhythm / Glowstick Cheer-Along controller layered cleanly over <see cref="MiyukiDanceController"/>
    /// (reading audio-locked <see cref="MiyukiDanceController.CurrentBeatFloat"/> and <see cref="MiyukiDanceController.EffectiveBpm"/>)
    /// or an injected external singing beat clock. Evaluates beat timing against exact millisecond windows
    /// (Perfect &lt;= 65ms, Great &lt;= 130ms, Good &lt;= 200ms, Miss &gt; 200ms), drives 5/10/20+ combo winks,
    /// foot-safe upper-body idol cheer flourishes, additive stage glowstick sparkle bursts, and Bond XP payout.
    /// </summary>
    public sealed class MiyukiRhythmCheerController : IDisposable
    {
        public const float PerfectWindowMs = 65f;
        public const float GreatWindowMs = 130f;
        public const float GoodWindowMs = 200f;

        public const float MinSessionDurationSeconds = 30f;
        public const float MaxSessionDurationSeconds = 90f;
        public const float DefaultSessionDurationSeconds = 60f;

        public const int ComboTier1Threshold = 5;
        public const int ComboTier2Threshold = 10;
        public const int ComboTier3Threshold = 20;

        private const int SparklePoolCount = 24;
        private const int GlowstickArcCount = 4;

        private static readonly int ShaderIdBaseColor = Shader.PropertyToID("_BaseColor");
        private static readonly int ShaderIdColor = Shader.PropertyToID("_Color");
        private static readonly int ShaderIdEmissionColor = Shader.PropertyToID("_EmissionColor");

        private readonly List<UnityEngine.Object> _ownedAssets = new List<UnityEngine.Object>(64);
        private readonly Transform[] _sparkleNodes = new Transform[SparklePoolCount];
        private readonly Material[] _sparkleMats = new Material[SparklePoolCount];
        private readonly Vector3[] _sparkleBaseDirs = new Vector3[SparklePoolCount];
        private readonly float[] _sparkleSpeeds = new float[SparklePoolCount];
        private readonly Color[] _sparkleColors = new Color[SparklePoolCount];
        private readonly Transform[] _glowstickArcs = new Transform[GlowstickArcCount];
        private readonly Material[] _glowstickMats = new Material[GlowstickArcCount];

        private GameObject _vfxRoot;
        private Texture2D _sparkleTex;

        private Func<(bool Active, float BeatFloat, float Bpm)> _externalClockProvider;
        private MiyukiDanceController _boundDanceController;
        private MiyukiBackdropController _boundBackdropController;

        private bool _isActive;
        private float _sessionDurationSec = DefaultSessionDurationSeconds;
        private float _sessionRemainingSec;
        private float _sessionElapsedSec;
        private float _fallbackBpm = 120f;
        private float _fallbackBeatClockSec;
        private float _lastSampledBeatFloat;
        private float _lastSampledBpm = 120f;

        private int _score;
        private int _currentCombo;
        private int _maxCombo;
        private int _perfectCount;
        private int _greatCount;
        private int _goodCount;
        private int _missCount;
        private int _lastScoredBeatIndex = int.MinValue;
        private float _lastScoredBeatFloat = -999f;
        private RhythmHitJudgment _lastJudgment = RhythmHitJudgment.None;
        private float _lastErrorMs;
        private float _judgmentDisplayAgeSec = 99f;

        // Combo visual & animation reaction envelopes
        private float _winkRemainingSec;
        private float _winkDurationSec = 0.42f;
        private float _cheerFlourishRemainingSec;
        private float _cheerFlourishDurationSec = 0.75f;
        private int _activeComboTier;
        private float _burstElapsedSec = -1f;
        private float _burstDurationSec = 0.85f;
        private float _burstIntensity01;
        private Vector3 _burstOriginWorld = new Vector3(0f, 1.15f, 0.2f);
        private int _totalVfxBurstsTriggered;
        private int _totalWinksTriggered;
        private int _totalFlourishesTriggered;
        private TactileFacialOverlay _currentFacialOverlay;
        private bool _disposed;

        public event Action<RhythmCheerTapResult> OnBeatJudged;
        public event Action<int, int> OnComboMilestoneReached; // (combo, tier 1..3)
        public event Action<RhythmCheerSessionSummary> OnSessionCompleted;

        public bool IsActive => _isActive;
        public float SessionDurationSeconds => _sessionDurationSec;
        public float RemainingSeconds => _sessionRemainingSec;
        public float ElapsedSeconds => _sessionElapsedSec;
        public float CurrentBeatFloat => _lastSampledBeatFloat;
        public float ActiveBpm => _lastSampledBpm;
        public int Score => _score;
        public int CurrentCombo => _currentCombo;
        public int MaxCombo => _maxCombo;
        public int PerfectCount => _perfectCount;
        public int GreatCount => _greatCount;
        public int GoodCount => _goodCount;
        public int MissCount => _missCount;
        public int TotalJudgedCount => _perfectCount + _greatCount + _goodCount + _missCount;
        public float Accuracy01 => ComputeAccuracy01(_perfectCount, _greatCount, _goodCount, _missCount);
        public RhythmHitJudgment LastJudgment => _lastJudgment;
        public float LastErrorMs => _lastErrorMs;
        public float JudgmentDisplayAgeSeconds => _judgmentDisplayAgeSec;
        public int ActiveComboTier => _activeComboTier;
        public float CurrentWinkWeight => _winkRemainingSec > 0f && _winkDurationSec > 1e-4f
            ? Mathf.Sin(Mathf.Clamp01(1f - (_winkRemainingSec / _winkDurationSec)) * Mathf.PI) * 0.92f
            : 0f;
        public float CurrentCheerFlourishWeight => _cheerFlourishRemainingSec > 0f && _cheerFlourishDurationSec > 1e-4f
            ? Mathf.Sin(Mathf.Clamp01(1f - (_cheerFlourishRemainingSec / _cheerFlourishDurationSec)) * Mathf.PI)
            : 0f;
        public bool IsVfxBurstActive => _burstElapsedSec >= 0f && _burstElapsedSec < _burstDurationSec;
        public int TotalVfxBurstsTriggered => _totalVfxBurstsTriggered;
        public int TotalWinksTriggered => _totalWinksTriggered;
        public int TotalFlourishesTriggered => _totalFlourishesTriggered;
        public TactileFacialOverlay CurrentFacialOverlay => _currentFacialOverlay;

        public void BindControllers(MiyukiDanceController danceController, MiyukiBackdropController backdropController)
        {
            _boundDanceController = danceController;
            _boundBackdropController = backdropController;
        }

        public void BindExternalClockProvider(Func<(bool Active, float BeatFloat, float Bpm)> provider)
        {
            _externalClockProvider = provider;
        }

        public void StartSession(float durationSeconds = DefaultSessionDurationSeconds, float fallbackBpm = 120f)
        {
            if (_disposed) return;

            float safeDur = float.IsFinite(durationSeconds)
                ? Mathf.Clamp(durationSeconds, MinSessionDurationSeconds, MaxSessionDurationSeconds)
                : DefaultSessionDurationSeconds;
            _fallbackBpm = float.IsFinite(fallbackBpm) ? Mathf.Clamp(fallbackBpm, 60f, 200f) : 120f;

            _isActive = true;
            _sessionDurationSec = safeDur;
            _sessionRemainingSec = safeDur;
            _sessionElapsedSec = 0f;
            _fallbackBeatClockSec = 0f;

            _score = 0;
            _currentCombo = 0;
            _maxCombo = 0;
            _perfectCount = 0;
            _greatCount = 0;
            _goodCount = 0;
            _missCount = 0;
            _lastScoredBeatIndex = int.MinValue;
            _lastScoredBeatFloat = -999f;
            _lastJudgment = RhythmHitJudgment.None;
            _lastErrorMs = 0f;
            _judgmentDisplayAgeSec = 99f;

            _winkRemainingSec = 0f;
            _cheerFlourishRemainingSec = 0f;
            _activeComboTier = 0;
            _burstElapsedSec = -1f;
            _currentFacialOverlay = default;

            SampleActiveClock(out _lastSampledBeatFloat, out _lastSampledBpm);
        }

        public RhythmCheerSessionSummary StopSession(bool emitSummary = true)
        {
            RhythmCheerSessionSummary summary = BuildSummary();
            bool wasActive = _isActive;
            _isActive = false;
            _winkRemainingSec = 0f;
            _cheerFlourishRemainingSec = 0f;
            _activeComboTier = 0;
            _burstElapsedSec = -1f;
            _currentFacialOverlay = default;
            if (_vfxRoot != null) _vfxRoot.SetActive(false);

            if (wasActive && emitSummary)
            {
                OnSessionCompleted?.Invoke(summary);
            }
            return summary;
        }

        public void NotifyBlockedByActivity()
        {
            if (_isActive || _burstElapsedSec >= 0f || _winkRemainingSec > 0f)
            {
                StopSession(emitSummary: false);
            }
        }

        /// <summary>
        /// Pure static classifier mapping absolute timing error (ms) against the nearest integer beat
        /// into <see cref="RhythmHitJudgment"/>.
        /// </summary>
        public static RhythmHitJudgment ClassifyTimingErrorMs(float absErrorMs)
        {
            if (!float.IsFinite(absErrorMs)) return RhythmHitJudgment.Miss;
            float err = Mathf.Abs(absErrorMs);
            if (err <= PerfectWindowMs) return RhythmHitJudgment.Perfect;
            if (err <= GreatWindowMs) return RhythmHitJudgment.Great;
            if (err <= GoodWindowMs) return RhythmHitJudgment.Good;
            return RhythmHitJudgment.Miss;
        }

        public static int ResolveComboMilestoneTier(int combo)
        {
            if (combo >= ComboTier3Threshold) return 3;
            if (combo >= ComboTier2Threshold) return 2;
            if (combo >= ComboTier1Threshold) return 1;
            return 0;
        }

        public static float ComputeAccuracy01(int perfect, int great, int good, int miss)
        {
            int total = perfect + great + good + miss;
            if (total <= 0) return 1f;
            float weighted = perfect * 1.0f + great * 0.75f + good * 0.45f;
            return Mathf.Clamp01(weighted / total);
        }

        public static int ComputeBondXpPayout(int totalScore, int maxCombo, float accuracy01, int totalHits)
        {
            if (totalHits <= 0) return 0;
            int baseXp = 10;
            int comboBonus = maxCombo >= ComboTier3Threshold ? 16 : (maxCombo >= ComboTier2Threshold ? 10 : (maxCombo >= ComboTier1Threshold ? 5 : 0));
            int accBonus = Mathf.RoundToInt(Mathf.Clamp01(accuracy01) * 12f);
            int scoreBonus = Mathf.Clamp(totalScore / 800, 0, 7);
            return Mathf.Clamp(baseXp + comboBonus + accBonus + scoreBonus, 10, 45);
        }

        /// <summary>
        /// Evaluates a user Spacebar/tap cheer input against the nearest integer beat of the active
        /// audio-locked dance or singing clock (or explicit test overrides).
        /// </summary>
        public RhythmCheerTapResult EvaluateBeatTap(
            float? beatFloatOverride = null,
            float? bpmOverride = null,
            Transform avatarRoot = null)
        {
            if (!_isActive)
            {
                return new RhythmCheerTapResult(RhythmHitJudgment.None, 0f, 0, _score, _currentCombo, _maxCombo, Accuracy01, _activeComboTier);
            }

            float beatFloat;
            float bpm;
            if (beatFloatOverride.HasValue)
            {
                beatFloat = float.IsFinite(beatFloatOverride.Value) ? Mathf.Max(0f, beatFloatOverride.Value) : 0f;
                bpm = bpmOverride.HasValue && float.IsFinite(bpmOverride.Value)
                    ? Mathf.Clamp(bpmOverride.Value, 60f, 200f)
                    : _lastSampledBpm;
                _lastSampledBeatFloat = beatFloat;
                _lastSampledBpm = bpm;
            }
            else
            {
                SampleActiveClock(out beatFloat, out bpm);
                if (bpmOverride.HasValue && float.IsFinite(bpmOverride.Value))
                {
                    bpm = Mathf.Clamp(bpmOverride.Value, 60f, 200f);
                }
            }

            int nearestBeat = Mathf.RoundToInt(beatFloat);
            // Prevent double-scoring the same integer beat during forward playback (even across early+late taps),
            // while still permitting scoring when an audio loop wraps back around.
            if (!beatFloatOverride.HasValue &&
                nearestBeat == _lastScoredBeatIndex &&
                beatFloat >= _lastScoredBeatFloat - 0.5f)
            {
                return new RhythmCheerTapResult(
                    _lastJudgment,
                    _lastErrorMs,
                    0,
                    _score,
                    _currentCombo,
                    _maxCombo,
                    Accuracy01,
                    _activeComboTier,
                    ignoredDuplicateBeat: true);
            }

            float beatDelta = Mathf.Abs(beatFloat - nearestBeat);
            float secPerBeat = 60f / Mathf.Clamp(bpm, 60f, 200f);
            float errorMs = beatDelta * secPerBeat * 1000f;
            RhythmHitJudgment judgment = ClassifyTimingErrorMs(errorMs);

            _lastScoredBeatIndex = nearestBeat;
            _lastScoredBeatFloat = beatFloat;
            _lastJudgment = judgment;
            _lastErrorMs = errorMs;
            _judgmentDisplayAgeSec = 0f;

            int scoreDelta = 0;
            int prevTier = _activeComboTier;

            switch (judgment)
            {
                case RhythmHitJudgment.Perfect:
                    _perfectCount++;
                    _currentCombo++;
                    scoreDelta = Mathf.RoundToInt(100f * (1f + Mathf.Min(_currentCombo, 30) * 0.05f));
                    break;
                case RhythmHitJudgment.Great:
                    _greatCount++;
                    _currentCombo++;
                    scoreDelta = Mathf.RoundToInt(70f * (1f + Mathf.Min(_currentCombo, 30) * 0.04f));
                    break;
                case RhythmHitJudgment.Good:
                    _goodCount++;
                    _currentCombo++;
                    scoreDelta = 40;
                    break;
                default:
                    _missCount++;
                    _currentCombo = 0;
                    break;
            }

            _score += scoreDelta;
            if (_currentCombo > _maxCombo) _maxCombo = _currentCombo;

            int newTier = ResolveComboMilestoneTier(_currentCombo);
            _activeComboTier = newTier;

            bool crossedMilestone =
                _currentCombo == ComboTier1Threshold ||
                _currentCombo == ComboTier2Threshold ||
                _currentCombo == ComboTier3Threshold ||
                (_currentCombo > ComboTier3Threshold && _currentCombo % 10 == 0);

            if (crossedMilestone && newTier > 0)
            {
                TriggerComboReaction(newTier, avatarRoot);
                OnComboMilestoneReached?.Invoke(_currentCombo, newTier);
            }
            else if (judgment == RhythmHitJudgment.Perfect)
            {
                // Crisp subtle cheer burst & wink on sustained streaks
                float intensity = newTier >= 3 ? 0.95f : (newTier >= 2 ? 0.72f : (newTier >= 1 ? 0.52f : 0.36f));
                TriggerStageVfxBurst(intensity, Mathf.Max(1, newTier), avatarRoot);
                if (newTier >= 1 && _winkRemainingSec <= 0.02f)
                {
                    TriggerWink(0.38f);
                }
                if (newTier >= 2 && _cheerFlourishRemainingSec <= 0.02f)
                {
                    TriggerCheerFlourish(0.62f);
                }
            }
            else if (judgment == RhythmHitJudgment.Great && newTier >= 2)
            {
                TriggerStageVfxBurst(0.55f, newTier, avatarRoot);
            }

            UpdateFacialOverlay();

            var result = new RhythmCheerTapResult(
                judgment,
                errorMs,
                scoreDelta,
                _score,
                _currentCombo,
                _maxCombo,
                Accuracy01,
                newTier);

            OnBeatJudged?.Invoke(result);
            return result;
        }

        /// <summary>
        /// Advances session countdown, beat clock tracking, reaction envelopes, and additive stage sparkle VFX.
        /// Call from LateUpdate (after Dance pose) or service tick.
        /// </summary>
        public void Step(
            float dt,
            Transform avatarRoot,
            MiyukiAvatarPoseCompositor poseCompositor,
            Animator animator,
            Vrm10Instance vrmInstance,
            bool isDanceActive,
            bool isAsmrHeadRest,
            Camera viewCamera = null)
        {
            float safeDt = Mathf.Clamp(dt, 0f, 0.1f);
            if (isAsmrHeadRest)
            {
                NotifyBlockedByActivity();
                return;
            }

            if (!_isActive)
            {
                bool hasExternalFx = _burstElapsedSec >= 0f || _winkRemainingSec > 0f || _cheerFlourishRemainingSec > 0f;
                if (!hasExternalFx)
                {
                    if (_vfxRoot != null && _vfxRoot.activeSelf) _vfxRoot.SetActive(false);
                    return;
                }
                _sessionElapsedSec += safeDt;
                _judgmentDisplayAgeSec += safeDt;
                if (_winkRemainingSec > 0f) _winkRemainingSec = Mathf.Max(0f, _winkRemainingSec - safeDt);
                if (_cheerFlourishRemainingSec > 0f) _cheerFlourishRemainingSec = Mathf.Max(0f, _cheerFlourishRemainingSec - safeDt);
                UpdateFacialOverlay();
                float extFlourishW = CurrentCheerFlourishWeight;
                if (extFlourishW > 0.005f && avatarRoot != null && poseCompositor != null)
                {
                    ApplyFootSafeIdolCheerFlourish(avatarRoot, poseCompositor, animator, vrmInstance, extFlourishW, isDanceActive);
                }
                StepStageVfxBurst(safeDt, avatarRoot, viewCamera);
                return;
            }

            _sessionElapsedSec += safeDt;
            _sessionRemainingSec = Mathf.Max(0f, _sessionRemainingSec - safeDt);
            _judgmentDisplayAgeSec += safeDt;
            _fallbackBeatClockSec += safeDt * (_fallbackBpm / 60f);

            SampleActiveClock(out _lastSampledBeatFloat, out _lastSampledBpm);

            if (_winkRemainingSec > 0f) _winkRemainingSec = Mathf.Max(0f, _winkRemainingSec - safeDt);
            if (_cheerFlourishRemainingSec > 0f) _cheerFlourishRemainingSec = Mathf.Max(0f, _cheerFlourishRemainingSec - safeDt);

            UpdateFacialOverlay();

            // Layer foot-safe upper-body idol cheer flourish over Dance or Singing pose without altering hips/legs/feet.
            float flourishW = CurrentCheerFlourishWeight;
            if (flourishW > 0.005f && avatarRoot != null && poseCompositor != null)
            {
                ApplyFootSafeIdolCheerFlourish(avatarRoot, poseCompositor, animator, vrmInstance, flourishW, isDanceActive);
            }

            StepStageVfxBurst(safeDt, avatarRoot, viewCamera);

            if (_sessionRemainingSec <= 0f)
            {
                StopSession(emitSummary: true);
            }
        }

        /// <summary>
        /// Applies active Rhythm Cheer joyful wink &amp; excited blush/smile additively onto either Dance
        /// or Singing facial state WITHOUT clearing active singing visemes or gaze.
        /// </summary>
        public void ApplyDanceFacialOverlay(
            MiyukiFacialExpressionController expressionController,
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer primaryMesh,
            SkinnedMeshRenderer[] allMeshes)
        {
            if (expressionController == null) return;
            if (!_isActive && _winkRemainingSec <= 0.01f)
            {
                expressionController.ClearRhythmCheerWinkIfActive(vrmInstance, primaryMesh, allMeshes);
                return;
            }

            float wink = CurrentWinkWeight;
            float tierBoost = _activeComboTier >= 3 ? 1f : (_activeComboTier >= 2 ? 0.78f : (_activeComboTier >= 1 ? 0.55f : 0f));
            if (wink <= 0.01f && tierBoost <= 0.01f)
            {
                expressionController.ClearRhythmCheerWinkIfActive(vrmInstance, primaryMesh, allMeshes);
                return;
            }

            expressionController.ApplyRhythmCheerFacialOverlay(
                winkLeftWeight: wink,
                happyWeight: Mathf.Clamp01(0.48f + tierBoost * 0.34f),
                cheekBlushWeight: Mathf.Clamp01(0.32f + tierBoost * 0.54f),
                softCatSmileWeight: Mathf.Clamp01(0.45f + tierBoost * 0.45f),
                vrmInstance: vrmInstance,
                characterMesh: primaryMesh,
                characterMeshes: allMeshes);
        }

        private void TriggerComboReaction(int tier, Transform avatarRoot)
        {
            TriggerWink(tier >= 3 ? 0.55f : 0.44f);
            if (tier >= 2)
            {
                TriggerCheerFlourish(tier >= 3 ? 0.95f : 0.72f);
            }
            float intensity = tier >= 3 ? 1.0f : (tier >= 2 ? 0.85f : 0.65f);
            TriggerStageVfxBurst(intensity, tier, avatarRoot);
        }

        private void TriggerWink(float durationSec)
        {
            _winkDurationSec = Mathf.Max(0.18f, durationSec);
            _winkRemainingSec = _winkDurationSec;
            _totalWinksTriggered++;
        }

        private void TriggerCheerFlourish(float durationSec)
        {
            _cheerFlourishDurationSec = Mathf.Max(0.25f, durationSec);
            _cheerFlourishRemainingSec = _cheerFlourishDurationSec;
            _totalFlourishesTriggered++;
        }

        /// <summary>
        /// Triggers visible additive stage sparkle / glowstick bursts cleanly around Miyuki
        /// and pulses the active Crystal Holo Stage starlight emitter if present.
        /// </summary>
        public void TriggerStageVfxBurst(float intensity01, int comboTier, Transform avatarRoot = null)
        {
            _burstIntensity01 = Mathf.Clamp01(intensity01);
            _burstDurationSec = comboTier >= 3 ? 1.15f : (comboTier >= 2 ? 0.95f : 0.75f);
            _burstElapsedSec = 0f;
            _totalVfxBurstsTriggered++;

            _burstOriginWorld = avatarRoot != null
                ? avatarRoot.TransformPoint(new Vector3(0f, 1.18f, 0.16f))
                : new Vector3(0f, 1.18f, 0.16f);

            EnsureStageVfxVisuals(avatarRoot);
            if (_vfxRoot != null)
            {
                _vfxRoot.SetActive(true);
            }

            _boundBackdropController?.TriggerRhythmCheerStageBurst(_burstIntensity01, comboTier);
        }

        /// <summary>
        /// True when either a standalone Rhythm Cheer session is active or an external C7 Choreography Coach
        /// VFX/wink/flourish envelope is animating.
        /// </summary>
        public bool HasActiveFeedback =>
            _isActive || _burstElapsedSec >= 0f || _winkRemainingSec > 0.01f || _cheerFlourishRemainingSec > 0.01f;

        /// <summary>
        /// Triggers idol winks, cheer flourishes, and additive stage sparkle bursts on behalf of
        /// Roadmap #18 (C7) Choreography Coach Showdown without starting a standalone cheer tap session.
        /// </summary>
        public void TriggerExternalCoachFeedback(RhythmHitJudgment judgment, int currentCombo, Transform avatarRoot = null)
        {
            if (_isActive) return;
            int tier = ResolveComboMilestoneTier(Math.Max(0, currentCombo));
            _activeComboTier = tier;
            _judgmentDisplayAgeSec = 0f;

            bool milestone =
                currentCombo == ComboTier1Threshold ||
                currentCombo == ComboTier2Threshold ||
                currentCombo == ComboTier3Threshold ||
                (currentCombo > ComboTier3Threshold && currentCombo % 10 == 0);

            if (milestone && tier > 0)
            {
                TriggerComboReaction(tier, avatarRoot);
            }
            else if (judgment == RhythmHitJudgment.Perfect)
            {
                float intensity = tier >= 3 ? 0.95f : (tier >= 2 ? 0.72f : (tier >= 1 ? 0.54f : 0.42f));
                TriggerStageVfxBurst(intensity, Mathf.Max(1, tier), avatarRoot);
                if (_winkRemainingSec <= 0.02f)
                {
                    TriggerWink(0.38f);
                }
            }
            else if (judgment == RhythmHitJudgment.Great && tier >= 1)
            {
                TriggerStageVfxBurst(0.50f, tier, avatarRoot);
            }

            UpdateFacialOverlay();
        }

        private void SampleActiveClock(out float beatFloat, out float bpm)
        {
            if (_boundDanceController != null && _boundDanceController.IsDanceActive)
            {
                beatFloat = _boundDanceController.CurrentBeatFloat;
                bpm = Mathf.Clamp(_boundDanceController.EffectiveBpm, 60f, 200f);
                return;
            }
            if (_externalClockProvider != null)
            {
                var ext = _externalClockProvider();
                if (ext.Active && float.IsFinite(ext.BeatFloat) && ext.Bpm > 10f)
                {
                    beatFloat = Mathf.Max(0f, ext.BeatFloat);
                    bpm = Mathf.Clamp(ext.Bpm, 60f, 200f);
                    return;
                }
            }
            beatFloat = Mathf.Max(0f, _fallbackBeatClockSec);
            bpm = _fallbackBpm;
        }

        private void UpdateFacialOverlay()
        {
            float tierIntensity = _activeComboTier >= 3 ? 1f : (_activeComboTier >= 2 ? 0.75f : (_activeComboTier >= 1 ? 0.50f : 0.15f));
            float hitPulse = Mathf.Clamp01(1f - _judgmentDisplayAgeSec * 1.4f);
            float blush = Mathf.Clamp01(0.20f + tierIntensity * 0.56f + hitPulse * 0.18f);
            float smile = Mathf.Clamp01(0.32f + tierIntensity * 0.52f + hitPulse * 0.15f);
            float happy = Mathf.Clamp01(0.28f + tierIntensity * 0.58f + hitPulse * 0.20f);
            _currentFacialOverlay = new TactileFacialOverlay(blush, 0f, smile, 0f, happy);
        }

        /// <summary>
        /// Foot-safe additive upper-body idol cheer flourish: lifts arms/shoulders &amp; adds playful head tilt
        /// cleanly on top of Dance/Singing without touching Hips, UpperLeg, LowerLeg, Foot, or Toes.
        /// </summary>
        private void ApplyFootSafeIdolCheerFlourish(
            Transform rootTf,
            MiyukiAvatarPoseCompositor poseCompositor,
            Animator animator,
            Vrm10Instance vrmInstance,
            float weight01,
            bool isDanceActive)
        {
            float tierScale = _activeComboTier >= 3 ? 1.0f : (_activeComboTier >= 2 ? 0.82f : 0.55f);
            float w = Mathf.Clamp01(weight01) * tierScale;
            float wave = Mathf.Sin(_sessionElapsedSec * 11.5f);

            // Subtle upper chest lift + joyful head tilt (strictly upper body, zero foot/hip movement!)
            poseCompositor.ApplyCharacterSpaceAdditiveDelta(rootTf, HumanBodyBones.UpperChest, animator, vrmInstance, -3.5f * w, wave * 3.0f * w, wave * 2.5f * w);
            poseCompositor.ApplyCharacterSpaceAdditiveDelta(rootTf, HumanBodyBones.Head, animator, vrmInstance, -4.0f * w, -4.5f * w, 6.5f * w);

            // Buoyant idol arm-lift flourish layered gently so existing dance arm flow stays expressive
            float armLift = (isDanceActive ? 14f : 22f) * w;
            poseCompositor.ApplyCharacterSpaceAdditiveDelta(rootTf, HumanBodyBones.RightShoulder, animator, vrmInstance, 0f, 0f, armLift * 0.35f);
            poseCompositor.ApplyCharacterSpaceAdditiveDelta(rootTf, HumanBodyBones.RightUpperArm, animator, vrmInstance, -armLift * 0.55f, 0f, armLift * 0.70f);
            poseCompositor.ApplyCharacterSpaceAdditiveDelta(rootTf, HumanBodyBones.LeftShoulder, animator, vrmInstance, 0f, 0f, -armLift * 0.35f);
            poseCompositor.ApplyCharacterSpaceAdditiveDelta(rootTf, HumanBodyBones.LeftUpperArm, animator, vrmInstance, -armLift * 0.45f, 0f, -armLift * 0.65f);
        }

        private void EnsureStageVfxVisuals(Transform avatarRoot)
        {
            if (_vfxRoot != null) return;

            _vfxRoot = new GameObject("MiyukiRhythmCheerVfxRoot");
            _ownedAssets.Add(_vfxRoot);
            if (avatarRoot != null)
            {
                _vfxRoot.transform.position = avatarRoot.position;
            }

            // Sprites/Default guarantees clean alpha transparency in URP without opaque-keyword fallback (zero white squares!).
            Shader spriteShader = Shader.Find("Sprites/Default")
                ?? Shader.Find("Universal Render Pipeline/Unlit");
            Shader wandShader = Shader.Find("Universal Render Pipeline/Unlit")
                ?? Shader.Find("Universal Render Pipeline/Lit")
                ?? spriteShader;
            _sparkleTex = CreateCrispCheerStarTexture();
            _ownedAssets.Add(_sparkleTex);

            Color[] palette =
            {
                new Color(0.28f, 0.94f, 1.00f, 1f), // Electric Cyan
                new Color(1.00f, 0.44f, 0.80f, 1f), // Idol Rose Pink
                new Color(1.00f, 0.88f, 0.36f, 1f), // Starlight Gold
                new Color(0.72f, 0.56f, 1.00f, 1f)  // Crystal Violet
            };

            for (int i = 0; i < SparklePoolCount; i++)
            {
                GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
                q.name = $"CheerSparkle_{i}";
                q.transform.SetParent(_vfxRoot.transform, false);
                Collider col = q.GetComponent<Collider>();
                if (col != null)
                {
                    if (Application.isPlaying) UnityEngine.Object.Destroy(col);
                    else UnityEngine.Object.DestroyImmediate(col);
                }

                // Frame Miyuki in an outer concert halo ring (strictly left/right/upper arc — never blocking her face or dress!)
                float t = i / (float)SparklePoolCount;
                float side = (i % 2 == 0) ? -1f : 1f;
                float arcAngle = Mathf.Lerp(-0.35f, 1.18f, (i / 2) / (float)(SparklePoolCount / 2)); // radians above horizontal
                float ringX = side * (0.48f + 0.52f * Mathf.Cos(arcAngle));
                float ringY = 0.25f + 0.92f * Mathf.Sin(arcAngle);
                float ringZ = -0.18f - (i % 3) * 0.10f;
                _sparkleBaseDirs[i] = new Vector3(ringX, ringY, ringZ);
                _sparkleSpeeds[i] = 0.55f + (i % 5) * 0.14f;
                _sparkleColors[i] = palette[i % palette.Length];

                var mr = q.GetComponent<MeshRenderer>();
                if (mr != null && spriteShader != null)
                {
                    Material m = CreateSparkleSpriteMaterial(spriteShader, _sparkleTex, _sparkleColors[i], $"CheerSparkleMat_{i}");
                    mr.sharedMaterial = m;
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                    _sparkleMats[i] = m;
                }
                _sparkleNodes[i] = q.transform;
                q.SetActive(false);
            }

            // 4 floating emissive idol concert glowsticks (luminous wand + dark grip handle) framing stage left/right
            Material gripMat = wandShader != null
                ? CreateEmissiveGlowstickMaterial(wandShader, new Color(0.11f, 0.14f, 0.24f, 1f), "CheerGlowstickGripMat")
                : null;
            for (int g = 0; g < GlowstickArcCount; g++)
            {
                GameObject wand = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                wand.name = $"CheerGlowstick_{g}";
                wand.transform.SetParent(_vfxRoot.transform, false);
                Collider col = wand.GetComponent<Collider>();
                if (col != null)
                {
                    if (Application.isPlaying) UnityEngine.Object.Destroy(col);
                    else UnityEngine.Object.DestroyImmediate(col);
                }
                wand.transform.localScale = new Vector3(0.026f, 0.155f, 0.026f);
                var mr = wand.GetComponent<MeshRenderer>();
                if (mr != null && wandShader != null)
                {
                    Material m = CreateEmissiveGlowstickMaterial(wandShader, palette[g % palette.Length], $"CheerGlowstickMat_{g}");
                    mr.sharedMaterial = m;
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                    _glowstickMats[g] = m;
                }

                // Sleek dark idol penlight grip handle attached at the base of the wand
                GameObject grip = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                grip.name = $"CheerGlowstickGrip_{g}";
                grip.transform.SetParent(wand.transform, false);
                Collider gCol = grip.GetComponent<Collider>();
                if (gCol != null)
                {
                    if (Application.isPlaying) UnityEngine.Object.Destroy(gCol);
                    else UnityEngine.Object.DestroyImmediate(gCol);
                }
                grip.transform.localPosition = new Vector3(0f, -1.18f, 0f);
                grip.transform.localScale = new Vector3(1.18f, 0.42f, 1.18f);
                var gMr = grip.GetComponent<MeshRenderer>();
                if (gMr != null && gripMat != null)
                {
                    gMr.sharedMaterial = gripMat;
                    gMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    gMr.receiveShadows = false;
                }

                _glowstickArcs[g] = wand.transform;
                wand.SetActive(false);
            }

            _vfxRoot.SetActive(false);
        }

        private static Texture2D CreateCrispCheerStarTexture()
        {
            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false)
            {
                name = "MiyukiCheerStarSparkleTex",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            float half = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - half) / half;
                    float dy = (y - half) / half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float edgeFade = Mathf.SmoothStep(1.0f, 0.72f, r);
                    float core = Mathf.Pow(Mathf.Clamp01(1f - r * 1.15f), 2.8f);
                    float starH = Mathf.Exp(-Mathf.Abs(dy) * 11f) * Mathf.Exp(-Mathf.Abs(dx) * 2.1f);
                    float starV = Mathf.Exp(-Mathf.Abs(dx) * 11f) * Mathf.Exp(-Mathf.Abs(dy) * 2.1f);
                    float diag = (Mathf.Exp(-Mathf.Abs(dx - dy) * 14f) + Mathf.Exp(-Mathf.Abs(dx + dy) * 14f)) * Mathf.Exp(-r * 3.8f) * 0.35f;
                    float a = Mathf.Clamp01((core * 0.95f + (starH + starV) * 0.85f + diag) * edgeFade);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            tex.Apply(updateMipmaps: false, makeNoLongerReadable: false);
            return tex;
        }

        private Material CreateSparkleSpriteMaterial(Shader shader, Texture2D tex, Color tint, string matName)
        {
            var mat = new Material(shader) { name = matName };
            if (tex != null)
            {
                if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
                if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
                mat.mainTexture = tex;
            }
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", tint);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", tint);
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent + 10;
            _ownedAssets.Add(mat);
            return mat;
        }

        private Material CreateEmissiveGlowstickMaterial(Shader shader, Color tint, string matName)
        {
            var mat = new Material(shader) { name = matName };
            Color vivid = new Color(tint.r, tint.g, tint.b, 1f);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", vivid);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", vivid);
            if (mat.HasProperty("_EmissionColor"))
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", vivid * 1.15f);
            }
            _ownedAssets.Add(mat);
            return mat;
        }

        private void StepStageVfxBurst(float dt, Transform avatarRoot, Camera viewCamera)
        {
            if (_vfxRoot == null) return;

            bool burstRunning = _burstElapsedSec >= 0f && _burstElapsedSec < _burstDurationSec;
            bool showGlowsticks = _isActive && _activeComboTier >= 1;

            if (!burstRunning && !showGlowsticks)
            {
                if (_vfxRoot.activeSelf) _vfxRoot.SetActive(false);
                return;
            }

            if (!_vfxRoot.activeSelf) _vfxRoot.SetActive(true);
            Vector3 center = avatarRoot != null
                ? avatarRoot.TransformPoint(new Vector3(0f, 1.05f, 0.0f))
                : _burstOriginWorld;
            Quaternion camRot = viewCamera != null ? viewCamera.transform.rotation : Quaternion.identity;

            if (burstRunning)
            {
                _burstElapsedSec += dt;
                float u = Mathf.Clamp01(_burstElapsedSec / Mathf.Max(0.05f, _burstDurationSec));
                float fade = Mathf.Sin(u * Mathf.PI);
                float easeOut = 1f - (1f - u) * (1f - u);

                for (int i = 0; i < SparklePoolCount; i++)
                {
                    Transform node = _sparkleNodes[i];
                    if (node == null) continue;
                    node.gameObject.SetActive(true);

                    float radialScale = 0.62f + easeOut * _sparkleSpeeds[i] * (0.58f + _burstIntensity01 * 0.42f);
                    Vector3 baseOff = _sparkleBaseDirs[i];
                    Vector3 offset = new Vector3(baseOff.x * radialScale, baseOff.y * (0.72f + easeOut * 0.45f), baseOff.z);
                    node.position = center + (avatarRoot != null ? avatarRoot.rotation * offset : offset);
                    node.rotation = camRot * Quaternion.Euler(0f, 0f, u * 45f + (i % 4) * 15f);
                    float sz = (0.11f + (i % 3) * 0.045f + _burstIntensity01 * 0.07f) * (0.65f + 0.45f * fade);
                    node.localScale = Vector3.one * sz;

                    Material mat = _sparkleMats[i];
                    if (mat != null)
                    {
                        Color c = Color.Lerp(_sparkleColors[i], Color.white, 0.25f);
                        c.a = Mathf.Clamp01(fade * (0.82f + 0.18f * _burstIntensity01));
                        if (mat.HasProperty(ShaderIdBaseColor)) mat.SetColor(ShaderIdBaseColor, c);
                        if (mat.HasProperty(ShaderIdColor)) mat.SetColor(ShaderIdColor, c);
                    }
                }

                if (_burstElapsedSec >= _burstDurationSec)
                {
                    _burstElapsedSec = -1f;
                }
            }
            else
            {
                for (int i = 0; i < SparklePoolCount; i++)
                {
                    if (_sparkleNodes[i] != null && _sparkleNodes[i].gameObject.activeSelf)
                    {
                        _sparkleNodes[i].gameObject.SetActive(false);
                    }
                }
            }

            // Animated cheering glowsticks waving on stage left & right at combo 5/10/20+
            for (int g = 0; g < GlowstickArcCount; g++)
            {
                Transform wand = _glowstickArcs[g];
                if (wand == null) continue;
                bool active = showGlowsticks && (g < 2 || _activeComboTier >= 2);
                wand.gameObject.SetActive(active);
                if (!active) continue;

                float side = (g % 2 == 0) ? -1f : 1f;
                float layer = g < 2 ? 0f : 1f;
                float beatWave = Mathf.Sin(_lastSampledBeatFloat * Mathf.PI + g * 0.7f);
                Vector3 localPos = new Vector3(
                    side * (0.68f + layer * 0.26f),
                    0.78f + layer * 0.26f + beatWave * 0.10f,
                    0.35f - layer * 0.18f);
                wand.position = avatarRoot != null ? avatarRoot.TransformPoint(localPos) : localPos;
                wand.rotation = (avatarRoot != null ? avatarRoot.rotation : Quaternion.identity)
                    * Quaternion.Euler(14f, 0f, side * (24f + beatWave * 28f));

                Material mat = _glowstickMats[g];
                if (mat != null)
                {
                    Color c = _sparkleColors[g % _sparkleColors.Length];
                    float pulse = 0.88f + Mathf.Abs(beatWave) * 0.28f;
                    Color vivid = new Color(c.r * pulse, c.g * pulse, c.b * pulse, 1f);
                    if (mat.HasProperty(ShaderIdBaseColor)) mat.SetColor(ShaderIdBaseColor, vivid);
                    if (mat.HasProperty(ShaderIdColor)) mat.SetColor(ShaderIdColor, vivid);
                    if (mat.HasProperty(ShaderIdEmissionColor)) mat.SetColor(ShaderIdEmissionColor, c * (1.05f + Mathf.Abs(beatWave) * 0.35f));
                }
            }
        }

        private RhythmCheerSessionSummary BuildSummary()
        {
            int hits = _perfectCount + _greatCount + _goodCount;
            float acc = Accuracy01;
            int xp = ComputeBondXpPayout(_score, _maxCombo, acc, hits);
            return new RhythmCheerSessionSummary(
                _score,
                _maxCombo,
                acc,
                _perfectCount,
                _greatCount,
                _goodCount,
                _missCount,
                _sessionElapsedSec,
                xp);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _isActive = false;
            for (int i = _ownedAssets.Count - 1; i >= 0; i--)
            {
                UnityEngine.Object obj = _ownedAssets[i];
                if (obj == null) continue;
                if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
                else UnityEngine.Object.DestroyImmediate(obj);
            }
            _ownedAssets.Clear();
            _vfxRoot = null;
            _sparkleTex = null;
        }
    }
}

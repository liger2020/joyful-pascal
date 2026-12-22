using System;
using System.Collections.Generic;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;

namespace JoyfulPascal.Desktop.Behavior
{
    /// <summary>
    /// Phase 2A Living Mood, Circadian Daily Routine &amp; Bond Loop coordinator.
    /// Persists encrypted <see cref="CompanionBondStateDto"/> via <see cref="ICompanionStorage"/>,
    /// resolves deterministic circadian routine slots (with injectable local clock and routine override),
    /// rewards tactile/prop/room/chat/focus interactions with XP/mood/energy boosts,
    /// unlocks additive Bond milestones (Lv.2/4/6/8) without locking any Level-1 content,
    /// and routes visual posture/expression biases and natural voice prosody bounds.
    /// </summary>
    public sealed class CompanionBondAndRoutineService : IDisposable
    {
        public const float PassiveDecayIntervalSeconds = 60f;
        public const float AutoSaveIntervalSeconds = 45f;

        private readonly ICompanionStorage _storage;
        private readonly CompanionEventBus _eventBus;
        private readonly ISystemClock _clock;
        private readonly MiyukiUnityBridge _bridge;
        private readonly DesktopVoiceManager _voiceManager;

        private Func<DateTime> _localClockProvider;
        private CompanionBondStateDto _state;
        private CircadianRoutineSlot _currentSlot;
        private CircadianRoutineOverride _cachedRoutineOverride;
        private CompanionMoodKind _cachedMood = CompanionMoodKind.Cozy;
        private int _lastObservedFocusCycles;
        private float _decayAccumulatorSeconds;
        private float _dirtyPersistSeconds;
        private bool _isDirty;
        private bool _disposed;

        public CompanionBondStateDto CurrentStateSnapshot => _state != null
            ? _state.Clone()
            : CompanionBondStateDto.CreateDefault();

        public CircadianRoutineSlot CurrentRoutineSlot => _currentSlot;
        public CircadianRoutineOverride CurrentRoutineOverride => _cachedRoutineOverride;
        public CompanionMoodKind CurrentMood => _cachedMood;
        public int UnlockedRewardCount => _state?.unlockedRewardIds != null ? _state.unlockedRewardIds.Count : 0;
        public float CurrentMoodScore01 => _state != null ? _state.moodScore01 : CircadianRoutineSchedule.DefaultMoodScore01;
        public float CurrentEnergy01 => _state != null ? _state.energy01 : CircadianRoutineSchedule.DefaultEnergy01;
        public int CurrentTrustXp => _state != null ? _state.trustXp : 0;
        public int CurrentBondLevel => _state != null ? _state.bondLevel : CircadianRoutineSchedule.MinBondLevel;
        public int CurrentDailyStreakDays => _state != null ? _state.dailyStreakDays : 0;

        public CompanionBondAndRoutineService(
            ICompanionStorage storage,
            CompanionEventBus eventBus,
            ISystemClock clock,
            MiyukiUnityBridge bridge = null,
            DesktopVoiceManager voiceManager = null,
            Func<DateTime> localClockProvider = null)
        {
            _storage = storage;
            _eventBus = eventBus;
            _clock = clock;
            _bridge = bridge;
            _voiceManager = voiceManager;
            _localClockProvider = localClockProvider ?? (() => _clock != null ? _clock.LocalNow : DateTime.Now);

            _state = _storage != null
                ? CompanionBackupSerializer.SanitizeCompanionBondState(_storage.LoadCompanionBondState())
                : CompanionBondStateDto.CreateDefault();

            ReconcileLevelAndMilestoneRewards(_state);
            SyncCachedEnumFields();
            _currentSlot = ResolveCurrentSlot();
            ApplyVisualAndVoiceBiases();

            if (_eventBus != null)
            {
                _eventBus.Subscribe<AvatarInteractionEvent>(HandleAvatarInteraction);
                _eventBus.Subscribe<ChatMessageAddedEvent>(HandleChatMessageAdded);
                _eventBus.Subscribe<PomodoroPhaseChangedEvent>(HandlePomodoroPhaseChanged);
                _eventBus.Subscribe<CompanionBondStateChangedEvent>(HandleExternalBondStateChanged);
            }
        }

        public void SetClockProvider(Func<DateTime> localClockProvider)
        {
            _localClockProvider = localClockProvider ?? (() => _clock != null ? _clock.LocalNow : DateTime.Now);
            RefreshCircadianSlot(publishIfChanged: true);
        }

        public DateTime GetLocalNow()
        {
            return _localClockProvider != null ? _localClockProvider() : DateTime.Now;
        }

        public CircadianRoutineSlot ResolveCurrentSlot()
        {
            return CircadianRoutineSchedule.ResolveSlot(GetLocalNow(), CurrentRoutineOverride);
        }

        public void Tick(float deltaTime)
        {
            if (_disposed) return;
            float dt = Mathf.Clamp(deltaTime, 0f, 5f);
            if (dt <= 0f) return;

            RefreshCircadianSlot(publishIfChanged: true);

            _decayAccumulatorSeconds += dt;
            if (_decayAccumulatorSeconds >= PassiveDecayIntervalSeconds)
            {
                float minutes = _decayAccumulatorSeconds / 60f;
                _decayAccumulatorSeconds = 0f;
                AdvanceDecay(minutes, persistImmediately: false);
            }

            if (_isDirty)
            {
                _dirtyPersistSeconds += dt;
                if (_dirtyPersistSeconds >= AutoSaveIntervalSeconds)
                {
                    PersistNow();
                }
            }
        }

        public void RefreshCircadianSlot(bool publishIfChanged = false)
        {
            CircadianRoutineSlot next = ResolveCurrentSlot();
            bool slotChanged = next != _currentSlot;
            _currentSlot = next;
            if (slotChanged)
            {
                ApplyVisualAndVoiceBiases();
                if (publishIfChanged)
                {
                    PublishStateChanged(isExternalSync: false);
                }
            }
        }

        public void SetRoutineOverride(CircadianRoutineOverride overrideMode, bool persistImmediately = true)
        {
            if (_disposed) return;
            string canonical = CircadianRoutineSchedule.FormatRoutineOverride(overrideMode);
            _state.routineOverride = canonical;
            _cachedRoutineOverride = overrideMode;
            _state.stateUpdatedUtcMs = GetUtcNowMs();
            _currentSlot = ResolveCurrentSlot();

            CircadianSlotProfile profile = CircadianRoutineSchedule.GetSlotProfile(_currentSlot);
            if (overrideMode != CircadianRoutineOverride.Auto)
            {
                _state.mood = CircadianRoutineSchedule.FormatMood(profile.BaselineMood);
                _cachedMood = profile.BaselineMood;
                _state.energy01 = Mathf.Clamp01(Mathf.Lerp(_state.energy01, profile.TargetEnergy01, 0.65f));
                _state.moodScore01 = Mathf.Clamp01(Mathf.Lerp(_state.moodScore01, 0.72f, 0.50f));
            }

            ApplyVisualAndVoiceBiases();
            MarkDirty(persistImmediately);
            PublishStateChanged(isExternalSync: false);
        }

        public CircadianRoutineOverride CycleRoutineOverride()
        {
            CircadianRoutineOverride next = CurrentRoutineOverride switch
            {
                CircadianRoutineOverride.Auto => CircadianRoutineOverride.Morning,
                CircadianRoutineOverride.Morning => CircadianRoutineOverride.DaytimeFocus,
                CircadianRoutineOverride.DaytimeFocus => CircadianRoutineOverride.EveningChill,
                CircadianRoutineOverride.EveningChill => CircadianRoutineOverride.LateNightSleepy,
                _ => CircadianRoutineOverride.Auto
            };
            SetRoutineOverride(next, persistImmediately: true);
            return next;
        }

        /// <summary>
        /// Advances passive circadian mood and energy drift deterministically for unit/PlayMode testing and runtime ticking.
        /// Moves energy smoothly toward the active circadian slot's target and cools intense mood spikes toward the slot baseline.
        /// </summary>
        public void AdvanceDecay(float elapsedMinutes, bool persistImmediately = false)
        {
            if (_disposed || elapsedMinutes <= 0f) return;

            _currentSlot = ResolveCurrentSlot();
            CircadianSlotProfile profile = CircadianRoutineSchedule.GetSlotProfile(_currentSlot);

            // Smooth exponential approach toward the circadian slot's natural energy level (~12% per 15 min)
            float decayAlpha = 1f - Mathf.Exp(-elapsedMinutes / 90f);
            float nextEnergy = Mathf.Clamp01(Mathf.Lerp(_state.energy01, profile.TargetEnergy01, decayAlpha));
            float nextMoodScore = Mathf.Clamp01(Mathf.Lerp(_state.moodScore01, 0.58f, decayAlpha * 0.85f));

            bool changed = Mathf.Abs(nextEnergy - _state.energy01) > 0.002f ||
                           Mathf.Abs(nextMoodScore - _state.moodScore01) > 0.002f;

            _state.energy01 = nextEnergy;
            _state.moodScore01 = nextMoodScore;

            if (elapsedMinutes >= 20f || (_currentSlot == CircadianRoutineSlot.LateNightSleepy && _state.energy01 <= 0.45f))
            {
                string baselineMoodStr = CircadianRoutineSchedule.FormatMood(profile.BaselineMood);
                if (!string.Equals(_state.mood, baselineMoodStr, StringComparison.Ordinal))
                {
                    _state.mood = baselineMoodStr;
                    _cachedMood = profile.BaselineMood;
                    changed = true;
                }
            }

            if (changed)
            {
                _state.stateUpdatedUtcMs = GetUtcNowMs();
                ApplyVisualAndVoiceBiases();
                MarkDirty(persistImmediately);
                PublishStateChanged(isExternalSync: false);
            }
        }

        public void RecordInteraction(string interactionKind, int xpOverride = -1, bool persistImmediately = true)
        {
            if (_disposed) return;
            string kind = string.IsNullOrWhiteSpace(interactionKind) ? "touch" : interactionKind.Trim().ToLowerInvariant();

            int xpDelta;
            CompanionMoodKind targetMood;
            float moodBoost;
            float energyDelta;

            if (kind.Contains("headpat") || kind.Contains("hair"))
            {
                xpDelta = 10;
                targetMood = CompanionMoodKind.Cozy;
                moodBoost = 0.14f;
                energyDelta = 0.05f;
            }
            else if (kind.Contains("prop") || kind.Contains("tea") || kind.Contains("snack") || kind.Contains("plush"))
            {
                xpDelta = 14;
                targetMood = kind.Contains("tea") ? CompanionMoodKind.Cozy : CompanionMoodKind.Joyful;
                moodBoost = 0.16f;
                energyDelta = kind.Contains("tea") || kind.Contains("snack") ? 0.10f : 0.05f;
            }
            else if (kind.Contains("cheek") || kind.Contains("hand"))
            {
                xpDelta = 12;
                targetMood = CompanionMoodKind.Shy;
                moodBoost = 0.16f;
                energyDelta = 0.06f;
            }
            else if (kind.Contains("toy") || kind.Contains("catch"))
            {
                xpDelta = 12;
                targetMood = CompanionMoodKind.Playful;
                moodBoost = 0.18f;
                energyDelta = 0.08f;
            }
            else if (kind.Contains("room") || kind.Contains("anchor") || kind.Contains("lamp") || kind.Contains("window"))
            {
                xpDelta = 8;
                targetMood = CompanionMoodKind.Playful;
                moodBoost = 0.10f;
                energyDelta = 0.04f;
            }
            else if (kind.Contains("focus") || kind.Contains("pomodoro"))
            {
                xpDelta = 25;
                targetMood = CompanionMoodKind.Joyful;
                moodBoost = 0.20f;
                energyDelta = -0.04f;
            }
            else if (kind.Contains("chat"))
            {
                xpDelta = 8;
                targetMood = _currentSlot == CircadianRoutineSlot.LateNightSleepy ? CompanionMoodKind.Cozy : CompanionMoodKind.Joyful;
                moodBoost = 0.10f;
                energyDelta = 0.03f;
            }
            else
            {
                xpDelta = 6;
                targetMood = CompanionMoodKind.Joyful;
                moodBoost = 0.08f;
                energyDelta = 0.03f;
            }

            if (xpOverride >= 0) xpDelta = xpOverride;

            ApplyBoostInternal(xpDelta, targetMood, moodBoost, energyDelta, updateStreak: true, persistImmediately: persistImmediately);
        }

        public void RecordChatTurn(bool persistImmediately = true)
        {
            RecordInteraction("chat", xpOverride: 8, persistImmediately: persistImmediately);
        }

        public void RecordFocusCompletion(bool persistImmediately = true)
        {
            RecordInteraction("pomodoro_focus_complete", xpOverride: 25, persistImmediately: persistImmediately);
        }

        public void GrantTrustXp(int deltaXp, CompanionMoodKind? moodOverride = null, bool persistImmediately = true)
        {
            if (_disposed || deltaXp <= 0) return;
            CompanionMoodKind targetMood = moodOverride ?? CurrentMood;
            ApplyBoostInternal(deltaXp, targetMood, moodBoost: 0.08f, energyDelta: 0.02f, updateStreak: true, persistImmediately: persistImmediately);
        }

        public bool HasUnlockedReward(string rewardId)
        {
            if (string.IsNullOrWhiteSpace(rewardId) || _state?.unlockedRewardIds == null) return false;
            string clean = rewardId.Trim();
            for (int i = 0; i < _state.unlockedRewardIds.Count; i++)
            {
                if (string.Equals(_state.unlockedRewardIds[i], clean, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        public bool TriggerUnlockedHeartBowIfAvailable()
        {
            if (!HasUnlockedReward(CircadianRoutineSchedule.RewardBondHeartBowGesture) &&
                CurrentBondLevel < 4)
            {
                return false;
            }
            return _bridge != null && _bridge.TriggerHeartBowGesture(2.8f);
        }

        public string BuildLlmContextLine()
        {
            _currentSlot = ResolveCurrentSlot();
            return CircadianRoutineSchedule.FormatLlmContextLine(
                CurrentMood,
                CurrentEnergy01,
                CurrentBondLevel,
                _currentSlot);
        }

        public string FormatHudBadgeText()
        {
            _currentSlot = ResolveCurrentSlot();
            return CircadianRoutineSchedule.FormatBadgeSummary(
                _currentSlot,
                CurrentMood,
                CurrentEnergy01,
                CurrentBondLevel);
        }

        public CompanionVisualBias ComputeCurrentVisualBias()
        {
            _currentSlot = ResolveCurrentSlot();
            return CircadianRoutineSchedule.ComputeVisualBias(CurrentMood, CurrentEnergy01, _currentSlot);
        }

        public CompanionVoiceProsodyModifiers ComputeCurrentVoiceProsody()
        {
            return CircadianRoutineSchedule.ComputeVoiceProsodyModifiers(CurrentMood, CurrentEnergy01);
        }

        public void ApplyVisualAndVoiceBiases()
        {
            _currentSlot = ResolveCurrentSlot();
            CompanionMoodKind mood = CurrentMood;
            float energy = CurrentEnergy01;

            _bridge?.SetCompanionMoodAndRoutineBias(mood, energy, _currentSlot);
            _bridge?.SetBondRewardVisuals(
                starlightLanternVariant: HasUnlockedReward(CircadianRoutineSchedule.RewardBondStarlightLantern),
                velvetRibbonAccent: HasUnlockedReward(CircadianRoutineSchedule.RewardBondVelvetRibbonAccent),
                crownAura: HasUnlockedReward(CircadianRoutineSchedule.RewardBondCrownAura));

            _voiceManager?.SetCompanionMoodProsody(mood, energy);
        }

        public void PersistNow()
        {
            if (_disposed || _storage == null || _state == null) return;
            _storage.SaveCompanionBondState(_state);
            _isDirty = false;
            _dirtyPersistSeconds = 0f;
        }

        public void Dispose()
        {
            if (_disposed) return;
            PersistNow();
            _disposed = true;
            if (_eventBus != null)
            {
                _eventBus.Unsubscribe<AvatarInteractionEvent>(HandleAvatarInteraction);
                _eventBus.Unsubscribe<ChatMessageAddedEvent>(HandleChatMessageAdded);
                _eventBus.Unsubscribe<PomodoroPhaseChangedEvent>(HandlePomodoroPhaseChanged);
                _eventBus.Unsubscribe<CompanionBondStateChangedEvent>(HandleExternalBondStateChanged);
            }
        }

        private void ApplyBoostInternal(
            int xpDelta,
            CompanionMoodKind targetMood,
            float moodBoost,
            float energyDelta,
            bool updateStreak,
            bool persistImmediately)
        {
            long nowUtcMs = GetUtcNowMs();
            if (updateStreak)
            {
                UpdateDailyStreak(nowUtcMs);
                _state.lastInteractionUtcMs = Math.Max(_state.lastInteractionUtcMs, nowUtcMs);
            }

            _state.trustXp = Math.Clamp(_state.trustXp + Math.Max(0, xpDelta), 0, 10_000_000);
            _state.mood = CircadianRoutineSchedule.FormatMood(targetMood);
            _cachedMood = targetMood;
            _state.moodScore01 = Mathf.Clamp01(_state.moodScore01 + moodBoost);
            _state.energy01 = Mathf.Clamp01(_state.energy01 + energyDelta);
            _state.stateUpdatedUtcMs = Math.Max(_state.stateUpdatedUtcMs + 1L, nowUtcMs);

            ReconcileLevelAndMilestoneRewards(_state);
            _currentSlot = ResolveCurrentSlot();
            ApplyVisualAndVoiceBiases();
            MarkDirty(persistImmediately);
            PublishStateChanged(isExternalSync: false);
        }

        private void UpdateDailyStreak(long nowUtcMs)
        {
            if (nowUtcMs <= 0L) return;
            DateTime nowClock = GetLocalNow();
            bool useUtcBasis = nowClock.Kind == DateTimeKind.Utc;
            DateTime todayDate = nowClock.Date;
            if (_state.lastInteractionUtcMs <= 0L)
            {
                _state.dailyStreakDays = Math.Max(1, _state.dailyStreakDays);
                return;
            }

            try
            {
                DateTimeOffset prevOffset = DateTimeOffset.FromUnixTimeMilliseconds(_state.lastInteractionUtcMs);
                DateTime prevDate = useUtcBasis ? prevOffset.UtcDateTime.Date : prevOffset.ToLocalTime().Date;
                int dayDiff = (todayDate - prevDate).Days;
                if (dayDiff == 1)
                {
                    _state.dailyStreakDays = Math.Clamp(_state.dailyStreakDays + 1, 1, 36500);
                }
                else if (dayDiff > 1)
                {
                    _state.dailyStreakDays = 1;
                }
                else if (_state.dailyStreakDays <= 0)
                {
                    _state.dailyStreakDays = 1;
                }
            }
            catch (ArgumentOutOfRangeException)
            {
                _state.dailyStreakDays = Math.Max(1, _state.dailyStreakDays);
            }
        }

        private static void ReconcileLevelAndMilestoneRewards(CompanionBondStateDto state)
        {
            if (state == null) return;
            int computedLevel = CircadianRoutineSchedule.LevelFromXp(state.trustXp);
            state.bondLevel = Math.Clamp(Math.Max(state.bondLevel, computedLevel), CircadianRoutineSchedule.MinBondLevel, CircadianRoutineSchedule.MaxBondLevel);

            if (state.unlockedRewardIds == null)
            {
                state.unlockedRewardIds = new List<string>();
            }
            var set = new HashSet<string>(state.unlockedRewardIds, StringComparer.Ordinal);
            List<string> expected = CircadianRoutineSchedule.GetMilestoneRewardsForLevel(state.bondLevel);
            for (int i = 0; i < expected.Count; i++)
            {
                if (set.Add(expected[i]))
                {
                    state.unlockedRewardIds.Add(expected[i]);
                }
            }
            state.unlockedRewardIds.Sort(StringComparer.Ordinal);
        }

        private void MarkDirty(bool persistImmediately)
        {
            _isDirty = true;
            if (persistImmediately)
            {
                PersistNow();
            }
        }

        private void PublishStateChanged(bool isExternalSync)
        {
            _eventBus?.Publish(new CompanionBondStateChangedEvent(
                _state.Clone(),
                CircadianRoutineSchedule.FormatRoutineSlot(_currentSlot),
                isExternalSync));
        }

        private long GetUtcNowMs()
        {
            if (_localClockProvider != null)
            {
                DateTime local = _localClockProvider();
                return new DateTimeOffset(local.Kind == DateTimeKind.Utc ? local : local.ToUniversalTime()).ToUnixTimeMilliseconds();
            }
            return _clock != null ? _clock.UtcNowMs : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        }

        private void HandleAvatarInteraction(AvatarInteractionEvent evt)
        {
            if (_disposed || evt.InteractionKind == AvatarInteractionKind.Dragged) return;
            RecordInteraction(evt.InteractionKind.ToString(), xpOverride: -1, persistImmediately: false);
        }

        private void HandleChatMessageAdded(ChatMessageAddedEvent evt)
        {
            if (_disposed || evt.Message == null) return;
            if (string.Equals(evt.Message.role, "USER", StringComparison.OrdinalIgnoreCase))
            {
                RecordChatTurn(persistImmediately: true);
            }
        }

        private void HandlePomodoroPhaseChanged(PomodoroPhaseChangedEvent evt)
        {
            if (_disposed) return;
            if (evt.CompletedFocusCycles > _lastObservedFocusCycles)
            {
                _lastObservedFocusCycles = evt.CompletedFocusCycles;
                RecordFocusCompletion(persistImmediately: true);
            }
            else if (evt.Phase == PomodoroPhase.FocusWork && !evt.IsPaused)
            {
                _state.mood = CircadianRoutineSchedule.FormatMood(CompanionMoodKind.Focused);
                _cachedMood = CompanionMoodKind.Focused;
                _state.stateUpdatedUtcMs = GetUtcNowMs();
                ApplyVisualAndVoiceBiases();
                PublishStateChanged(isExternalSync: false);
            }
        }

        private void HandleExternalBondStateChanged(CompanionBondStateChangedEvent evt)
        {
            if (_disposed || !evt.IsExternalSync || evt.State == null) return;
            _state = CompanionBackupSerializer.SanitizeCompanionBondState(evt.State);
            ReconcileLevelAndMilestoneRewards(_state);
            SyncCachedEnumFields();
            _currentSlot = ResolveCurrentSlot();
            ApplyVisualAndVoiceBiases();
            _isDirty = false;
            _dirtyPersistSeconds = 0f;
        }

        private void SyncCachedEnumFields()
        {
            _cachedRoutineOverride = CircadianRoutineSchedule.ParseRoutineOverride(_state?.routineOverride);
            _cachedMood = CircadianRoutineSchedule.ParseMood(_state?.mood);
        }
    }
}

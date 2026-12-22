using System;
using System.Collections.Generic;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    public enum CompanionMoodKind
    {
        Joyful,
        Cozy,
        Focused,
        Playful,
        Sleepy,
        Shy
    }

    public enum CircadianRoutineSlot
    {
        Morning,
        DaytimeFocus,
        EveningChill,
        LateNightSleepy
    }

    public enum CircadianRoutineOverride
    {
        Auto,
        Morning,
        DaytimeFocus,
        EveningChill,
        LateNightSleepy
    }

    public readonly struct CircadianSlotProfile
    {
        public CircadianRoutineSlot Slot { get; }
        public string DisplayLabel { get; }
        public CompanionMoodKind BaselineMood { get; }
        public float TargetEnergy01 { get; }
        public MiyukiActivityState SuggestedActivity { get; }
        public float BlinkCadenceMultiplier { get; }
        public float SleepyLeanBias01 { get; }
        public bool AllowsGentleAsmrInvitation { get; }

        public CircadianSlotProfile(
            CircadianRoutineSlot slot,
            string displayLabel,
            CompanionMoodKind baselineMood,
            float targetEnergy01,
            MiyukiActivityState suggestedActivity,
            float blinkCadenceMultiplier,
            float sleepyLeanBias01,
            bool allowsGentleAsmrInvitation)
        {
            Slot = slot;
            DisplayLabel = displayLabel;
            BaselineMood = baselineMood;
            TargetEnergy01 = targetEnergy01;
            SuggestedActivity = suggestedActivity;
            BlinkCadenceMultiplier = blinkCadenceMultiplier;
            SleepyLeanBias01 = sleepyLeanBias01;
            AllowsGentleAsmrInvitation = allowsGentleAsmrInvitation;
        }
    }

    public readonly struct CompanionVisualBias
    {
        public float PostureEnergyMultiplier { get; }
        public float SleepyLeanBias01 { get; }
        public float SleepyHalfLidBias { get; }
        public float SoftCatSmileBias { get; }
        public float CheekBlushBias { get; }
        public float BlinkCadenceMultiplier { get; }

        public CompanionVisualBias(
            float postureEnergyMultiplier,
            float sleepyLeanBias01,
            float sleepyHalfLidBias,
            float softCatSmileBias,
            float cheekBlushBias,
            float blinkCadenceMultiplier)
        {
            PostureEnergyMultiplier = postureEnergyMultiplier;
            SleepyLeanBias01 = sleepyLeanBias01;
            SleepyHalfLidBias = sleepyHalfLidBias;
            SoftCatSmileBias = softCatSmileBias;
            CheekBlushBias = cheekBlushBias;
            BlinkCadenceMultiplier = blinkCadenceMultiplier;
        }
    }

    public readonly struct CompanionVoiceProsodyModifiers
    {
        public float RateMultiplier { get; }
        public float PitchMultiplier { get; }
        public string EmotionHint { get; }

        public CompanionVoiceProsodyModifiers(float rateMultiplier, float pitchMultiplier, string emotionHint)
        {
            RateMultiplier = rateMultiplier;
            PitchMultiplier = pitchMultiplier;
            EmotionHint = emotionHint;
        }
    }

    public readonly struct BondMilestoneReward
    {
        public int RequiredLevel { get; }
        public string RewardId { get; }
        public string DisplayTitle { get; }
        public string EpisodeId { get; }

        public BondMilestoneReward(int requiredLevel, string rewardId, string displayTitle, string episodeId)
        {
            RequiredLevel = requiredLevel;
            RewardId = rewardId;
            DisplayTitle = displayTitle;
            EpisodeId = episodeId;
        }
    }

    /// <summary>
    /// Shared deterministic circadian routine schedule, bond XP curve, additive milestone unlock catalog,
    /// visual posture/expression bias mapping, voice prosody bounds, and 1-line LLM context formatting.
    /// Mirrors Android Kotlin CompanionBondAndRoutineEngine 1:1.
    /// </summary>
    public static class CircadianRoutineSchedule
    {
        public const int MinBondLevel = 1;
        public const int MaxBondLevel = 20;

        public const CompanionMoodKind DefaultMood = CompanionMoodKind.Cozy;
        public const float DefaultMoodScore01 = 0.65f;
        public const float DefaultEnergy01 = 0.75f;
        public const CircadianRoutineOverride DefaultRoutineOverride = CircadianRoutineOverride.Auto;

        public const float MinPostureEnergyMultiplier = 0.75f;
        public const float MaxPostureEnergyMultiplier = 1.15f;
        public const float MinBlinkCadenceMultiplier = 0.85f;
        public const float MaxBlinkCadenceMultiplier = 1.65f;

        public const float MinProsodyRateMultiplier = 0.90f;
        public const float MaxProsodyRateMultiplier = 1.08f;
        public const float MinProsodyPitchMultiplier = 0.95f;
        public const float MaxProsodyPitchMultiplier = 1.06f;

        // Canonical additive Bond Milestone Reward IDs (existing outfits/props/gestures/episodes stay 100% unlocked at Lv.1)
        public const string RewardBondStarlightLantern = "reward_bond_starlight_lantern";
        public const string RewardBondHeartBowGesture = "reward_bond_heart_bow_gesture";
        public const string RewardBondVelvetRibbonAccent = "reward_bond_velvet_ribbon_accent";
        public const string RewardBondCrownAura = "reward_bond_crown_aura";

        // Canonical additive Bond Story Episode IDs
        public const string BondEpisode1Id = "bond_ep1_morning_tea_promises";
        public const string BondEpisode2Id = "bond_ep2_starlit_balcony_confessions";
        public const string BondEpisode3Id = "bond_ep3_midnight_study_warm_hands";

        private static readonly BondMilestoneReward[] MilestoneCatalog =
        {
            new BondMilestoneReward(2, RewardBondStarlightLantern, "Starlight Lantern Accent", BondEpisode1Id),
            new BondMilestoneReward(4, RewardBondHeartBowGesture, "Celebratory Heart-Bow Gesture", BondEpisode2Id),
            new BondMilestoneReward(6, RewardBondVelvetRibbonAccent, "Velvet Starlight Ribbon Accent", BondEpisode3Id),
            new BondMilestoneReward(8, RewardBondCrownAura, "Idol Starlight Crown Aura", null)
        };

        public static IReadOnlyList<BondMilestoneReward> Milestones => MilestoneCatalog;

        /// <summary>
        /// Resolves the active circadian slot using an injectable local DateTime and optional routine override.
        /// Morning: 06:00-10:59 | DaytimeFocus: 11:00-17:59 | EveningChill: 18:00-22:29 | LateNightSleepy: 22:30-05:59.
        /// </summary>
        public static CircadianRoutineSlot ResolveSlot(
            DateTime localNow,
            CircadianRoutineOverride overrideMode = CircadianRoutineOverride.Auto)
        {
            switch (overrideMode)
            {
                case CircadianRoutineOverride.Morning:
                    return CircadianRoutineSlot.Morning;
                case CircadianRoutineOverride.DaytimeFocus:
                    return CircadianRoutineSlot.DaytimeFocus;
                case CircadianRoutineOverride.EveningChill:
                    return CircadianRoutineSlot.EveningChill;
                case CircadianRoutineOverride.LateNightSleepy:
                    return CircadianRoutineSlot.LateNightSleepy;
                case CircadianRoutineOverride.Auto:
                default:
                    break;
            }

            int minuteOfDay = localNow.Hour * 60 + localNow.Minute;
            if (minuteOfDay >= 6 * 60 && minuteOfDay < 11 * 60)
            {
                return CircadianRoutineSlot.Morning;
            }
            if (minuteOfDay >= 11 * 60 && minuteOfDay < 18 * 60)
            {
                return CircadianRoutineSlot.DaytimeFocus;
            }
            if (minuteOfDay >= 18 * 60 && minuteOfDay < 22 * 60 + 30)
            {
                return CircadianRoutineSlot.EveningChill;
            }
            return CircadianRoutineSlot.LateNightSleepy;
        }

        public static CircadianRoutineSlot ResolveSlot(
            Func<DateTime> clockProvider,
            CircadianRoutineOverride overrideMode = CircadianRoutineOverride.Auto)
        {
            DateTime now = clockProvider != null ? clockProvider() : DateTime.Now;
            return ResolveSlot(now, overrideMode);
        }

        public static CircadianSlotProfile GetSlotProfile(CircadianRoutineSlot slot)
        {
            switch (slot)
            {
                case CircadianRoutineSlot.Morning:
                    return new CircadianSlotProfile(
                        slot: CircadianRoutineSlot.Morning,
                        displayLabel: "Morning",
                        baselineMood: CompanionMoodKind.Joyful,
                        targetEnergy01: 0.88f,
                        suggestedActivity: MiyukiActivityState.SippingTea,
                        blinkCadenceMultiplier: 0.96f,
                        sleepyLeanBias01: 0f,
                        allowsGentleAsmrInvitation: false);

                case CircadianRoutineSlot.DaytimeFocus:
                    return new CircadianSlotProfile(
                        slot: CircadianRoutineSlot.DaytimeFocus,
                        displayLabel: "Daytime",
                        baselineMood: CompanionMoodKind.Focused,
                        targetEnergy01: 0.78f,
                        suggestedActivity: MiyukiActivityState.WorkingFocus,
                        blinkCadenceMultiplier: 1.00f,
                        sleepyLeanBias01: 0f,
                        allowsGentleAsmrInvitation: false);

                case CircadianRoutineSlot.EveningChill:
                    return new CircadianSlotProfile(
                        slot: CircadianRoutineSlot.EveningChill,
                        displayLabel: "Evening",
                        baselineMood: CompanionMoodKind.Cozy,
                        targetEnergy01: 0.62f,
                        suggestedActivity: MiyukiActivityState.SeatedIdle,
                        blinkCadenceMultiplier: 1.12f,
                        sleepyLeanBias01: 0.12f,
                        allowsGentleAsmrInvitation: false);

                case CircadianRoutineSlot.LateNightSleepy:
                default:
                    return new CircadianSlotProfile(
                        slot: CircadianRoutineSlot.LateNightSleepy,
                        displayLabel: "Late Night",
                        baselineMood: CompanionMoodKind.Sleepy,
                        targetEnergy01: 0.34f,
                        suggestedActivity: MiyukiActivityState.AsmrHeadRest,
                        blinkCadenceMultiplier: 1.48f,
                        sleepyLeanBias01: 0.45f,
                        allowsGentleAsmrInvitation: true);
            }
        }

        /// <summary>
        /// Deterministic cumulative XP threshold for a target bond level [1..20].
        /// Formula: 10 * (L - 1) * (L + 8): Lv1=0, Lv2=100, Lv3=220, Lv4=360, Lv5=520, Lv6=700, Lv7=900, Lv8=1120...
        /// </summary>
        public static int XpRequiredForLevel(int level)
        {
            int clamped = Mathf.Clamp(level, MinBondLevel, MaxBondLevel);
            return 10 * (clamped - 1) * (clamped + 8);
        }

        public static int LevelFromXp(int trustXp)
        {
            int safeXp = Math.Max(0, trustXp);
            int level = MinBondLevel;
            for (int candidate = MinBondLevel + 1; candidate <= MaxBondLevel; candidate++)
            {
                if (safeXp >= XpRequiredForLevel(candidate))
                {
                    level = candidate;
                }
                else
                {
                    break;
                }
            }
            return level;
        }

        public static List<string> GetMilestoneRewardsForLevel(int bondLevel)
        {
            int clamped = Mathf.Clamp(bondLevel, MinBondLevel, MaxBondLevel);
            var list = new List<string>(MilestoneCatalog.Length);
            for (int i = 0; i < MilestoneCatalog.Length; i++)
            {
                if (clamped >= MilestoneCatalog[i].RequiredLevel)
                {
                    list.Add(MilestoneCatalog[i].RewardId);
                }
            }
            list.Sort(StringComparer.Ordinal);
            return list;
        }

        public static CompanionVisualBias ComputeVisualBias(
            CompanionMoodKind mood,
            float energy01,
            CircadianRoutineSlot slot)
        {
            float safeEnergy = SanitizeUnitFloat(energy01, DefaultEnergy01);
            CircadianSlotProfile profile = GetSlotProfile(slot);

            float moodPostureDelta = mood switch
            {
                CompanionMoodKind.Joyful => 0.06f,
                CompanionMoodKind.Playful => 0.08f,
                CompanionMoodKind.Focused => 0.02f,
                CompanionMoodKind.Cozy => -0.02f,
                CompanionMoodKind.Shy => -0.04f,
                CompanionMoodKind.Sleepy => -0.10f,
                _ => 0f
            };
            float postureMult = Mathf.Clamp(
                0.78f + safeEnergy * 0.32f + moodPostureDelta,
                MinPostureEnergyMultiplier,
                MaxPostureEnergyMultiplier);

            float blinkExtra = mood == CompanionMoodKind.Sleepy ? 0.20f : (mood == CompanionMoodKind.Cozy ? 0.06f : 0f);
            float lowEnergyBlink = safeEnergy < 0.45f ? (0.45f - safeEnergy) * 0.35f : 0f;
            float blinkMult = Mathf.Clamp(
                profile.BlinkCadenceMultiplier + blinkExtra + lowEnergyBlink,
                MinBlinkCadenceMultiplier,
                MaxBlinkCadenceMultiplier);

            float sleepyHalfLid = 0f;
            if (mood == CompanionMoodKind.Sleepy)
            {
                sleepyHalfLid = Mathf.Lerp(0.36f, 0.18f, safeEnergy);
            }
            else if (slot == CircadianRoutineSlot.LateNightSleepy)
            {
                sleepyHalfLid = Mathf.Lerp(0.28f, 0.12f, safeEnergy);
            }
            else if (mood == CompanionMoodKind.Cozy && safeEnergy < 0.50f)
            {
                sleepyHalfLid = 0.10f;
            }

            float softCatSmile = mood switch
            {
                CompanionMoodKind.Joyful => 0.26f,
                CompanionMoodKind.Playful => 0.34f,
                CompanionMoodKind.Cozy => 0.22f,
                CompanionMoodKind.Shy => 0.14f,
                _ => 0f
            };

            float cheekBlush = mood switch
            {
                CompanionMoodKind.Shy => 0.32f,
                CompanionMoodKind.Playful => 0.18f,
                CompanionMoodKind.Cozy => 0.14f,
                CompanionMoodKind.Joyful => 0.12f,
                _ => 0f
            };

            float sleepyLean = Mathf.Clamp01(
                profile.SleepyLeanBias01 + (mood == CompanionMoodKind.Sleepy ? 0.18f : 0f) + (safeEnergy < 0.35f ? 0.12f : 0f));
            sleepyLean = Mathf.Min(0.55f, sleepyLean);

            return new CompanionVisualBias(
                postureEnergyMultiplier: postureMult,
                sleepyLeanBias01: sleepyLean,
                sleepyHalfLidBias: Mathf.Clamp01(sleepyHalfLid),
                softCatSmileBias: Mathf.Clamp01(softCatSmile),
                cheekBlushBias: Mathf.Clamp01(cheekBlush),
                blinkCadenceMultiplier: blinkMult);
        }

        /// <summary>
        /// Computes subtle mood+energy voice prosody multipliers strictly clamped to:
        /// Rate [0.90, 1.08], Pitch [0.95, 1.06].
        /// </summary>
        public static CompanionVoiceProsodyModifiers ComputeVoiceProsodyModifiers(
            CompanionMoodKind mood,
            float energy01)
        {
            float e = SanitizeUnitFloat(energy01, DefaultEnergy01);
            float energyRateDelta = (e - 0.5f) * 0.10f;
            float energyPitchDelta = (e - 0.5f) * 0.04f;

            float moodRateDelta;
            float moodPitchDelta;
            string emotionHint;
            switch (mood)
            {
                case CompanionMoodKind.Joyful:
                    moodRateDelta = 0.03f;
                    moodPitchDelta = 0.03f;
                    emotionHint = "happy";
                    break;
                case CompanionMoodKind.Playful:
                    moodRateDelta = 0.04f;
                    moodPitchDelta = 0.04f;
                    emotionHint = "happy";
                    break;
                case CompanionMoodKind.Focused:
                    moodRateDelta = 0.00f;
                    moodPitchDelta = -0.01f;
                    emotionHint = "neutral";
                    break;
                case CompanionMoodKind.Shy:
                    moodRateDelta = -0.03f;
                    moodPitchDelta = 0.02f;
                    emotionHint = "relaxed";
                    break;
                case CompanionMoodKind.Sleepy:
                    moodRateDelta = -0.07f;
                    moodPitchDelta = -0.03f;
                    emotionHint = "relaxed";
                    break;
                case CompanionMoodKind.Cozy:
                default:
                    moodRateDelta = -0.02f;
                    moodPitchDelta = 0.00f;
                    emotionHint = "relaxed";
                    break;
            }

            float rate = Mathf.Clamp(1.0f + energyRateDelta + moodRateDelta, MinProsodyRateMultiplier, MaxProsodyRateMultiplier);
            float pitch = Mathf.Clamp(1.0f + energyPitchDelta + moodPitchDelta, MinProsodyPitchMultiplier, MaxProsodyPitchMultiplier);
            return new CompanionVoiceProsodyModifiers(rate, pitch, emotionHint);
        }

        /// <summary>
        /// Formats the exact single-line LLM memory context suffix:
        /// [Companion State: Mood=Cozy, Energy=72%, Bond=Lv.4, Routine=EveningChill]
        /// </summary>
        public static string FormatLlmContextLine(
            CompanionMoodKind mood,
            float energy01,
            int bondLevel,
            CircadianRoutineSlot routineSlot)
        {
            float safeEnergy = SanitizeUnitFloat(energy01, DefaultEnergy01);
            int energyPct = Mathf.Clamp(Mathf.RoundToInt(safeEnergy * 100f), 0, 100);
            int safeLevel = Mathf.Clamp(bondLevel, MinBondLevel, MaxBondLevel);
            return $"[Companion State: Mood={FormatMood(mood)}, Energy={energyPct}%, Bond=Lv.{safeLevel}, Routine={FormatRoutineSlot(routineSlot)}]";
        }

        public static CompanionMoodKind ParseMood(string raw)
        {
            if (!string.IsNullOrWhiteSpace(raw) &&
                Enum.TryParse(raw.Trim(), ignoreCase: true, out CompanionMoodKind parsed) &&
                Enum.IsDefined(typeof(CompanionMoodKind), parsed))
            {
                return parsed;
            }
            return DefaultMood;
        }

        public static string NormalizeMoodString(string raw) => FormatMood(ParseMood(raw));

        public static string FormatMood(CompanionMoodKind mood) => mood.ToString();

        public static CircadianRoutineOverride ParseRoutineOverride(string raw)
        {
            if (!string.IsNullOrWhiteSpace(raw) &&
                Enum.TryParse(raw.Trim(), ignoreCase: true, out CircadianRoutineOverride parsed) &&
                Enum.IsDefined(typeof(CircadianRoutineOverride), parsed))
            {
                return parsed;
            }
            return DefaultRoutineOverride;
        }

        public static string NormalizeRoutineOverrideString(string raw) => FormatRoutineOverride(ParseRoutineOverride(raw));

        public static string FormatRoutineOverride(CircadianRoutineOverride overrideMode) => overrideMode.ToString();

        public static string FormatRoutineSlot(CircadianRoutineSlot slot) => slot.ToString();

        public static string FormatBadgeSummary(
            CircadianRoutineSlot slot,
            CompanionMoodKind mood,
            float energy01,
            int bondLevel)
        {
            string slotLabel = GetSlotProfile(slot).DisplayLabel;
            int energyPct = Mathf.Clamp(Mathf.RoundToInt(SanitizeUnitFloat(energy01, DefaultEnergy01) * 100f), 0, 100);
            int safeLevel = Mathf.Clamp(bondLevel, MinBondLevel, MaxBondLevel);
            return $"{slotLabel} • {FormatMood(mood)} • {energyPct}% • Lv.{safeLevel}";
        }

        public static float SanitizeUnitFloat(float value, float fallback)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return Mathf.Clamp01(fallback);
            return Mathf.Clamp01(value);
        }
    }
}

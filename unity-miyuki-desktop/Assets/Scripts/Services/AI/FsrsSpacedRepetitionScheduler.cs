using System;
using JoyfulPascal.Desktop.Storage;

namespace JoyfulPascal.Desktop.AI
{
    /// <summary>
    /// FSRS recall quality rating for a flashcard review.
    /// </summary>
    public enum FsrsRating
    {
        Again = 1,
        Hard = 2,
        Good = 3,
        Easy = 4
    }

    /// <summary>
    /// Deterministic FSRS-4.5 power-law spaced-repetition scheduler.
    /// Pure C# with no UnityEngine MonoBehaviour dependencies, mirrored 1:1 on Android Kotlin.
    /// </summary>
    public static class FsrsSpacedRepetitionScheduler
    {
        public const float DefaultDesiredRetention = 0.90f;
        public const double MsPerDay = 86_400_000.0;
        public const float MinStabilityDays = 0.1f;
        public const float MaxStabilityDays = 3650.0f;
        public const float MinDifficulty = 1.0f;
        public const float MaxDifficulty = 10.0f;
        public const float MeanDifficulty = 5.0f;
        public const double MinIntervalDays = 0.04;
        public const double MaxIntervalDays = 3650.0;
        public const double RelearnIntervalDays = 0.01; // ~14.4 minutes

        public const float InitStabilityAgain = 0.4f;
        public const float InitStabilityHard = 1.0f;
        public const float InitStabilityGood = 2.4f;
        public const float InitStabilityEasy = 5.8f;

        public const float InitDifficultyAgain = 7.2f;
        public const float InitDifficultyHard = 6.2f;
        public const float InitDifficultyGood = 5.0f;
        public const float InitDifficultyEasy = 3.5f;

        /// <summary>
        /// Power-law FSRS forgetting curve: R(t, S) = (1 + t / (9 * S))^-1, clamped [0, 1].
        /// </summary>
        public static float ComputeRetrievability(float stabilityDays, double elapsedDays)
        {
            if (double.IsPositiveInfinity(elapsedDays))
            {
                return 0.0f;
            }
            if (double.IsNaN(elapsedDays) || double.IsNegativeInfinity(elapsedDays) || elapsedDays <= 0.0)
            {
                return 1.0f;
            }
            if (float.IsNaN(stabilityDays) || float.IsInfinity(stabilityDays) || stabilityDays <= 0.0f)
            {
                return 0.0f;
            }

            double r = Math.Pow(1.0 + (elapsedDays / (9.0 * stabilityDays)), -1.0);
            if (double.IsNaN(r) || double.IsInfinity(r)) return 0.0f;
            return (float)Math.Clamp(r, 0.0, 1.0);
        }

        /// <summary>
        /// Optimal review interval in days: I = 9 * S * (1 / R - 1), clamped [0.04, 3650.0].
        /// </summary>
        public static double ComputeIntervalDays(float stabilityDays, float desiredRetention = DefaultDesiredRetention)
        {
            if (float.IsNaN(stabilityDays) || float.IsInfinity(stabilityDays) || stabilityDays <= 0.0f)
            {
                return MinIntervalDays;
            }

            float safeRetention = float.IsNaN(desiredRetention) || float.IsInfinity(desiredRetention)
                ? DefaultDesiredRetention
                : Math.Clamp(desiredRetention, 0.50f, 0.99f);

            double interval = 9.0 * stabilityDays * ((1.0 / safeRetention) - 1.0);
            if (double.IsNaN(interval) || double.IsInfinity(interval)) return MinIntervalDays;
            return Math.Clamp(interval, MinIntervalDays, MaxIntervalDays);
        }

        /// <summary>
        /// Computes the next FSRS card state without mutating <paramref name="current"/>.
        /// Handles null inputs cleanly as brand-new cards.
        /// </summary>
        public static FsrsCardStateDto ScheduleReview(
            FsrsCardStateDto current,
            FsrsRating rating,
            long nowUtcMs,
            float desiredRetention = DefaultDesiredRetention)
        {
            long safeNowMs = Math.Max(0L, nowUtcMs);
            FsrsCardStateDto updated = current != null ? current.Clone() : new FsrsCardStateDto();

            bool isFirstReview =
                string.Equals(updated.state, "New", StringComparison.OrdinalIgnoreCase) ||
                (updated.reps == 0 && updated.lapses == 0 && updated.lastReviewUtcMs <= 0L);

            double intervalDays;
            if (isFirstReview)
            {
                switch (rating)
                {
                    case FsrsRating.Again:
                        updated.stabilityDays = InitStabilityAgain;
                        updated.difficulty = InitDifficultyAgain;
                        if (updated.lapses < int.MaxValue) updated.lapses++;
                        updated.state = "Learning";
                        intervalDays = RelearnIntervalDays;
                        break;
                    case FsrsRating.Hard:
                        updated.stabilityDays = InitStabilityHard;
                        updated.difficulty = InitDifficultyHard;
                        if (updated.reps < int.MaxValue) updated.reps++;
                        updated.state = "Learning";
                        intervalDays = ComputeIntervalDays(updated.stabilityDays, desiredRetention);
                        break;
                    case FsrsRating.Easy:
                        updated.stabilityDays = InitStabilityEasy;
                        updated.difficulty = InitDifficultyEasy;
                        if (updated.reps < int.MaxValue) updated.reps++;
                        updated.state = "Review";
                        intervalDays = ComputeIntervalDays(updated.stabilityDays, desiredRetention);
                        break;
                    default:
                        updated.stabilityDays = InitStabilityGood;
                        updated.difficulty = InitDifficultyGood;
                        if (updated.reps < int.MaxValue) updated.reps++;
                        updated.state = "Review";
                        intervalDays = ComputeIntervalDays(updated.stabilityDays, desiredRetention);
                        break;
                }
            }
            else
            {
                float baseStability = Math.Clamp(updated.stabilityDays, MinStabilityDays, MaxStabilityDays);
                double elapsedDays = updated.lastReviewUtcMs > 0L
                    ? Math.Max(0.0, (safeNowMs - updated.lastReviewUtcMs) / MsPerDay)
                    : 0.0;
                double retrievability = ComputeRetrievability(baseStability, elapsedDays);

                float deltaDifficulty = rating switch
                {
                    FsrsRating.Again => 1.2f,
                    FsrsRating.Hard => 0.4f,
                    FsrsRating.Easy => -0.65f,
                    _ => -0.15f
                };
                float rawDifficulty = updated.difficulty + deltaDifficulty;
                updated.difficulty = Math.Clamp(
                    rawDifficulty + 0.10f * (MeanDifficulty - rawDifficulty),
                    MinDifficulty,
                    MaxDifficulty);

                if (rating == FsrsRating.Again)
                {
                    if (updated.lapses < int.MaxValue) updated.lapses++;
                    updated.state = "Relearning";
                    updated.stabilityDays = Math.Clamp(baseStability * 0.45f, MinStabilityDays, MaxStabilityDays);
                    intervalDays = RelearnIntervalDays;
                }
                else
                {
                    double difficultyFactor = Math.Max(0.15, 11.0 - updated.difficulty) / 10.0;
                    double stabilityDamping = Math.Pow(Math.Max(0.1, baseStability), -0.15);
                    double retrievabilityBonus = 1.0 + 1.8 * (1.0 - retrievability);
                    double ratingMultiplier = rating == FsrsRating.Hard
                        ? 0.65
                        : (rating == FsrsRating.Easy ? 1.45 : 1.0);
                    double growth = 1.0 + (0.65 * difficultyFactor * stabilityDamping * retrievabilityBonus * ratingMultiplier);

                    updated.stabilityDays = Math.Clamp(
                        (float)(baseStability * growth),
                        MinStabilityDays,
                        MaxStabilityDays);
                    if (updated.reps < int.MaxValue) updated.reps++;
                    updated.state = "Review";
                    intervalDays = ComputeIntervalDays(updated.stabilityDays, desiredRetention);
                }
            }

            updated.difficulty = Math.Clamp(updated.difficulty, MinDifficulty, MaxDifficulty);
            updated.stabilityDays = Math.Clamp(updated.stabilityDays, MinStabilityDays, MaxStabilityDays);
            updated.lastReviewUtcMs = safeNowMs;
            updated.updatedAtUtcMs = safeNowMs;
            long intervalMs = (long)Math.Round(intervalDays * MsPerDay, MidpointRounding.AwayFromZero);
            if (intervalMs < 0L) intervalMs = 0L;
            updated.dueUtcMs = intervalMs > long.MaxValue - safeNowMs ? long.MaxValue : safeNowMs + intervalMs;
            return updated;
        }

        public static bool IsDue(FsrsCardStateDto card, long nowUtcMs)
        {
            return card == null || card.dueUtcMs <= nowUtcMs;
        }
    }
}

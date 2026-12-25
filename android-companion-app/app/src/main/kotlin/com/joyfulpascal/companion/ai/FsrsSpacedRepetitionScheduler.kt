package com.joyfulpascal.companion.ai

import com.joyfulpascal.companion.data.FsrsCardState
import kotlin.math.pow
import kotlin.math.roundToLong

/**
 * FSRS recall quality rating for a flashcard review, matching Desktop FsrsRating 1:1.
 */
enum class FsrsRating(val value: Int) {
  AGAIN(1),
  HARD(2),
  GOOD(3),
  EASY(4)
}

/**
 * Deterministic FSRS-4.5 power-law spaced-repetition scheduler.
 * Pure Kotlin matching Desktop FsrsSpacedRepetitionScheduler.cs 1:1.
 */
object FsrsSpacedRepetitionScheduler {
  const val DEFAULT_DESIRED_RETENTION = 0.90f
  const val MS_PER_DAY = 86_400_000.0
  const val MIN_STABILITY_DAYS = 0.1f
  const val MAX_STABILITY_DAYS = 3650.0f
  const val MIN_DIFFICULTY = 1.0f
  const val MAX_DIFFICULTY = 10.0f
  const val MEAN_DIFFICULTY = 5.0f
  const val MIN_INTERVAL_DAYS = 0.04
  const val MAX_INTERVAL_DAYS = 3650.0
  const val RELEARN_INTERVAL_DAYS = 0.01 // ~14.4 minutes

  const val INIT_STABILITY_AGAIN = 0.4f
  const val INIT_STABILITY_HARD = 1.0f
  const val INIT_STABILITY_GOOD = 2.4f
  const val INIT_STABILITY_EASY = 5.8f

  const val INIT_DIFFICULTY_AGAIN = 7.2f
  const val INIT_DIFFICULTY_HARD = 6.2f
  const val INIT_DIFFICULTY_GOOD = 5.0f
  const val INIT_DIFFICULTY_EASY = 3.5f

  /**
   * Power-law FSRS forgetting curve: R(t, S) = (1 + t / (9 * S))^-1, clamped [0, 1].
   */
  fun computeRetrievability(stabilityDays: Float, elapsedDays: Double): Float {
    if (elapsedDays == Double.POSITIVE_INFINITY) {
      return 0.0f
    }
    if (elapsedDays.isNaN() || elapsedDays == Double.NEGATIVE_INFINITY || elapsedDays <= 0.0) {
      return 1.0f
    }
    if (stabilityDays.isNaN() || stabilityDays.isInfinite() || stabilityDays <= 0.0f) {
      return 0.0f
    }
    val r = (1.0 + (elapsedDays / (9.0 * stabilityDays.toDouble()))).pow(-1.0)
    if (r.isNaN() || r.isInfinite()) return 0.0f
    return r.coerceIn(0.0, 1.0).toFloat()
  }

  /**
   * Optimal review interval in days: I = 9 * S * (1 / R - 1), clamped [0.04, 3650.0].
   */
  fun computeIntervalDays(
    stabilityDays: Float,
    desiredRetention: Float = DEFAULT_DESIRED_RETENTION
  ): Double {
    if (stabilityDays.isNaN() || stabilityDays.isInfinite() || stabilityDays <= 0.0f) {
      return MIN_INTERVAL_DAYS
    }
    val safeRetention = if (desiredRetention.isNaN() || desiredRetention.isInfinite()) {
      DEFAULT_DESIRED_RETENTION
    } else {
      desiredRetention.coerceIn(0.50f, 0.99f)
    }
    val interval = 9.0 * stabilityDays.toDouble() * ((1.0 / safeRetention.toDouble()) - 1.0)
    if (interval.isNaN() || interval.isInfinite()) return MIN_INTERVAL_DAYS
    return interval.coerceIn(MIN_INTERVAL_DAYS, MAX_INTERVAL_DAYS)
  }

  /**
   * Computes the next FSRS card state immutably without mutating [current].
   * Handles null inputs cleanly as brand-new cards.
   */
  fun scheduleReview(
    current: FsrsCardState?,
    rating: FsrsRating,
    nowUtcMs: Long,
    desiredRetention: Float = DEFAULT_DESIRED_RETENTION
  ): FsrsCardState {
    val safeNowMs = nowUtcMs.coerceAtLeast(0L)
    val base = sanitizeCard(current ?: FsrsCardState())

    val isFirstReview =
      base.state.equals("New", ignoreCase = true) ||
        (base.reps == 0 && base.lapses == 0 && base.lastReviewUtcMs <= 0L)

    var stabilityDays: Float
    var difficulty: Float
    var reps = base.reps
    var lapses = base.lapses
    val nextState: String
    val intervalDays: Double

    if (isFirstReview) {
      when (rating) {
        FsrsRating.AGAIN -> {
          stabilityDays = INIT_STABILITY_AGAIN
          difficulty = INIT_DIFFICULTY_AGAIN
          if (lapses < Int.MAX_VALUE) lapses += 1
          nextState = "Learning"
          intervalDays = RELEARN_INTERVAL_DAYS
        }
        FsrsRating.HARD -> {
          stabilityDays = INIT_STABILITY_HARD
          difficulty = INIT_DIFFICULTY_HARD
          if (reps < Int.MAX_VALUE) reps += 1
          nextState = "Learning"
          intervalDays = computeIntervalDays(stabilityDays, desiredRetention)
        }
        FsrsRating.EASY -> {
          stabilityDays = INIT_STABILITY_EASY
          difficulty = INIT_DIFFICULTY_EASY
          if (reps < Int.MAX_VALUE) reps += 1
          nextState = "Review"
          intervalDays = computeIntervalDays(stabilityDays, desiredRetention)
        }
        FsrsRating.GOOD -> {
          stabilityDays = INIT_STABILITY_GOOD
          difficulty = INIT_DIFFICULTY_GOOD
          if (reps < Int.MAX_VALUE) reps += 1
          nextState = "Review"
          intervalDays = computeIntervalDays(stabilityDays, desiredRetention)
        }
      }
    } else {
      val baseStability = base.stabilityDays.coerceIn(MIN_STABILITY_DAYS, MAX_STABILITY_DAYS)
      val elapsedDays = if (base.lastReviewUtcMs > 0L) {
        ((safeNowMs - base.lastReviewUtcMs).toDouble() / MS_PER_DAY).coerceAtLeast(0.0)
      } else {
        0.0
      }
      val retrievability = computeRetrievability(baseStability, elapsedDays).toDouble()

      val deltaDifficulty = when (rating) {
        FsrsRating.AGAIN -> 1.2f
        FsrsRating.HARD -> 0.4f
        FsrsRating.EASY -> -0.65f
        FsrsRating.GOOD -> -0.15f
      }
      val rawDifficulty = base.difficulty + deltaDifficulty
      difficulty = (rawDifficulty + 0.10f * (MEAN_DIFFICULTY - rawDifficulty))
        .coerceIn(MIN_DIFFICULTY, MAX_DIFFICULTY)

      if (rating == FsrsRating.AGAIN) {
        if (lapses < Int.MAX_VALUE) lapses += 1
        nextState = "Relearning"
        stabilityDays = (baseStability * 0.45f).coerceIn(MIN_STABILITY_DAYS, MAX_STABILITY_DAYS)
        intervalDays = RELEARN_INTERVAL_DAYS
      } else {
        val difficultyFactor = maxOf(0.15, 11.0 - difficulty.toDouble()) / 10.0
        val stabilityDamping = maxOf(0.1, baseStability.toDouble()).pow(-0.15)
        val retrievabilityBonus = 1.0 + 1.8 * (1.0 - retrievability)
        val ratingMultiplier = when (rating) {
          FsrsRating.HARD -> 0.65
          FsrsRating.EASY -> 1.45
          else -> 1.0
        }
        val growth = 1.0 + (0.65 * difficultyFactor * stabilityDamping * retrievabilityBonus * ratingMultiplier)
        stabilityDays = (baseStability.toDouble() * growth).toFloat()
          .coerceIn(MIN_STABILITY_DAYS, MAX_STABILITY_DAYS)
        if (reps < Int.MAX_VALUE) reps += 1
        nextState = "Review"
        intervalDays = computeIntervalDays(stabilityDays, desiredRetention)
      }
    }

    val finalDifficulty = difficulty.coerceIn(MIN_DIFFICULTY, MAX_DIFFICULTY)
    val finalStability = stabilityDays.coerceIn(MIN_STABILITY_DAYS, MAX_STABILITY_DAYS)
    val intervalMs = (intervalDays * MS_PER_DAY).roundToLong().coerceAtLeast(0L)
    val dueUtcMs = if (intervalMs > Long.MAX_VALUE - safeNowMs) Long.MAX_VALUE else safeNowMs + intervalMs

    return base.copy(
      stabilityDays = finalStability,
      difficulty = finalDifficulty,
      reps = reps.coerceAtLeast(0),
      lapses = lapses.coerceAtLeast(0),
      state = nextState,
      lastReviewUtcMs = safeNowMs,
      dueUtcMs = dueUtcMs,
      updatedAtUtcMs = safeNowMs
    )
  }

  fun isDue(card: FsrsCardState?, nowUtcMs: Long): Boolean =
    card == null || card.dueUtcMs <= nowUtcMs

  private fun sanitizeCard(card: FsrsCardState): FsrsCardState {
    val safeStability = if (card.stabilityDays.isNaN() || card.stabilityDays.isInfinite()) {
      0f
    } else {
      card.stabilityDays.coerceIn(0f, MAX_STABILITY_DAYS)
    }
    val safeDifficulty = if (card.difficulty.isNaN() || card.difficulty.isInfinite()) {
      MEAN_DIFFICULTY
    } else {
      card.difficulty.coerceIn(MIN_DIFFICULTY, MAX_DIFFICULTY)
    }
    return card.copy(
      stabilityDays = safeStability,
      difficulty = safeDifficulty,
      reps = card.reps.coerceAtLeast(0),
      lapses = card.lapses.coerceAtLeast(0),
      state = card.state.trim().ifBlank { "New" },
      lastReviewUtcMs = card.lastReviewUtcMs.coerceAtLeast(0L),
      dueUtcMs = card.dueUtcMs.coerceAtLeast(0L),
      updatedAtUtcMs = card.updatedAtUtcMs.coerceAtLeast(0L)
    )
  }
}

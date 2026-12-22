package com.joyfulpascal.companion.ai

import com.joyfulpascal.companion.data.CompanionBondState
import java.time.Instant
import java.time.LocalDate
import java.time.LocalDateTime
import java.time.ZoneId
import java.time.temporal.ChronoUnit
import kotlin.math.exp
import kotlin.math.roundToInt

enum class CompanionMoodKind {
  Joyful,
  Cozy,
  Focused,
  Playful,
  Sleepy,
  Shy
}

enum class CircadianRoutineSlot(val displayLabel: String) {
  Morning("Morning"),
  DaytimeFocus("Daytime"),
  EveningChill("Evening"),
  LateNightSleepy("Late Night")
}

enum class CircadianRoutineOverride {
  Auto,
  Morning,
  DaytimeFocus,
  EveningChill,
  LateNightSleepy
}

data class CircadianSlotProfile(
  val slot: CircadianRoutineSlot,
  val displayLabel: String,
  val baselineMood: CompanionMoodKind,
  val targetEnergy01: Float,
  val suggestedActivity: String,
  val allowsGentleAsmrInvitation: Boolean
)

data class CompanionVoiceProsodyModifiers(
  val rateMultiplier: Float,
  val pitchMultiplier: Float,
  val emotionHint: String
)

data class BondMilestoneReward(
  val requiredLevel: Int,
  val rewardId: String,
  val displayTitle: String,
  val episodeId: String?
)

/**
 * Deterministic Kotlin mirror of Desktop CircadianRoutineSchedule.cs & CompanionBondAndRoutineService.cs.
 * Ensures 1:1 parity for circadian slots, bond XP curve, additive milestone unlocks,
 * natural voice prosody clamping [0.90..1.08] rate / [0.95..1.06] pitch, and 1-line LLM context injection.
 */
object CompanionBondAndRoutineEngine {
  const val MIN_BOND_LEVEL = 1
  const val MAX_BOND_LEVEL = 20

  val DEFAULT_MOOD = CompanionMoodKind.Cozy
  const val DEFAULT_MOOD_SCORE_01 = 0.65f
  const val DEFAULT_ENERGY_01 = 0.75f
  val DEFAULT_ROUTINE_OVERRIDE = CircadianRoutineOverride.Auto

  const val MIN_PROSODY_RATE_MULTIPLIER = 0.90f
  const val MAX_PROSODY_RATE_MULTIPLIER = 1.08f
  const val MIN_PROSODY_PITCH_MULTIPLIER = 0.95f
  const val MAX_PROSODY_PITCH_MULTIPLIER = 1.06f

  const val REWARD_BOND_STARLIGHT_LANTERN = "reward_bond_starlight_lantern"
  const val REWARD_BOND_HEART_BOW_GESTURE = "reward_bond_heart_bow_gesture"
  const val REWARD_BOND_VELVET_RIBBON_ACCENT = "reward_bond_velvet_ribbon_accent"
  const val REWARD_BOND_CROWN_AURA = "reward_bond_crown_aura"

  const val BOND_EPISODE_1_ID = "bond_ep1_morning_tea_promises"
  const val BOND_EPISODE_2_ID = "bond_ep2_starlit_balcony_confessions"
  const val BOND_EPISODE_3_ID = "bond_ep3_midnight_study_warm_hands"

  val MILESTONES: List<BondMilestoneReward> = listOf(
    BondMilestoneReward(2, REWARD_BOND_STARLIGHT_LANTERN, "Starlight Lantern Accent", BOND_EPISODE_1_ID),
    BondMilestoneReward(4, REWARD_BOND_HEART_BOW_GESTURE, "Celebratory Heart-Bow Gesture", BOND_EPISODE_2_ID),
    BondMilestoneReward(6, REWARD_BOND_VELVET_RIBBON_ACCENT, "Velvet Starlight Ribbon Accent", BOND_EPISODE_3_ID),
    BondMilestoneReward(8, REWARD_BOND_CROWN_AURA, "Idol Starlight Crown Aura", null)
  )

  fun xpRequiredForLevel(level: Int): Int {
    val clamped = level.coerceIn(MIN_BOND_LEVEL, MAX_BOND_LEVEL)
    return 10 * (clamped - 1) * (clamped + 8)
  }

  fun levelFromXp(trustXp: Int): Int {
    val safeXp = trustXp.coerceAtLeast(0)
    var level = MIN_BOND_LEVEL
    for (candidate in (MIN_BOND_LEVEL + 1)..MAX_BOND_LEVEL) {
      if (safeXp >= xpRequiredForLevel(candidate)) {
        level = candidate
      } else {
        break
      }
    }
    return level
  }

  fun milestoneRewardsForLevel(bondLevel: Int): List<String> {
    val clamped = bondLevel.coerceIn(MIN_BOND_LEVEL, MAX_BOND_LEVEL)
    return MILESTONES
      .filter { clamped >= it.requiredLevel }
      .map { it.rewardId }
      .sorted()
  }

  fun resolveSlot(
    localNow: LocalDateTime = LocalDateTime.now(),
    overrideMode: CircadianRoutineOverride = CircadianRoutineOverride.Auto
  ): CircadianRoutineSlot {
    when (overrideMode) {
      CircadianRoutineOverride.Morning -> return CircadianRoutineSlot.Morning
      CircadianRoutineOverride.DaytimeFocus -> return CircadianRoutineSlot.DaytimeFocus
      CircadianRoutineOverride.EveningChill -> return CircadianRoutineSlot.EveningChill
      CircadianRoutineOverride.LateNightSleepy -> return CircadianRoutineSlot.LateNightSleepy
      CircadianRoutineOverride.Auto -> Unit
    }

    val minuteOfDay = localNow.hour * 60 + localNow.minute
    return when {
      minuteOfDay in (6 * 60) until (11 * 60) -> CircadianRoutineSlot.Morning
      minuteOfDay in (11 * 60) until (18 * 60) -> CircadianRoutineSlot.DaytimeFocus
      minuteOfDay in (18 * 60) until (22 * 60 + 30) -> CircadianRoutineSlot.EveningChill
      else -> CircadianRoutineSlot.LateNightSleepy
    }
  }

  fun resolveSlot(
    clockProvider: () -> LocalDateTime,
    overrideMode: CircadianRoutineOverride = CircadianRoutineOverride.Auto
  ): CircadianRoutineSlot = resolveSlot(clockProvider(), overrideMode)

  fun getSlotProfile(slot: CircadianRoutineSlot): CircadianSlotProfile = when (slot) {
    CircadianRoutineSlot.Morning -> CircadianSlotProfile(
      slot = slot,
      displayLabel = "Morning",
      baselineMood = CompanionMoodKind.Joyful,
      targetEnergy01 = 0.88f,
      suggestedActivity = "SippingTea",
      allowsGentleAsmrInvitation = false
    )
    CircadianRoutineSlot.DaytimeFocus -> CircadianSlotProfile(
      slot = slot,
      displayLabel = "Daytime",
      baselineMood = CompanionMoodKind.Focused,
      targetEnergy01 = 0.78f,
      suggestedActivity = "WorkingFocus",
      allowsGentleAsmrInvitation = false
    )
    CircadianRoutineSlot.EveningChill -> CircadianSlotProfile(
      slot = slot,
      displayLabel = "Evening",
      baselineMood = CompanionMoodKind.Cozy,
      targetEnergy01 = 0.62f,
      suggestedActivity = "SeatedIdle",
      allowsGentleAsmrInvitation = false
    )
    CircadianRoutineSlot.LateNightSleepy -> CircadianSlotProfile(
      slot = slot,
      displayLabel = "Late Night",
      baselineMood = CompanionMoodKind.Sleepy,
      targetEnergy01 = 0.34f,
      suggestedActivity = "AsmrHeadRest",
      allowsGentleAsmrInvitation = true
    )
  }

  fun computeVoiceProsodyModifiers(
    mood: CompanionMoodKind,
    energy01: Float
  ): CompanionVoiceProsodyModifiers {
    val e = sanitizeUnitFloat(energy01, DEFAULT_ENERGY_01)
    val energyRateDelta = (e - 0.5f) * 0.10f
    val energyPitchDelta = (e - 0.5f) * 0.04f

    val (moodRateDelta, moodPitchDelta, emotionHint) = when (mood) {
      CompanionMoodKind.Joyful -> Triple(0.03f, 0.03f, "happy")
      CompanionMoodKind.Playful -> Triple(0.04f, 0.04f, "happy")
      CompanionMoodKind.Focused -> Triple(0.00f, -0.01f, "neutral")
      CompanionMoodKind.Shy -> Triple(-0.03f, 0.02f, "relaxed")
      CompanionMoodKind.Sleepy -> Triple(-0.07f, -0.03f, "relaxed")
      CompanionMoodKind.Cozy -> Triple(-0.02f, 0.00f, "relaxed")
    }

    val rate = (1.0f + energyRateDelta + moodRateDelta).coerceIn(
      MIN_PROSODY_RATE_MULTIPLIER,
      MAX_PROSODY_RATE_MULTIPLIER
    )
    val pitch = (1.0f + energyPitchDelta + moodPitchDelta).coerceIn(
      MIN_PROSODY_PITCH_MULTIPLIER,
      MAX_PROSODY_PITCH_MULTIPLIER
    )
    return CompanionVoiceProsodyModifiers(rate, pitch, emotionHint)
  }

  fun formatLlmContextLine(
    mood: CompanionMoodKind,
    energy01: Float,
    bondLevel: Int,
    routineSlot: CircadianRoutineSlot
  ): String {
    val pct = (sanitizeUnitFloat(energy01, DEFAULT_ENERGY_01) * 100f).roundToInt().coerceIn(0, 100)
    val lvl = bondLevel.coerceIn(MIN_BOND_LEVEL, MAX_BOND_LEVEL)
    return "[Companion State: Mood=${mood.name}, Energy=$pct%, Bond=Lv.$lvl, Routine=${routineSlot.name}]"
  }

  fun formatLlmContextLine(
    state: CompanionBondState,
    localNow: LocalDateTime = LocalDateTime.now()
  ): String {
    val safe = sanitize(state)
    val slot = resolveSlot(localNow, parseRoutineOverride(safe.routineOverride))
    return formatLlmContextLine(parseMood(safe.mood), safe.energy01, safe.bondLevel, slot)
  }

  fun formatBadgeSummary(
    slot: CircadianRoutineSlot,
    mood: CompanionMoodKind,
    energy01: Float,
    bondLevel: Int
  ): String {
    val pct = (sanitizeUnitFloat(energy01, DEFAULT_ENERGY_01) * 100f).roundToInt().coerceIn(0, 100)
    val lvl = bondLevel.coerceIn(MIN_BOND_LEVEL, MAX_BOND_LEVEL)
    return "${slot.displayLabel} • ${mood.name} • $pct% • Lv.$lvl"
  }

  fun parseMood(raw: String?): CompanionMoodKind {
    val clean = raw?.trim().orEmpty()
    return CompanionMoodKind.entries.firstOrNull { it.name.equals(clean, ignoreCase = true) }
      ?: DEFAULT_MOOD
  }

  fun normalizeMoodString(raw: String?): String = parseMood(raw).name

  fun parseRoutineOverride(raw: String?): CircadianRoutineOverride {
    val clean = raw?.trim().orEmpty()
    return CircadianRoutineOverride.entries.firstOrNull { it.name.equals(clean, ignoreCase = true) }
      ?: DEFAULT_ROUTINE_OVERRIDE
  }

  fun normalizeRoutineOverrideString(raw: String?): String = parseRoutineOverride(raw).name

  fun sanitizeUnitFloat(value: Float, fallback: Float): Float {
    return if (value.isFinite()) value.coerceIn(0f, 1f) else fallback.coerceIn(0f, 1f)
  }

  fun sanitize(input: CompanionBondState?): CompanionBondState {
    val src = input ?: CompanionBondState()
    val safeXp = src.trustXp.coerceIn(0, 10_000_000)
    val computedLevel = levelFromXp(safeXp)
    val safeLevel = maxOf(src.bondLevel, computedLevel).coerceIn(MIN_BOND_LEVEL, MAX_BOND_LEVEL)
    val cleanRewards = src.unlockedRewardIds
      .asSequence()
      .map { it.replace("\r", " ").replace("\n", " ").trim().take(64) }
      .filter { it.isNotEmpty() }
      .distinct()
      .sorted()
      .take(64)
      .toList()

    return CompanionBondState(
      mood = normalizeMoodString(src.mood),
      moodScore01 = sanitizeUnitFloat(src.moodScore01, DEFAULT_MOOD_SCORE_01),
      energy01 = sanitizeUnitFloat(src.energy01, DEFAULT_ENERGY_01),
      trustXp = safeXp,
      bondLevel = safeLevel,
      dailyStreakDays = src.dailyStreakDays.coerceIn(0, 36500),
      lastInteractionUtcMs = src.lastInteractionUtcMs.coerceAtLeast(0L),
      stateUpdatedUtcMs = src.stateUpdatedUtcMs.coerceAtLeast(0L),
      unlockedRewardIds = cleanRewards,
      routineOverride = normalizeRoutineOverrideString(src.routineOverride)
    )
  }

  fun reconcileMilestoneRewards(input: CompanionBondState): CompanionBondState {
    val safe = sanitize(input)
    val expected = milestoneRewardsForLevel(safe.bondLevel)
    val mergedRewards = (safe.unlockedRewardIds + expected).distinct().sorted()
    return safe.copy(unlockedRewardIds = mergedRewards)
  }

  fun applyInteractionBoost(
    current: CompanionBondState,
    interactionKind: String,
    nowUtcMs: Long = System.currentTimeMillis(),
    localDate: LocalDate = Instant.ofEpochMilli(nowUtcMs).atZone(ZoneId.systemDefault()).toLocalDate(),
    xpOverride: Int? = null
  ): CompanionBondState {
    val safe = sanitize(current)
    val kind = interactionKind.trim().lowercase()
    val (baseXp, mood, moodDelta, energyDelta) = when {
      kind.contains("headpat") || kind.contains("hair") -> Quad(10, CompanionMoodKind.Cozy, 0.14f, 0.05f)
      kind.contains("prop") || kind.contains("tea") || kind.contains("snack") || kind.contains("plush") ->
        Quad(
          14,
          if (kind.contains("tea")) CompanionMoodKind.Cozy else CompanionMoodKind.Joyful,
          0.16f,
          if (kind.contains("tea") || kind.contains("snack")) 0.10f else 0.05f
        )
      kind.contains("cheek") || kind.contains("face") || kind.contains("hand") -> Quad(12, CompanionMoodKind.Shy, 0.16f, 0.06f)
      kind.contains("toy") || kind.contains("catch") -> Quad(12, CompanionMoodKind.Playful, 0.18f, 0.08f)
      kind.contains("room") || kind.contains("anchor") || kind.contains("lamp") || kind.contains("window") ->
        Quad(8, CompanionMoodKind.Playful, 0.10f, 0.04f)
      kind.contains("focus") || kind.contains("pomodoro") -> Quad(25, CompanionMoodKind.Joyful, 0.20f, -0.04f)
      kind.contains("chat") -> Quad(8, CompanionMoodKind.Joyful, 0.10f, 0.03f)
      else -> Quad(6, CompanionMoodKind.Joyful, 0.08f, 0.03f)
    }

    val xpDelta = (xpOverride ?: baseXp).coerceAtLeast(0)
    val newStreak = computeUpdatedStreak(safe.lastInteractionUtcMs, safe.dailyStreakDays, localDate)
    val newXp = (safe.trustXp + xpDelta).coerceIn(0, 10_000_000)
    val newLevel = maxOf(safe.bondLevel, levelFromXp(newXp)).coerceIn(MIN_BOND_LEVEL, MAX_BOND_LEVEL)
    val updated = safe.copy(
      mood = mood.name,
      moodScore01 = (safe.moodScore01 + moodDelta).coerceIn(0f, 1f),
      energy01 = (safe.energy01 + energyDelta).coerceIn(0f, 1f),
      trustXp = newXp,
      bondLevel = newLevel,
      dailyStreakDays = newStreak,
      lastInteractionUtcMs = maxOf(safe.lastInteractionUtcMs, nowUtcMs),
      stateUpdatedUtcMs = maxOf(safe.stateUpdatedUtcMs + 1L, nowUtcMs)
    )
    return reconcileMilestoneRewards(updated)
  }

  fun applyDecay(
    current: CompanionBondState,
    elapsedMinutes: Float,
    localNow: LocalDateTime = LocalDateTime.now(),
    nowUtcMs: Long = System.currentTimeMillis()
  ): CompanionBondState {
    if (elapsedMinutes <= 0f) return sanitize(current)
    val safe = sanitize(current)
    val slot = resolveSlot(localNow, parseRoutineOverride(safe.routineOverride))
    val profile = getSlotProfile(slot)

    val alpha = (1.0 - exp((-elapsedMinutes / 90f).toDouble())).toFloat().coerceIn(0f, 1f)
    val nextEnergy = (safe.energy01 + (profile.targetEnergy01 - safe.energy01) * alpha).coerceIn(0f, 1f)
    val nextMoodScore = (safe.moodScore01 + (0.58f - safe.moodScore01) * (alpha * 0.85f)).coerceIn(0f, 1f)
    val nextMood = if (elapsedMinutes >= 20f || (slot == CircadianRoutineSlot.LateNightSleepy && nextEnergy <= 0.45f)) {
      profile.baselineMood.name
    } else {
      safe.mood
    }
    return safe.copy(
      mood = nextMood,
      moodScore01 = nextMoodScore,
      energy01 = nextEnergy,
      stateUpdatedUtcMs = maxOf(safe.stateUpdatedUtcMs, nowUtcMs)
    )
  }

  fun cycleRoutineOverride(
    current: CompanionBondState,
    nowUtcMs: Long = System.currentTimeMillis()
  ): CompanionBondState {
    val safe = sanitize(current)
    val nextOverride = when (parseRoutineOverride(safe.routineOverride)) {
      CircadianRoutineOverride.Auto -> CircadianRoutineOverride.Morning
      CircadianRoutineOverride.Morning -> CircadianRoutineOverride.DaytimeFocus
      CircadianRoutineOverride.DaytimeFocus -> CircadianRoutineOverride.EveningChill
      CircadianRoutineOverride.EveningChill -> CircadianRoutineOverride.LateNightSleepy
      CircadianRoutineOverride.LateNightSleepy -> CircadianRoutineOverride.Auto
    }
    val nextSlot = resolveSlot(LocalDateTime.now(), nextOverride)
    val profile = getSlotProfile(nextSlot)
    return if (nextOverride == CircadianRoutineOverride.Auto) {
      safe.copy(
        routineOverride = nextOverride.name,
        stateUpdatedUtcMs = maxOf(safe.stateUpdatedUtcMs + 1L, nowUtcMs)
      )
    } else {
      safe.copy(
        routineOverride = nextOverride.name,
        mood = profile.baselineMood.name,
        energy01 = (safe.energy01 + (profile.targetEnergy01 - safe.energy01) * 0.65f).coerceIn(0f, 1f),
        stateUpdatedUtcMs = maxOf(safe.stateUpdatedUtcMs + 1L, nowUtcMs)
      )
    }
  }

  private fun computeUpdatedStreak(
    lastInteractionUtcMs: Long,
    currentStreak: Int,
    todayLocal: LocalDate
  ): Int {
    if (lastInteractionUtcMs <= 0L) return maxOf(1, currentStreak)
    return runCatching {
      val prevDate = Instant.ofEpochMilli(lastInteractionUtcMs).atZone(ZoneId.systemDefault()).toLocalDate()
      val diff = ChronoUnit.DAYS.between(prevDate, todayLocal).toInt()
      when {
        diff == 1 -> (currentStreak + 1).coerceIn(1, 36500)
        diff > 1 -> 1
        else -> maxOf(1, currentStreak)
      }
    }.getOrDefault(maxOf(1, currentStreak))
  }

  private data class Quad(
    val xp: Int,
    val mood: CompanionMoodKind,
    val moodDelta: Float,
    val energyDelta: Float
  )
}

package com.joyfulpascal.companion.ai

import kotlin.math.ceil
import kotlin.math.exp
import kotlin.math.roundToInt
import kotlinx.serialization.Serializable

/**
 * Feature #17 (C6) Bio-Synchronized ASMR Sleep Sanctuary engine.
 * 1:1 pure Kotlin mirror of shared C# SleepSanctuaryContracts.cs.
 *
 * STRICT PRIVACY INVARIANT:
 * - [SleepSanctuaryPreferences] persists user cadence & timer preferences ONLY.
 * - Optional mic-paced RMS envelopes, tap-tempo timestamps, or Health Connect HRV/HR
 *   readings live strictly in RAM and are never serialized to disk.
 */
@Serializable
enum class SleepBreathPreset {
  Coherent55,
  Relaxed478,
  Box4444,
  GentleDefault,
  AdaptiveBioSync
}

@Serializable
enum class SleepSanctuaryStage {
  Inactive,
  Settling,
  BreathEntrainment,
  SleepFade,
  SilentSleep
}

@Serializable
enum class SleepBioSourceKind {
  NoneZeroHardware,
  ManualTapTempo,
  MicPacedRms,
  LanHrvScalar,
  HealthConnectHrv
}

@Serializable
data class SleepSanctuaryPreferences(
  val schemaVersion: Int = 1,
  val preset: SleepBreathPreset = SleepBreathPreset.Coherent55,
  val timerMinutes: Int = SleepSanctuarySolver.DEFAULT_TIMER_MINUTES,
  val fadeOutMinutes: Int = SleepSanctuarySolver.DEFAULT_FADE_MINUTES,
  val allowMicPacedBreathing: Boolean = false,
  val allowLanHrvScalar: Boolean = false,
  val allowHealthConnectHrv: Boolean = false,
  val allowAmbientHearthDim: Boolean = false,
  val softenNightLamp: Boolean = true,
  val pinkSleepBedLevel01: Float = 0.28f,
  val lullabyWarmthLevel01: Float = 0.65f
) {
  fun sanitized(): SleepSanctuaryPreferences {
    val safeTimer = timerMinutes.coerceIn(SleepSanctuarySolver.MIN_TIMER_MINUTES, SleepSanctuarySolver.MAX_TIMER_MINUTES)
    val maxFade = minOf(SleepSanctuarySolver.MAX_FADE_MINUTES, maxOf(SleepSanctuarySolver.MIN_FADE_MINUTES, safeTimer - 1))
    val safeFade = fadeOutMinutes.coerceIn(SleepSanctuarySolver.MIN_FADE_MINUTES, maxFade)
    return copy(
      schemaVersion = if (schemaVersion <= 0) 1 else schemaVersion,
      timerMinutes = safeTimer,
      fadeOutMinutes = safeFade,
      pinkSleepBedLevel01 = SleepSanctuarySolver.sanitize01(pinkSleepBedLevel01, 0.28f),
      lullabyWarmthLevel01 = SleepSanctuarySolver.sanitize01(lullabyWarmthLevel01, 0.65f)
    )
  }
}

/**
 * Strictly ephemeral RAM-only relaxation cue sample. Never persisted to disk.
 */
data class SleepBioSignalSample(
  val sourceKind: SleepBioSourceKind = SleepBioSourceKind.NoneZeroHardware,
  val relaxationIndex01: Float = SleepSanctuarySolver.UNAVAILABLE_BIO_SCALAR,
  val measuredBreathRateHz: Float = 0f,
  val sampleEpochSec: Double = 0.0
) {
  val sanitizedRelaxation01: Float
    get() = if (!relaxationIndex01.isFinite() || relaxationIndex01 < 0f) {
      SleepSanctuarySolver.UNAVAILABLE_BIO_SCALAR
    } else {
      relaxationIndex01.coerceIn(0f, 1f)
    }

  val sanitizedMeasuredBreathHz: Float
    get() = if (!measuredBreathRateHz.isFinite() || measuredBreathRateHz <= 0f) {
      0f
    } else {
      measuredBreathRateHz.coerceIn(SleepSanctuarySolver.MIN_BREATH_RATE_HZ, SleepSanctuarySolver.MAX_BREATH_RATE_HZ)
    }

  val hasSignal: Boolean
    get() = sourceKind != SleepBioSourceKind.NoneZeroHardware &&
      (sanitizedRelaxation01 >= 0f || sanitizedMeasuredBreathHz > 0f)

  fun isFresh(nowEpochSec: Double, maxAgeSec: Double = SleepSanctuarySolver.BIO_SAMPLE_STALE_SECONDS): Boolean {
    if (!hasSignal) return false
    if (!sampleEpochSec.isFinite() || !nowEpochSec.isFinite() || sampleEpochSec <= 0.0 || nowEpochSec <= 0.0) return false
    val age = nowEpochSec - sampleEpochSec
    return age in -5.0..maxAgeSec
  }

  companion object {
    val UNAVAILABLE = SleepBioSignalSample()
  }
}

data class SleepSanctuaryEvaluation(
  val stage: SleepSanctuaryStage = SleepSanctuaryStage.Inactive,
  val activePreset: SleepBreathPreset = SleepBreathPreset.Coherent55,
  val targetBreathRateHz: Float = 0f,
  val breathCyclePhase01: Float = 0f,
  val breathCueLabel: String = "Ready",
  val elapsedSeconds: Float = 0f,
  val remainingSeconds: Float = SleepSanctuarySolver.DEFAULT_TIMER_MINUTES * 60f,
  val audioFadeGain01: Float = 0f,
  val lullabyWarmth01: Float = 0f,
  val pinkSleepBed01: Float = 0f,
  val warmthTintR: Float = 1f,
  val warmthTintG: Float = 1f,
  val warmthTintB: Float = 1f,
  val warmthTintActive: Boolean = false,
  val ambientHearthKelvin: Int = SleepSanctuarySolver.AMBIENT_HEARTH_MAX_KELVIN,
  val ambientHearthBrightness01: Float = 0f,
  val activeBioSource: SleepBioSourceKind = SleepBioSourceKind.NoneZeroHardware,
  val effectiveRelaxation01: Float = SleepSanctuarySolver.UNAVAILABLE_BIO_SCALAR,
  val shouldLockAsmrPose: Boolean = false,
  val shouldMuteEndChime: Boolean = true,
  val statusSummary: String = "Ready · Coherent 5.5 BPM (25m)"
)

data class RmsBreathEstimate(
  val breathRateHz: Float,
  val relaxation01: Float
)

object SleepSanctuarySolver {
  const val MIN_BREATH_RATE_HZ = 0.0526f
  const val MAX_BREATH_RATE_HZ = 0.30f
  const val ADAPTIVE_MIN_BREATH_RATE_HZ = 0.06f
  const val ADAPTIVE_MAX_BREATH_RATE_HZ = 0.24f

  const val COHERENT_55_HZ = 0.0917f
  const val RELAXED_478_HZ = 0.0526f
  const val BOX_4444_HZ = 0.0625f
  const val GENTLE_DEFAULT_HZ = 0.12f

  const val MIN_TIMER_MINUTES = 5
  const val MAX_TIMER_MINUTES = 90
  const val DEFAULT_TIMER_MINUTES = 25
  const val MIN_FADE_MINUTES = 1
  const val MAX_FADE_MINUTES = 20
  const val DEFAULT_FADE_MINUTES = 6
  const val SETTLING_DURATION_SECONDS = 90f

  const val UNAVAILABLE_BIO_SCALAR = -1f
  const val BIO_SAMPLE_STALE_SECONDS = 45.0
  const val MAX_WARMTH_TINT_DEVIATION = 0.18f
  const val MIN_WARMTH_CHANNEL = 1f - MAX_WARMTH_TINT_DEVIATION
  const val MAX_WARMTH_CHANNEL = 1f + MAX_WARMTH_TINT_DEVIATION
  const val AMBIENT_HEARTH_MAX_HZ = 10f
  const val AMBIENT_HEARTH_MIN_INTERVAL_MS = 100L
  const val AMBIENT_HEARTH_MIN_KELVIN = 2200
  const val AMBIENT_HEARTH_MAX_KELVIN = 2700
  const val EXPONENTIAL_FADE_DECAY_K = 4.0

  const val NON_MEDICAL_WELLNESS_NOTICE =
    "Wellness wind-down companion only — not a medical device or sleep disorder treatment. Optional breath or HRV cues stay in RAM only and are never saved to disk."

  fun sanitize01(value: Float, fallback: Float): Float {
    if (!value.isFinite()) return fallback
    return value.coerceIn(0f, 1f)
  }

  fun resolvePresetBaseHz(preset: SleepBreathPreset): Float = when (preset) {
    SleepBreathPreset.Coherent55 -> COHERENT_55_HZ
    SleepBreathPreset.Relaxed478 -> RELAXED_478_HZ
    SleepBreathPreset.Box4444 -> BOX_4444_HZ
    SleepBreathPreset.GentleDefault -> GENTLE_DEFAULT_HZ
    SleepBreathPreset.AdaptiveBioSync -> COHERENT_55_HZ
  }

  fun formatPresetLabel(preset: SleepBreathPreset): String = when (preset) {
    SleepBreathPreset.Coherent55 -> "Coherent 5.5 BPM"
    SleepBreathPreset.Relaxed478 -> "4-7-8 Relaxed"
    SleepBreathPreset.Box4444 -> "Box 4-4-4-4"
    SleepBreathPreset.GentleDefault -> "Gentle 7.2 BPM"
    SleepBreathPreset.AdaptiveBioSync -> "Adaptive Bio-Sync"
  }

  fun computeAdaptiveBreathRateHz(relaxationIndex01: Float, measuredBreathHz: Float): Float {
    val hasRelax = relaxationIndex01.isFinite() && relaxationIndex01 >= 0f
    val hasMeasured = measuredBreathHz.isFinite() && measuredBreathHz > 0f
    if (!hasRelax && !hasMeasured) return COHERENT_55_HZ

    var relaxHz = COHERENT_55_HZ
    if (hasRelax) {
      val r = relaxationIndex01.coerceIn(0f, 1f)
      relaxHz = 0.15f + (0.075f - 0.15f) * r
    }
    if (hasMeasured) {
      val clamped = measuredBreathHz.coerceIn(MIN_BREATH_RATE_HZ, MAX_BREATH_RATE_HZ)
      val paced = (clamped * 0.88f).coerceIn(ADAPTIVE_MIN_BREATH_RATE_HZ, ADAPTIVE_MAX_BREATH_RATE_HZ)
      if (!hasRelax) return paced
      return (0.55f * relaxHz + 0.45f * paced).coerceIn(ADAPTIVE_MIN_BREATH_RATE_HZ, ADAPTIVE_MAX_BREATH_RATE_HZ)
    }
    return relaxHz.coerceIn(ADAPTIVE_MIN_BREATH_RATE_HZ, ADAPTIVE_MAX_BREATH_RATE_HZ)
  }

  fun computeExponentialFadeGain(progress01: Float): Float {
    if (!progress01.isFinite() || progress01 <= 0f) return 1f
    if (progress01 >= 1f) return 0f
    val expNegK = exp(-EXPONENTIAL_FADE_DECAY_K)
    val numer = exp(-EXPONENTIAL_FADE_DECAY_K * progress01.toDouble()) - expNegK
    val denom = 1.0 - expNegK
    return (numer / denom).toFloat().coerceIn(0f, 1f)
  }

  fun evaluateBreathCue(preset: SleepBreathPreset, cyclePhase01: Float): String {
    val p = wrap01(cyclePhase01)
    return when (preset) {
      SleepBreathPreset.Relaxed478 -> when {
        p < (4f / 19f) -> "Inhale softly (4s)"
        p < (11f / 19f) -> "Hold gently (7s)"
        else -> "Exhale slowly (8s)"
      }
      SleepBreathPreset.Box4444 -> when {
        p < 0.25f -> "Inhale (4s)"
        p < 0.50f -> "Hold softly (4s)"
        p < 0.75f -> "Exhale (4s)"
        else -> "Rest (4s)"
      }
      else -> if (p < 0.45f) "Inhale softly" else "Exhale slowly"
    }
  }

  fun evaluate(
    prefs: SleepSanctuaryPreferences,
    isActive: Boolean,
    elapsedSeconds: Float,
    forceFadeNow: Boolean,
    fadeStartElapsedSec: Float,
    bioSample: SleepBioSignalSample,
    nowEpochSec: Double,
    breathCyclePhase01: Float
  ): SleepSanctuaryEvaluation {
    val safePrefs = prefs.sanitized()
    if (!isActive) {
      return SleepSanctuaryEvaluation(
        stage = SleepSanctuaryStage.Inactive,
        activePreset = safePrefs.preset,
        targetBreathRateHz = 0f,
        breathCyclePhase01 = 0f,
        breathCueLabel = "Ready",
        elapsedSeconds = 0f,
        remainingSeconds = safePrefs.timerMinutes * 60f,
        audioFadeGain01 = 0f,
        lullabyWarmth01 = 0f,
        pinkSleepBed01 = 0f,
        warmthTintR = 1f,
        warmthTintG = 1f,
        warmthTintB = 1f,
        warmthTintActive = false,
        ambientHearthKelvin = AMBIENT_HEARTH_MAX_KELVIN,
        ambientHearthBrightness01 = 0f,
        activeBioSource = SleepBioSourceKind.NoneZeroHardware,
        effectiveRelaxation01 = UNAVAILABLE_BIO_SCALAR,
        shouldLockAsmrPose = false,
        shouldMuteEndChime = true,
        statusSummary = "Ready · ${formatPresetLabel(safePrefs.preset)} (${safePrefs.timerMinutes}m)"
      )
    }

    val safeElapsed = if (!elapsedSeconds.isFinite()) 0f else maxOf(0f, elapsedSeconds)
    var totalSec = safePrefs.timerMinutes * 60f
    val fadeDurSec = minOf(safePrefs.fadeOutMinutes * 60f, maxOf(30f, totalSec * 0.5f))

    var effectiveFadeStart = totalSec - fadeDurSec
    if (forceFadeNow) {
      val safeForceStart = if (!fadeStartElapsedSec.isFinite()) safeElapsed else maxOf(0f, fadeStartElapsedSec)
      effectiveFadeStart = minOf(effectiveFadeStart, safeForceStart)
      totalSec = minOf(totalSec, effectiveFadeStart + fadeDurSec)
    }

    val remaining = maxOf(0f, totalSec - safeElapsed)
    val settlingDur = minOf(SETTLING_DURATION_SECONDS, maxOf(15f, effectiveFadeStart * 0.25f))

    val stage: SleepSanctuaryStage
    val audioFadeGain: Float
    val dimProgress: Float
    when {
      safeElapsed >= totalSec -> {
        stage = SleepSanctuaryStage.SilentSleep
        audioFadeGain = 0f
        dimProgress = 1f
      }
      safeElapsed >= effectiveFadeStart -> {
        stage = SleepSanctuaryStage.SleepFade
        val fadeProgress = if (fadeDurSec > 0.01f) ((safeElapsed - effectiveFadeStart) / fadeDurSec).coerceIn(0f, 1f) else 1f
        audioFadeGain = computeExponentialFadeGain(fadeProgress)
        dimProgress = lerp(0.55f, 1.0f, fadeProgress)
      }
      safeElapsed < settlingDur -> {
        stage = SleepSanctuaryStage.Settling
        audioFadeGain = 1f
        val sp = if (settlingDur > 0.01f) (safeElapsed / settlingDur).coerceIn(0f, 1f) else 1f
        dimProgress = lerp(0.15f, 0.35f, sp)
      }
      else -> {
        stage = SleepSanctuaryStage.BreathEntrainment
        audioFadeGain = 1f
        val span = maxOf(1f, effectiveFadeStart - settlingDur)
        val prog = ((safeElapsed - settlingDur) / span).coerceIn(0f, 1f)
        dimProgress = lerp(0.35f, 0.55f, prog)
      }
    }

    val bioAllowed = isBioSourceAllowed(bioSample.sourceKind, safePrefs)
    val bioFresh = bioAllowed && bioSample.isFresh(nowEpochSec)
    val activeSource = if (bioFresh) bioSample.sourceKind else SleepBioSourceKind.NoneZeroHardware
    val effRelax = if (bioFresh) bioSample.sanitizedRelaxation01 else UNAVAILABLE_BIO_SCALAR

    val baseTargetHz = if (safePrefs.preset == SleepBreathPreset.AdaptiveBioSync) {
      if (bioFresh) computeAdaptiveBreathRateHz(bioSample.sanitizedRelaxation01, bioSample.sanitizedMeasuredBreathHz)
      else COHERENT_55_HZ
    } else {
      resolvePresetBaseHz(safePrefs.preset)
    }

    val rawTargetHz = when (stage) {
      SleepSanctuaryStage.Settling -> {
        val sp = if (settlingDur > 0.01f) (safeElapsed / settlingDur).coerceIn(0f, 1f) else 1f
        lerp(minOf(0.16f, baseTargetHz * 1.25f), baseTargetHz, sp)
      }
      SleepSanctuaryStage.SilentSleep -> maxOf(MIN_BREATH_RATE_HZ, baseTargetHz * 0.90f)
      else -> baseTargetHz
    }
    val targetHz = rawTargetHz.coerceIn(MIN_BREATH_RATE_HZ, MAX_BREATH_RATE_HZ)

    val phase01 = wrap01(breathCyclePhase01)
    val cue = if (stage == SleepSanctuaryStage.SilentSleep) "Silent sleep" else evaluateBreathCue(safePrefs.preset, phase01)

    val lullaby = safePrefs.lullabyWarmthLevel01 * audioFadeGain
    val pinkBed = safePrefs.pinkSleepBedLevel01 * audioFadeGain

    var tintR = 1f
    var tintG = 1f
    var tintB = 1f
    val tintActive = safePrefs.softenNightLamp
    if (tintActive) {
      tintR = lerp(1.04f, 0.92f, dimProgress).coerceIn(MIN_WARMTH_CHANNEL, MAX_WARMTH_CHANNEL)
      tintG = lerp(0.95f, 0.86f, dimProgress).coerceIn(MIN_WARMTH_CHANNEL, MAX_WARMTH_CHANNEL)
      tintB = lerp(0.86f, 0.82f, dimProgress).coerceIn(MIN_WARMTH_CHANNEL, MAX_WARMTH_CHANNEL)
    }

    val hearthKelvin = lerp(AMBIENT_HEARTH_MAX_KELVIN.toFloat(), AMBIENT_HEARTH_MIN_KELVIN.toFloat(), dimProgress).roundToInt()
    val hearthBright = lerp(0.42f, 0.05f, dimProgress).coerceIn(0.05f, 0.45f)

    val remMin = ceil((remaining / 60f).toDouble()).toInt()
    val bioTag = if (activeSource == SleepBioSourceKind.NoneZeroHardware) "Zero-HW" else activeSource.name
    val bpmFormatted = String.format(java.util.Locale.US, "%.1f", targetHz * 60f)
    val stageText = if (stage == SleepSanctuaryStage.SilentSleep) {
      "Silent Sleep (0% audio)"
    } else {
      "${stage.name} · ${remMin}m left · $bpmFormatted BPM ($bioTag)"
    }

    return SleepSanctuaryEvaluation(
      stage = stage,
      activePreset = safePrefs.preset,
      targetBreathRateHz = targetHz,
      breathCyclePhase01 = phase01,
      breathCueLabel = cue,
      elapsedSeconds = safeElapsed,
      remainingSeconds = remaining,
      audioFadeGain01 = audioFadeGain,
      lullabyWarmth01 = lullaby,
      pinkSleepBed01 = pinkBed,
      warmthTintR = tintR,
      warmthTintG = tintG,
      warmthTintB = tintB,
      warmthTintActive = tintActive,
      ambientHearthKelvin = hearthKelvin,
      ambientHearthBrightness01 = hearthBright,
      activeBioSource = activeSource,
      effectiveRelaxation01 = effRelax,
      shouldLockAsmrPose = true,
      shouldMuteEndChime = true,
      statusSummary = stageText
    )
  }

  fun isBioSourceAllowed(kind: SleepBioSourceKind, prefs: SleepSanctuaryPreferences): Boolean = when (kind) {
    SleepBioSourceKind.ManualTapTempo -> true
    SleepBioSourceKind.MicPacedRms -> prefs.allowMicPacedBreathing
    SleepBioSourceKind.LanHrvScalar -> prefs.allowLanHrvScalar
    SleepBioSourceKind.HealthConnectHrv -> prefs.allowHealthConnectHrv
    SleepBioSourceKind.NoneZeroHardware -> false
  }

  fun estimateBreathCadenceFromRmsEnvelope(
    rmsHistory: FloatArray,
    count: Int,
    sampleIntervalSec: Float
  ): RmsBreathEstimate? {
    if (count < 12 || !sampleIntervalSec.isFinite() || sampleIntervalSec <= 0.005f) return null
    val n = minOf(count, rmsHistory.size)
    var sum = 0.0
    var maxVal = 0f
    for (i in 0 until n) {
      val v = if (!rmsHistory[i].isFinite()) 0f else maxOf(0f, rmsHistory[i])
      sum += v
      if (v > maxVal) maxVal = v
    }
    if (maxVal < 0.015f) return null
    val mean = (sum / n).toFloat()
    val threshold = mean + (maxVal - mean) * 0.35f
    val minPeakSep = maxOf(2, (2.5f / sampleIntervalSec).roundToInt())

    var lastPeakIdx = -minPeakSep - 1
    var intervalCount = 0
    var intervalSumSec = 0.0
    for (i in 1 until n - 1) {
      val prev = sanitizeNonNegative(rmsHistory[i - 1])
      val cur = sanitizeNonNegative(rmsHistory[i])
      val next = sanitizeNonNegative(rmsHistory[i + 1])
      if (cur >= threshold && cur >= prev && cur > next && (i - lastPeakIdx) >= minPeakSep) {
        if (lastPeakIdx >= 0) {
          val dtSec = (i - lastPeakIdx) * sampleIntervalSec
          if (dtSec in 2.8f..18.5f) {
            intervalSumSec += dtSec
            intervalCount++
          }
        }
        lastPeakIdx = i
      }
    }
    if (intervalCount < 1) return null
    val avgPeriod = intervalSumSec / intervalCount
    if (avgPeriod <= 0.01) return null
    val hz = (1.0 / avgPeriod).toFloat().coerceIn(MIN_BREATH_RATE_HZ, MAX_BREATH_RATE_HZ)
    val relax = (1f - inverseLerp(0.075f, 0.24f, hz)).coerceIn(0f, 1f)
    return RmsBreathEstimate(hz, relax)
  }

  fun normalizeHrvAndHrToRelaxationScalar(rmssdMs: Float, heartRateBpm: Float): Float {
    val hasHrv = rmssdMs.isFinite() && rmssdMs > 0f
    val hasHr = heartRateBpm.isFinite() && heartRateBpm > 25f && heartRateBpm < 220f
    if (!hasHrv && !hasHr) return UNAVAILABLE_BIO_SCALAR
    val hrvScore = if (hasHrv) inverseLerp(18f, 95f, rmssdMs).coerceIn(0f, 1f) else 0.5f
    val hrScore = if (hasHr) (1f - inverseLerp(52f, 96f, heartRateBpm)).coerceIn(0f, 1f) else 0.5f
    return when {
      hasHrv && hasHr -> (0.65f * hrvScore + 0.35f * hrScore).coerceIn(0f, 1f)
      hasHrv -> hrvScore
      else -> hrScore
    }
  }

  fun shouldAllowAmbientHearthUpdate(lastUpdateMs: Long, nowMs: Long): Boolean {
    if (lastUpdateMs <= 0L) return true
    return (nowMs - lastUpdateMs) >= AMBIENT_HEARTH_MIN_INTERVAL_MS
  }

  fun wrap01(value: Float): Float {
    if (!value.isFinite()) return 0f
    val w = value % 1f
    return if (w < 0f) w + 1f else w
  }

  private fun lerp(a: Float, b: Float, t: Float): Float = a + (b - a) * t.coerceIn(0f, 1f)

  private fun inverseLerp(a: Float, b: Float, v: Float): Float {
    if (b == a) return 0f
    return ((v - a) / (b - a)).coerceIn(0f, 1f)
  }

  private fun sanitizeNonNegative(v: Float): Float = if (v.isFinite()) maxOf(0f, v) else 0f
}

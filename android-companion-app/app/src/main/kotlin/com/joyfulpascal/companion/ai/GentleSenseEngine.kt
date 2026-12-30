package com.joyfulpascal.companion.ai

import java.util.Locale
import kotlin.math.ceil
import kotlin.math.floor
import kotlin.math.sqrt
import kotlinx.serialization.Serializable

/**
 * Feature #23 (F4) — Zero-Cloud Vocal & Cadence Fatigue Guardian ("Gentle Sense").
 * 1:1 Kotlin mirror of packages-shared/com.joyfulpascal.miyuki.core/Runtime/GentleSenseContracts.cs
 * and tests/golden/f4_gentle_sense_vectors.json.
 * Zero GPU VRAM; <0.5% CPU; strictly RAM-only transient ring buffers; opt-in MasterOptIn = OFF.
 */
enum class GentleSenseSensitivityProfile(val wire: String) {
  Standard("standard"),
  WideCadence("wide_cadence"),
  QuietMinimal("quiet_minimal");

  companion object {
    fun parse(raw: String?): GentleSenseSensitivityProfile = when (raw?.trim()?.lowercase()) {
      WideCadence.wire -> WideCadence
      QuietMinimal.wire -> QuietMinimal
      else -> Standard
    }
  }
}

enum class GentleSenseTier(val wire: String) {
  Inactive("inactive"),
  WarmingUp("warming_up"),
  Fresh("fresh"),
  MildDrift("mild_drift"),
  RestRecommended("rest_recommended")
}

/**
 * Persisted preferences ONLY. Zero biometric samples, audio frames, or timestamps stored on disk.
 */
@Serializable
data class GentleSensePreferences(
  val schemaVersion: Int = 1,
  val masterOptIn: Boolean = false,
  val vocalProsodyEnabled: Boolean = true,
  val cadenceTimestampsEnabled: Boolean = true,
  val feedMoodWeatherEnabled: Boolean = true,
  val gentleBreakNudgesEnabled: Boolean = true,
  val sensitivityProfile: String = GentleSenseSensitivityProfile.Standard.wire,
  val nudgeCooldownMinutes: Int = 25,
  val calibratedF0CvBaseline: Float = 0.14f,
  val calibratedCadenceCvBaseline: Float = 0.45f,
  val updatedAtUtcMs: Long = 0L
) {
  fun sanitized(): GentleSensePreferences = copy(
    schemaVersion = 1,
    sensitivityProfile = GentleSenseSensitivityProfile.parse(sensitivityProfile).wire,
    nudgeCooldownMinutes = nudgeCooldownMinutes.coerceIn(15, 180),
    calibratedF0CvBaseline = if (calibratedF0CvBaseline.isFinite()) calibratedF0CvBaseline.coerceIn(0.06f, 0.30f) else 0.14f,
    calibratedCadenceCvBaseline = if (calibratedCadenceCvBaseline.isFinite()) calibratedCadenceCvBaseline.coerceIn(0.20f, 1.20f) else 0.45f,
    updatedAtUtcMs = updatedAtUtcMs.coerceAtLeast(0L)
  )
}

data class GentleSenseVocalFeatureSample(
  val epochSec: Double,
  val f0Hz: Float,
  val rms01: Float,
  val isVoiced: Boolean
)

data class GentleSenseEvaluation(
  val tier: GentleSenseTier = GentleSenseTier.Inactive,
  val hasSufficientSignal: Boolean = false,
  val fatigueScore01: Float = 0f,
  val relaxationIndex01: Float = -1f,
  val vocalFlatness01: Float = 0f,
  val cadenceIrregularity01: Float = 0f,
  val sessionDuration01: Float = 0f,
  val lateNight01: Float = 0f,
  val vocalSampleCount: Int = 0,
  val cadenceSampleCount: Int = 0,
  val warmthTintR: Float = 1f,
  val warmthTintG: Float = 1f,
  val warmthTintB: Float = 1f,
  val shouldSuggestGentleBreak: Boolean = false,
  val glassBoxSummary: String = "Gentle Sense is OFF (opt-in required). Zero vocal or cadence telemetry active.",
  val suggestedGentleNudge: String = ""
)

/**
 * Transient RAM-only circular feature buffer. Never serialized to disk; zeroed on purge().
 */
class GentleSenseRamWindow {
  companion object {
    const val MAX_VOCAL_SAMPLES = 32
    const val MAX_CADENCE_TIMESTAMPS = 96
    const val WINDOW_HORIZON_SECONDS = 180.0
    const val MIN_CADENCE_GAP_SECONDS = 0.03
    const val MAX_ACTIVE_INTERVAL_SECONDS = 8.0
  }

  private val vocalRing = arrayOfNulls<GentleSenseVocalFeatureSample>(MAX_VOCAL_SAMPLES)
  private var vocalHead = 0
  private var vocalCount = 0

  private val cadenceRing = DoubleArray(MAX_CADENCE_TIMESTAMPS)
  private var cadenceHead = 0
  private var cadenceCount = 0
  private var lastCadenceEpochSec = Double.NEGATIVE_INFINITY

  val vocalSampleCount: Int get() = vocalCount
  val cadenceTimestampCount: Int get() = cadenceCount

  fun pushVocalSample(sample: GentleSenseVocalFeatureSample) {
    if (!sample.epochSec.isFinite()) return
    vocalRing[vocalHead] = sample
    vocalHead = (vocalHead + 1) % MAX_VOCAL_SAMPLES
    if (vocalCount < MAX_VOCAL_SAMPLES) vocalCount++
  }

  fun pushCadenceTimestamp(epochSec: Double) {
    if (!epochSec.isFinite() || epochSec < 0.0) return
    if (cadenceCount > 0 && epochSec < lastCadenceEpochSec) return
    if (cadenceCount > 0 && (epochSec - lastCadenceEpochSec) < MIN_CADENCE_GAP_SECONDS) return
    cadenceRing[cadenceHead] = epochSec
    cadenceHead = (cadenceHead + 1) % MAX_CADENCE_TIMESTAMPS
    if (cadenceCount < MAX_CADENCE_TIMESTAMPS) cadenceCount++
    lastCadenceEpochSec = epochSec
  }

  fun collectActiveVocalSamples(nowEpochSec: Double): List<GentleSenseVocalFeatureSample> {
    if (vocalCount == 0) return emptyList()
    val out = ArrayList<GentleSenseVocalFeatureSample>(vocalCount)
    val start = (vocalHead - vocalCount + MAX_VOCAL_SAMPLES) % MAX_VOCAL_SAMPLES
    val cutoff = nowEpochSec - WINDOW_HORIZON_SECONDS
    for (i in 0 until vocalCount) {
      val s = vocalRing[(start + i) % MAX_VOCAL_SAMPLES] ?: continue
      if (s.epochSec >= cutoff && s.epochSec <= nowEpochSec + 1.0) {
        out.add(s)
      }
    }
    return out
  }

  fun collectActiveCadenceIntervals(nowEpochSec: Double): List<Float> {
    if (cadenceCount < 2) return emptyList()
    val out = ArrayList<Float>(cadenceCount)
    val start = (cadenceHead - cadenceCount + MAX_CADENCE_TIMESTAMPS) % MAX_CADENCE_TIMESTAMPS
    val cutoff = nowEpochSec - WINDOW_HORIZON_SECONDS
    var prev = Double.NaN
    for (i in 0 until cadenceCount) {
      val ts = cadenceRing[(start + i) % MAX_CADENCE_TIMESTAMPS]
      if (ts < cutoff || ts > nowEpochSec + 1.0) continue
      if (!prev.isNaN()) {
        val dt = ts - prev
        if (dt >= MIN_CADENCE_GAP_SECONDS && dt <= MAX_ACTIVE_INTERVAL_SECONDS) {
          out.add(dt.toFloat())
        }
      }
      prev = ts
    }
    return out
  }

  fun purgeVocal() {
    vocalRing.fill(null)
    vocalHead = 0
    vocalCount = 0
  }

  fun purgeCadence() {
    cadenceRing.fill(0.0)
    cadenceHead = 0
    cadenceCount = 0
    lastCadenceEpochSec = Double.NEGATIVE_INFINITY
  }

  fun purge() {
    purgeVocal()
    purgeCadence()
  }
}

object GentleSenseSolver {
  const val MIN_VOICED_HZ = 85f
  const val MAX_VOICED_HZ = 420f
  const val MIN_VOICED_RMS = 0.012f
  const val MIN_AUTOCORR_VOICING = 0.45f
  const val MAX_VOICED_ZCR = 0.35f
  const val MIN_VOICED_FRAMES_FOR_SIGNAL = 4
  const val MIN_CADENCE_INTERVALS_FOR_SIGNAL = 6
  const val MAX_WARMTH_TINT_DEVIATION = 0.18f

  const val NON_DIAGNOSTIC_NOTICE =
    "Gentle Sense uses transient RAM-only acoustic & timing heuristics on your device—zero cloud, zero keystroke content, zero medical diagnosis."

  fun analyzeVocalPcmFrame(
    monoSamples: FloatArray,
    offset: Int,
    length: Int,
    sampleRate: Int,
    epochSec: Double
  ): GentleSenseVocalFeatureSample {
    if (length < 128 || offset < 0 || offset + length > monoSamples.size || sampleRate < 8000) {
      return GentleSenseVocalFeatureSample(epochSec, 0f, 0f, false)
    }

    var sum = 0.0
    for (i in 0 until length) {
      val s = monoSamples[offset + i]
      if (s.isFinite()) sum += s
    }
    val mean = (sum / length).toFloat()

    var energy = 0.0
    var crossings = 0
    var prev = 0f
    for (i in 0 until length) {
      val raw = monoSamples[offset + i]
      val v = (if (raw.isFinite()) raw else 0f) - mean
      energy += (v * v).toDouble()
      if (i > 0 && ((prev >= 0f && v < 0f) || (prev < 0f && v >= 0f))) {
        crossings++
      }
      prev = v
    }

    val rms = sqrt(energy / length).toFloat()
    val rms01 = (rms * 4.0f).coerceIn(0f, 1f)
    val zcr = crossings.toFloat() / (length - 1).toFloat()

    if (rms < MIN_VOICED_RMS || zcr > MAX_VOICED_ZCR || energy <= 1e-9) {
      return GentleSenseVocalFeatureSample(epochSec, 0f, rms01, false)
    }

    val minLag = maxOf(8, floor((sampleRate / MAX_VOICED_HZ).toDouble()).toInt())
    val maxLag = minOf(length / 2, ceil((sampleRate / MIN_VOICED_HZ).toDouble()).toInt())
    if (minLag >= maxLag) {
      return GentleSenseVocalFeatureSample(epochSec, 0f, rms01, false)
    }

    val lagCount = maxLag - minLag + 1
    val corrs = DoubleArray(lagCount)
    var globalBestIdx = -1
    var maxCorr = 0.0
    for (idx in 0 until lagCount) {
      val lag = minLag + idx
      var dot = 0.0
      var e0 = 0.0
      var e1 = 0.0
      val n = length - lag
      for (i in 0 until n) {
        val rawA = monoSamples[offset + i]
        val rawB = monoSamples[offset + i + lag]
        val a = (if (rawA.isFinite()) rawA else 0f) - mean
        val b = (if (rawB.isFinite()) rawB else 0f) - mean
        dot += (a * b).toDouble()
        e0 += (a * a).toDouble()
        e1 += (b * b).toDouble()
      }
      val denom = sqrt(e0 * e1)
      val corr = if (denom > 1e-9) dot / denom else 0.0
      corrs[idx] = corr
      if (corr > maxCorr) {
        maxCorr = corr
        globalBestIdx = idx
      }
    }

    if (globalBestIdx < 0 || maxCorr < MIN_AUTOCORR_VOICING) {
      return GentleSenseVocalFeatureSample(epochSec, 0f, rms01, false)
    }

    // First-peak selection (>= 90% of global peak) + 3-point parabolic interpolation avoids 2T/3T octave-down errors.
    val peakThreshold = maxOf(MIN_AUTOCORR_VOICING.toDouble(), maxCorr * 0.90)
    var chosenIdx = -1
    for (idx in 1 until lagCount - 1) {
      val c = corrs[idx]
      if (c >= peakThreshold && c >= corrs[idx - 1] && c >= corrs[idx + 1]) {
        chosenIdx = idx
        break
      }
    }
    if (chosenIdx < 0) {
      chosenIdx = globalBestIdx
    }

    var refinedLag = (minLag + chosenIdx).toDouble()
    if (chosenIdx > 0 && chosenIdx < lagCount - 1) {
      val cPrev = corrs[chosenIdx - 1]
      val cMid = corrs[chosenIdx]
      val cNext = corrs[chosenIdx + 1]
      val quadDenom = cPrev - 2.0 * cMid + cNext
      if (kotlin.math.abs(quadDenom) > 1e-12) {
        val delta = (0.5 * (cPrev - cNext) / quadDenom).coerceIn(-0.5, 0.5)
        refinedLag += delta
      }
    }

    val f0Hz = if (refinedLag > 1.0) (sampleRate.toDouble() / refinedLag).toFloat() else 0f
    if (f0Hz < MIN_VOICED_HZ || f0Hz > MAX_VOICED_HZ) {
      return GentleSenseVocalFeatureSample(epochSec, 0f, rms01, false)
    }
    return GentleSenseVocalFeatureSample(epochSec, f0Hz, rms01, true)
  }

  fun analyzePcm16LeBytes(pcm16Bytes: ByteArray, sampleRate: Int, epochSec: Double): GentleSenseVocalFeatureSample {
    val totalSamples = pcm16Bytes.size / 2
    val safeSr = sampleRate.coerceIn(8000, 96000)
    val targetWin = ((safeSr * 40) / 1000).coerceIn(640, 2048)
    val winLen = minOf(totalSamples, targetWin)
    if (winLen < 128) return GentleSenseVocalFeatureSample(epochSec, 0f, 0f, false)

    // Scan up to 4 non-overlapping windows so leading silence doesn't mask speech and high sample rates stay accurate.
    val floats = FloatArray(winLen)
    var bestSample = GentleSenseVocalFeatureSample(epochSec, 0f, 0f, false)
    var scanned = 0
    var sampleOffset = 0
    while (sampleOffset + winLen <= totalSamples && scanned < 4) {
      for (i in 0 until winLen) {
        val byteIdx = (sampleOffset + i) * 2
        val lo = pcm16Bytes[byteIdx].toInt() and 0xFF
        val hi = pcm16Bytes[byteIdx + 1].toInt()
        val s16 = (hi shl 8) or lo
        floats[i] = s16 / 32768f
      }
      val candidate = analyzeVocalPcmFrame(floats, 0, winLen, safeSr, epochSec + (sampleOffset.toDouble() / safeSr))
      if (candidate.isVoiced && (!bestSample.isVoiced || candidate.rms01 > bestSample.rms01)) {
        bestSample = candidate
      }
      sampleOffset += winLen
      scanned++
    }
    return bestSample
  }

  fun evaluate(
    prefs: GentleSensePreferences?,
    activeVocal: List<GentleSenseVocalFeatureSample>,
    activeCadenceIntervalsSec: List<Float>,
    continuousSessionMinutes: Float,
    localHour: Int,
    nowEpochSec: Double,
    lastNudgeEpochSec: Double,
    isAsmrActive: Boolean,
    isFullscreenDndActive: Boolean
  ): GentleSenseEvaluation {
    val safePrefs = (prefs ?: GentleSensePreferences()).sanitized()
    if (!safePrefs.masterOptIn) {
      return GentleSenseEvaluation(
        tier = GentleSenseTier.Inactive,
        hasSufficientSignal = false,
        fatigueScore01 = 0f,
        relaxationIndex01 = -1f,
        glassBoxSummary = "Gentle Sense is OFF (opt-in required). Zero vocal or cadence telemetry active."
      )
    }

    val profile = GentleSenseSensitivityProfile.parse(safePrefs.sensitivityProfile)

    // 1. Vocal flatness
    var vocalFlatness = 0f
    var voicedCount = 0
    var f0Count = 0
    if (safePrefs.vocalProsodyEnabled && activeVocal.isNotEmpty()) {
      var f0Sum = 0.0
      var rmsSum = 0.0
      for (s in activeVocal) {
        if (!s.isVoiced) continue
        voicedCount++
        rmsSum += s.rms01.coerceIn(0f, 1f).toDouble()
        if (s.f0Hz in MIN_VOICED_HZ..MAX_VOICED_HZ) {
          f0Count++
          f0Sum += s.f0Hz.toDouble()
        }
      }

      if (f0Count >= MIN_VOICED_FRAMES_FOR_SIGNAL) {
        val f0Mean = f0Sum / f0Count
        var sqDiff = 0.0
        for (s in activeVocal) {
          if (!s.isVoiced || s.f0Hz !in MIN_VOICED_HZ..MAX_VOICED_HZ) continue
          val d = s.f0Hz - f0Mean
          sqDiff += d * d
        }
        val f0Std = sqrt(sqDiff / f0Count)
        val f0Cv = if (f0Mean > 1.0) (f0Std / f0Mean).toFloat() else 0f
        val baseCv = safePrefs.calibratedF0CvBaseline
        val flatFromPitch = ((baseCv - f0Cv) / maxOf(0.05f, baseCv * 0.80f)).coerceIn(0f, 1f)
        val meanRms = (rmsSum / voicedCount).toFloat()
        val rmsDroop = ((0.35f - meanRms) / 0.28f).coerceIn(0f, 1f)
        vocalFlatness = (flatFromPitch * 0.80f + rmsDroop * 0.20f).coerceIn(0f, 1f)
      } else if (voicedCount >= MIN_VOICED_FRAMES_FOR_SIGNAL) {
        val meanRms = (rmsSum / voicedCount).toFloat()
        var rmsVarSum = 0.0
        for (s in activeVocal) {
          if (!s.isVoiced) continue
          val d = s.rms01.coerceIn(0f, 1f) - meanRms
          rmsVarSum += (d * d).toDouble()
        }
        val rmsStd = sqrt(rmsVarSum / voicedCount).toFloat()
        val rmsFlat = ((0.12f - rmsStd) / 0.10f).coerceIn(0f, 1f)
        val rmsDroop = ((0.35f - meanRms) / 0.28f).coerceIn(0f, 1f)
        vocalFlatness = (rmsFlat * 0.65f + rmsDroop * 0.35f).coerceIn(0f, 1f)
      }
    }

    // 2. Cadence burst/pause irregularity
    var cadenceIrreg = 0f
    val cadenceCount = if (safePrefs.cadenceTimestampsEnabled) activeCadenceIntervalsSec.size else 0
    if (cadenceCount >= MIN_CADENCE_INTERVALS_FOR_SIGNAL) {
      var sum = 0.0
      var slowPauseCount = 0
      for (rawIv in activeCadenceIntervalsSec) {
        val iv = rawIv.coerceIn(0.03f, 8.0f)
        sum += iv.toDouble()
        if (iv >= 1.8f) slowPauseCount++
      }
      val mean = sum / cadenceCount
      var varSum = 0.0
      for (rawIv in activeCadenceIntervalsSec) {
        val iv = rawIv.coerceIn(0.03f, 8.0f)
        val d = iv - mean
        varSum += d * d
      }
      val cv = if (mean > 1e-4) (sqrt(varSum / cadenceCount) / mean).toFloat() else 0f
      val pauseFrac = slowPauseCount.toFloat() / cadenceCount.toFloat()
      val toleranceMul = when (profile) {
        GentleSenseSensitivityProfile.WideCadence -> 1.65f
        GentleSenseSensitivityProfile.QuietMinimal -> 1.40f
        GentleSenseSensitivityProfile.Standard -> 1.00f
      }
      val baseCadenceCv = safePrefs.calibratedCadenceCvBaseline * toleranceMul
      val cvExcess = ((cv - baseCadenceCv) / maxOf(0.25f, baseCadenceCv * 1.10f)).coerceIn(0f, 1f)
      val pauseExcess = ((pauseFrac - 0.18f * toleranceMul) / 0.40f).coerceIn(0f, 1f)
      cadenceIrreg = (cvExcess * 0.68f + pauseExcess * 0.32f).coerceIn(0f, 1f)
    }

    val hasVocalSignal = safePrefs.vocalProsodyEnabled && voicedCount >= MIN_VOICED_FRAMES_FOR_SIGNAL
    val hasCadenceSignal = safePrefs.cadenceTimestampsEnabled && cadenceCount >= MIN_CADENCE_INTERVALS_FOR_SIGNAL
    if (!hasVocalSignal && !hasCadenceSignal) {
      return GentleSenseEvaluation(
        tier = GentleSenseTier.WarmingUp,
        hasSufficientSignal = false,
        fatigueScore01 = 0f,
        relaxationIndex01 = -1f,
        vocalSampleCount = voicedCount,
        cadenceSampleCount = cadenceCount,
        glassBoxSummary = "Warming up in RAM (vocal $voicedCount/$MIN_VOICED_FRAMES_FOR_SIGNAL, cadence $cadenceCount/$MIN_CADENCE_INTERVALS_FOR_SIGNAL). Waiting for enough samples before adapting."
      )
    }

    val safeSessionMins = if (continuousSessionMinutes.isFinite()) continuousSessionMinutes.coerceAtLeast(0f) else 0f
    val sessionFactor = ((safeSessionMins - 45f) / 75f).coerceIn(0f, 1f)

    val h = ((localHour % 24) + 24) % 24
    val lateNightFactor = if (h >= 23 || h < 5) 0.55f else 0f

    val wVocal = if (hasVocalSignal) 0.44f else 0f
    val wCadence = if (hasCadenceSignal) 0.34f else 0f
    val wSession = 0.14f
    val wNight = 0.08f
    val totalW = wVocal + wCadence + wSession + wNight
    val rawScore = if (totalW > 1e-4f) {
      (vocalFlatness * wVocal + cadenceIrreg * wCadence + sessionFactor * wSession + lateNightFactor * wNight) / totalW
    } else 0f
    val fatigue01 = rawScore.coerceIn(0f, 1f)

    val restThreshold = when (profile) {
      GentleSenseSensitivityProfile.WideCadence -> 0.72f
      GentleSenseSensitivityProfile.QuietMinimal -> 0.78f
      GentleSenseSensitivityProfile.Standard -> 0.58f
    }
    val mildThreshold = maxOf(0.32f, restThreshold - 0.20f)
    val tier = when {
      fatigue01 >= restThreshold -> GentleSenseTier.RestRecommended
      fatigue01 >= mildThreshold -> GentleSenseTier.MildDrift
      else -> GentleSenseTier.Fresh
    }

    val warmBlend = when (tier) {
      GentleSenseTier.RestRecommended -> 0.90f
      GentleSenseTier.MildDrift -> 0.45f
      else -> 0f
    }
    val tintR = (1f + 0.08f * warmBlend).coerceIn(1f - MAX_WARMTH_TINT_DEVIATION, 1f + MAX_WARMTH_TINT_DEVIATION)
    val tintG = (1f + 0.01f * warmBlend).coerceIn(1f - MAX_WARMTH_TINT_DEVIATION, 1f + MAX_WARMTH_TINT_DEVIATION)
    val tintB = (1f - 0.09f * warmBlend).coerceIn(1f - MAX_WARMTH_TINT_DEVIATION, 1f + MAX_WARMTH_TINT_DEVIATION)

    val minCooldownSec = maxOf(
      if (profile == GentleSenseSensitivityProfile.QuietMinimal) 45.0 * 60.0 else 15.0 * 60.0,
      safePrefs.nudgeCooldownMinutes * 60.0
    )
    val inCooldown = lastNudgeEpochSec > 0.0 && (nowEpochSec - lastNudgeEpochSec) < minCooldownSec
    val shouldNudge = tier == GentleSenseTier.RestRecommended &&
      safePrefs.gentleBreakNudgesEnabled &&
      !isAsmrActive &&
      !isFullscreenDndActive &&
      !inCooldown

    var nudgeText = if (shouldNudge) {
      "Your pace sounds a little quieter than usual—want to warm up the desk light and take a 5-minute breather?"
    } else ""
    if (nudgeText.isNotEmpty()) {
      nudgeText = LanternGuardrailsSolver.auditCompanionReply(nudgeText, null).sanitizedReply
    }

    val parts = ArrayList<String>(4)
    if (hasVocalSignal) parts.add(String.format(Locale.US, "vocal flatness %.0f%%", vocalFlatness * 100f))
    if (hasCadenceSignal) parts.add(String.format(Locale.US, "cadence pauses %.0f%%", cadenceIrreg * 100f))
    if (safeSessionMins >= 45f) parts.add(String.format(Locale.US, "%.0fm steady session", safeSessionMins))
    if (lateNightFactor > 0f) parts.add("late-night hours")
    val factorList = if (parts.isNotEmpty()) parts.joinToString(" • ") else "steady baseline"
    val glassBox = String.format(
      Locale.US,
      "Why (%s, %.0f%% load, %s): %s. RAM-only heuristics.",
      tier.wire,
      fatigue01 * 100f,
      profile.wire,
      factorList
    )

    return GentleSenseEvaluation(
      tier = tier,
      hasSufficientSignal = true,
      fatigueScore01 = fatigue01,
      relaxationIndex01 = if (safePrefs.feedMoodWeatherEnabled) (1f - fatigue01).coerceIn(0f, 1f) else -1f,
      vocalFlatness01 = vocalFlatness,
      cadenceIrregularity01 = cadenceIrreg,
      sessionDuration01 = sessionFactor,
      lateNight01 = lateNightFactor,
      vocalSampleCount = voicedCount,
      cadenceSampleCount = cadenceCount,
      warmthTintR = tintR,
      warmthTintG = tintG,
      warmthTintB = tintB,
      shouldSuggestGentleBreak = shouldNudge,
      glassBoxSummary = glassBox,
      suggestedGentleNudge = nudgeText
    )
  }
}

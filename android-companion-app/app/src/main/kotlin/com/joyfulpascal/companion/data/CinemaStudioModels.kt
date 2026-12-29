package com.joyfulpascal.companion.data

import kotlinx.serialization.Serializable
import kotlin.math.abs
import kotlin.math.max
import kotlin.math.min
import kotlin.math.pow
import kotlin.math.roundToInt

/**
 * Round 3 (#11 / U16): Non-Linear AI MV Timeline 2.0 &amp; Cinematic Photo Studio 2.0
 * data models + deterministic Centripetal Catmull-Rom (alpha=0.5) spline evaluator
 * matching tests/golden/u16_cinema_mv_photo2_vectors.json.
 */
@Serializable
data class CinemaCameraKeyframe(
  val keyframeId: String = "kf_0",
  val beat: Float = 0f,
  val position: List<Float> = listOf(0f, 1.25f, 2.4f),
  val target: List<Float> = listOf(0f, 1.0f, 0f),
  val fov: Float = 30f,
  val rollDeg: Float = 0f,
  val bokehEnabled: Boolean = false,
  val autoFocusEye: Boolean = true,
  val focusDistance: Float = 2.0f,
  val aperture: Float = 2.8f,
  val focalLength: Float = 50f,
  val hardCut: Boolean = false
) {
  fun sanitized(): CinemaCameraKeyframe = copy(
    keyframeId = keyframeId.trim().ifEmpty { "kf_0" },
    beat = finiteOr(beat, 0f).coerceAtLeast(0f),
    position = sanitizeVec3(position, listOf(0f, 1.25f, 2.4f)),
    target = sanitizeVec3(target, listOf(0f, 1.0f, 0f)),
    fov = finiteOr(fov, 30f).coerceIn(12f, 95f),
    rollDeg = finiteOr(rollDeg, 0f).coerceIn(-45f, 45f),
    focusDistance = finiteOr(focusDistance, 2.0f).coerceIn(0.35f, 12f),
    aperture = finiteOr(aperture, 2.8f).coerceIn(1.8f, 8.0f),
    focalLength = finiteOr(focalLength, 50f).coerceIn(35f, 85f)
  )
}

@Serializable
data class CinemaCueEvent(
  val cueId: String = "cue_0",
  val beat: Float = 0f,
  val durationBeats: Float = 0f,
  val kind: String = "Expression",
  val payload: String = "",
  val floatValue: Float = 1.0f
) {
  fun sanitized(): CinemaCueEvent = copy(
    cueId = cueId.trim().ifEmpty { "cue_0" },
    beat = finiteOr(beat, 0f).coerceAtLeast(0f),
    durationBeats = finiteOr(durationBeats, 0f).coerceAtLeast(0f),
    kind = kind.trim().ifEmpty { "Expression" },
    payload = payload.trim(),
    floatValue = finiteOr(floatValue, 1.0f).coerceIn(0f, 10f)
  )
}

@Serializable
data class CinemaTimelineDocument(
  val schemaVersion: Int = 1,
  val timelineId: String = "idol_showcase_timeline",
  val title: String = "Idol Showcase Timeline",
  val bpm: Float = 124f,
  val durationBeats: Float = 32f,
  val beatSnapDivision: Int = 4,
  val keyframes: List<CinemaCameraKeyframe> = defaultKeyframes(),
  val cues: List<CinemaCueEvent> = emptyList(),
  val updatedAtUtcMs: Long = 0L
) {
  fun sanitized(): CinemaTimelineDocument = copy(
    schemaVersion = 1,
    timelineId = timelineId.trim().ifEmpty { "idol_showcase_timeline" },
    title = title.trim().ifEmpty { "Idol Showcase Timeline" },
    bpm = finiteOr(bpm, 124f).coerceIn(40f, 240f),
    durationBeats = finiteOr(durationBeats, 32f).coerceIn(4f, 1024f),
    beatSnapDivision = normalizeSnapDivision(beatSnapDivision),
    keyframes = keyframes.map { it.sanitized() }.sortedBy { it.beat }.ifEmpty { defaultKeyframes() },
    cues = cues.map { it.sanitized() }.sortedBy { it.beat }
  )

  companion object {
    fun normalizeSnapDivision(div: Int): Int = when {
      div <= 0 -> 0
      div == 1 -> 1
      div == 2 -> 2
      div <= 4 -> 4
      else -> 8
    }

    fun defaultKeyframes(): List<CinemaCameraKeyframe> = listOf(
      CinemaCameraKeyframe("kf_open_wide", 0f, listOf(0f, 1.35f, 3.30f), listOf(0f, 0.96f, 0f), 34f, 0f, false, true, 3.2f, 4.0f, 50f, false),
      CinemaCameraKeyframe("kf_orbit_right", 8f, listOf(1.85f, 1.52f, 2.45f), listOf(0f, 1.04f, 0f), 30f, 3.2f, true, true, 2.6f, 2.8f, 55f, false),
      CinemaCameraKeyframe("kf_closeup_cut", 16f, listOf(0.18f, 1.32f, 1.25f), listOf(0f, 1.24f, 0f), 23f, 1.6f, true, true, 1.25f, 2.0f, 80f, true),
      CinemaCameraKeyframe("kf_finale_hero", 24f, listOf(-1.35f, 1.05f, 2.55f), listOf(0f, 1.08f, 0f), 31f, -2.2f, true, true, 2.7f, 2.6f, 58f, false)
    )
  }
}

@Serializable
data class CinemaStudioPrefsState(
  val schemaVersion: Int = 1,
  val activeTimeline: CinemaTimelineDocument = CinemaTimelineDocument(),
  val exportResolution: String = "1080p60",
  val exportCodec: String = "auto",
  val exportHdr10: Boolean = false,
  val photoAspectPreset: String = "Ratio16x9",
  val hdrBracketCount: Int = 3
) {
  fun sanitized(): CinemaStudioPrefsState = copy(
    schemaVersion = 1,
    activeTimeline = activeTimeline.sanitized(),
    exportResolution = if (exportResolution in VALID_RESOLUTIONS) exportResolution else "1080p60",
    exportCodec = if (exportCodec.lowercase() in VALID_CODECS) exportCodec.lowercase() else "auto",
    photoAspectPreset = if (photoAspectPreset in VALID_ASPECTS) photoAspectPreset else "Ratio16x9",
    hdrBracketCount = if (hdrBracketCount >= 5) 5 else 3
  )

  companion object {
    val VALID_RESOLUTIONS = setOf("1080p30", "1080p60", "1440p60", "4K60")
    val VALID_CODECS = setOf("auto", "av1", "hevc", "h264")
    val VALID_ASPECTS = setOf("Ratio16x9", "Ratio9x16", "Ratio1x1", "Ratio239x1")
  }
}

data class CinemaCameraSample(
  val position: List<Float>,
  val target: List<Float>,
  val fov: Float,
  val rollDeg: Float,
  val bokehEnabled: Boolean,
  val autoFocusEye: Boolean,
  val focusDistance: Float,
  val aperture: Float,
  val focalLength: Float,
  val shotChainIndex: Int,
  val isHardCutEntry: Boolean
)

object CinemaTimelineEvaluator {
  private const val ALPHA = 0.5
  private const val HARD_CUT_EPS = 1e-4f

  fun snapBeat(beat: Float, snapDivision: Int): Float {
    val safe = finiteOr(beat, 0f).coerceAtLeast(0f)
    if (snapDivision <= 0) return safe
    val div = CinemaTimelineDocument.normalizeSnapDivision(snapDivision)
    return (safe * div).roundToInt() / div.toFloat()
  }

  fun evaluateCamera(keyframes: List<CinemaCameraKeyframe>, beat: Float): CinemaCameraSample {
    val safeBeat = finiteOr(beat, 0f).coerceAtLeast(0f)
    if (keyframes.isEmpty()) {
      return CinemaCameraSample(
        listOf(0f, 1.25f, 2.4f), listOf(0f, 1.0f, 0f), 30f, 0f, false, true, 2.0f, 2.8f, 50f, 0, false
      )
    }

    val sorted = keyframes.map { it.sanitized() }.sortedBy { it.beat }
    val chains = mutableListOf<MutableList<CinemaCameraKeyframe>>()
    var cur = mutableListOf(sorted[0])
    for (i in 1 until sorted.size) {
      if (sorted[i].hardCut) {
        chains.add(cur)
        cur = mutableListOf(sorted[i])
      } else {
        cur.add(sorted[i])
      }
    }
    chains.add(cur)

    var activeChainIdx = 0
    for (ci in chains.indices) {
      if (safeBeat >= chains[ci][0].beat - 1e-6f) activeChainIdx = ci else break
    }
    val ch = chains[activeChainIdx]
    val isHardCutEntry = activeChainIdx > 0 && abs(safeBeat - ch[0].beat) <= HARD_CUT_EPS

    if (ch.size == 1 || safeBeat <= ch[0].beat) {
      return fromKeyframe(ch[0], activeChainIdx, isHardCutEntry)
    }
    if (safeBeat >= ch.last().beat) {
      return fromKeyframe(ch.last(), activeChainIdx, isHardCutEntry)
    }

    var segIdx = 0
    for (i in 0 until ch.size - 1) {
      if (ch[i].beat <= safeBeat && safeBeat <= ch[i + 1].beat) {
        segIdx = i
        break
      }
    }
    val k1 = ch[segIdx]
    val k2 = ch[segIdx + 1]
    val span = k2.beat - k1.beat
    val localT = if (span <= 1e-6f) 0f else ((safeBeat - k1.beat) / span).coerceIn(0f, 1f)

    val pos: List<Float>
    val tgt: List<Float>
    if (ch.size == 2) {
      pos = vLerp(k1.position, k2.position, localT.toDouble())
      tgt = vLerp(k1.target, k2.target, localT.toDouble())
    } else {
      val p1 = k1.position
      val p2 = k2.position
      val p0 = if (segIdx > 0) ch[segIdx - 1].position else vAdd(p1, vSub(p1, p2))
      val p3 = if (segIdx + 2 < ch.size) ch[segIdx + 2].position else vAdd(p2, vSub(p2, p1))
      pos = evalCentripetal(p0, p1, p2, p3, localT.toDouble())

      val t1 = k1.target
      val t2 = k2.target
      val t0 = if (segIdx > 0) ch[segIdx - 1].target else vAdd(t1, vSub(t1, t2))
      val t3 = if (segIdx + 2 < ch.size) ch[segIdx + 2].target else vAdd(t2, vSub(t2, t1))
      tgt = evalCentripetal(t0, t1, t2, t3, localT.toDouble())
    }

    val s = localT * localT * (3f - 2f * localT)
    return CinemaCameraSample(
      position = pos,
      target = tgt,
      fov = lerp(k1.fov, k2.fov, s),
      rollDeg = lerp(k1.rollDeg, k2.rollDeg, s),
      bokehEnabled = k1.bokehEnabled,
      autoFocusEye = k1.autoFocusEye,
      focusDistance = lerp(k1.focusDistance, k2.focusDistance, s),
      aperture = lerp(k1.aperture, k2.aperture, s),
      focalLength = lerp(k1.focalLength, k2.focalLength, s),
      shotChainIndex = activeChainIdx,
      isHardCutEntry = isHardCutEntry
    )
  }

  fun evaluateActiveCues(cues: List<CinemaCueEvent>, beat: Float): Map<String, CinemaCueEvent> {
    val safeBeat = finiteOr(beat, 0f).coerceAtLeast(0f)
    val ordered = cues.map { it.sanitized() }.sortedBy { it.beat }
    val active = linkedMapOf<String, CinemaCueEvent>()
    for (ev in ordered) {
      if (ev.beat > safeBeat + 1e-6f) break
      if (ev.durationBeats <= 0f || safeBeat < ev.beat + ev.durationBeats - 1e-6f) {
        active[ev.kind] = ev
      }
    }
    return active
  }

  private fun fromKeyframe(k: CinemaCameraKeyframe, chainIdx: Int, hardCutEntry: Boolean) = CinemaCameraSample(
    k.position, k.target, k.fov, k.rollDeg, k.bokehEnabled, k.autoFocusEye,
    k.focusDistance, k.aperture, k.focalLength, chainIdx, hardCutEntry
  )

  private fun lerp(a: Float, b: Float, t: Float): Float = a + (b - a) * t

  private fun vSub(a: List<Float>, b: List<Float>) = listOf(a[0] - b[0], a[1] - b[1], a[2] - b[2])
  private fun vAdd(a: List<Float>, b: List<Float>) = listOf(a[0] + b[0], a[1] + b[1], a[2] + b[2])
  private fun vLerp(a: List<Float>, b: List<Float>, w: Double): List<Float> {
    val iw = 1.0 - w
    return listOf(
      (a[0] * iw + b[0] * w).toFloat(),
      (a[1] * iw + b[1] * w).toFloat(),
      (a[2] * iw + b[2] * w).toFloat()
    )
  }

  private fun knotStep(a: List<Float>, b: List<Float>): Double {
    val dx = (b[0] - a[0]).toDouble()
    val dy = (b[1] - a[1]).toDouble()
    val dz = (b[2] - a[2]).toDouble()
    val dsq = dx * dx + dy * dy + dz * dz
    if (dsq < 1e-10) return 1e-3
    return max(1e-4, dsq.pow(ALPHA * 0.5))
  }

  private fun safeLerp(a: List<Float>, b: List<Float>, tA: Double, tB: Double, t: Double): List<Float> {
    val denom = tB - tA
    if (abs(denom) < 1e-6) return a
    return vLerp(a, b, (t - tA) / denom)
  }

  private fun evalCentripetal(
    p0: List<Float>,
    p1: List<Float>,
    p2: List<Float>,
    p3: List<Float>,
    t01: Double
  ): List<Float> {
    val clamped = min(1.0, max(0.0, t01))
    val t0 = 0.0
    val t1 = t0 + knotStep(p0, p1)
    val t2 = t1 + knotStep(p1, p2)
    val t3 = t2 + knotStep(p2, p3)
    val t = t1 + (t2 - t1) * clamped
    val a1 = safeLerp(p0, p1, t0, t1, t)
    val a2 = safeLerp(p1, p2, t1, t2, t)
    val a3 = safeLerp(p2, p3, t2, t3, t)
    val b1 = safeLerp(a1, a2, t0, t2, t)
    val b2 = safeLerp(a2, a3, t1, t3, t)
    return safeLerp(b1, b2, t1, t2, t)
  }
}

private fun finiteOr(v: Float, fallback: Float): Float = if (v.isNaN() || v.isInfinite()) fallback else v

private fun sanitizeVec3(raw: List<Float>, fallback: List<Float>): List<Float> {
  if (raw.size < 3) return fallback
  return listOf(finiteOr(raw[0], fallback[0]), finiteOr(raw[1], fallback[1]), finiteOr(raw[2], fallback[2]))
}

package com.joyfulpascal.companion.camera

import kotlin.math.abs
import kotlin.math.max
import kotlin.math.min

/**
 * Supported on-device front-camera mirrored companion gestures.
 */
enum class GestureMirrorKind(
  val displayName: String,
  val miyukiGesture: String,
  val miyukiEmotion: String,
  val bondXp: Int
) {
  WAVE(displayName = "Wave", miyukiGesture = "Wave", miyukiEmotion = "happy", bondXp = 6),
  NOD(displayName = "Nod", miyukiGesture = "Nod", miyukiEmotion = "relaxed", bondXp = 5),
  PEACE(displayName = "Peace", miyukiGesture = "Peace", miyukiEmotion = "happy", bondXp = 7)
}

data class GestureMirrorDetection(
  val gesture: GestureMirrorKind,
  val confidence: Float,
  val timestampMs: Long
)

/**
 * Privacy-hardened, pure-Kotlin, zero-dependency, 100% RAM-only on-device gesture classifier
 * operating strictly on raw 160x120 Y-plane luma ByteArrays.
 *
 * Privacy invariants:
 * - Zero disk I/O, zero network calls, zero Bitmap allocation, zero external model downloads.
 * - Retains ONLY a single internal 160x120 scratch previous-frame luma buffer in RAM,
 *   explicitly zeroed on [reset].
 */
class GestureMirrorAnalyzer(
  private val cooldownMs: Long = DEFAULT_COOLDOWN_MS,
  private val windowMs: Long = DEFAULT_WINDOW_MS,
  private val peaceMinHoldMs: Long = DEFAULT_PEACE_HOLD_MS,
  private val peaceMinFrames: Int = DEFAULT_PEACE_MIN_FRAMES
) {
  companion object {
    const val FRAME_WIDTH: Int = 160
    const val FRAME_HEIGHT: Int = 120
    const val FRAME_PIXELS: Int = FRAME_WIDTH * FRAME_HEIGHT
    const val DEFAULT_COOLDOWN_MS: Long = 2_000L
    const val DEFAULT_WINDOW_MS: Long = 1_500L
    const val DEFAULT_PEACE_HOLD_MS: Long = 400L
    const val DEFAULT_PEACE_MIN_FRAMES: Int = 6
    private const val MOTION_DIFF_THRESHOLD: Int = 18
  }

  private val prevLuma = ByteArray(FRAME_PIXELS)
  private var hasPrevFrame: Boolean = false
  private var prevMeanLuma: Float = 0f
  private var lastDetectionMs: Long = Long.MIN_VALUE

  // Wave temporal tracker (lateral upper-frame periodic oscillations)
  private var waveStartMs: Long = 0L
  private var lastWaveMotionMs: Long = 0L
  private var prevWaveX: Float = Float.NaN
  private var prevWaveY: Float = Float.NaN
  private var lastWaveDirSign: Int = 0
  private var waveReversals: Int = 0
  private var waveActiveFrames: Int = 0
  private var waveMinX: Float = 1f
  private var waveMaxX: Float = 0f

  // Nod temporal tracker (vertical center-head rhythmic motion)
  private var nodStartMs: Long = 0L
  private var lastNodMotionMs: Long = 0L
  private var prevNodX: Float = Float.NaN
  private var prevNodY: Float = Float.NaN
  private var lastNodDirSign: Int = 0
  private var nodReversals: Int = 0
  private var nodActiveFrames: Int = 0
  private var nodMinY: Float = 1f
  private var nodMaxY: Float = 0f

  // Peace / hand-raise temporal tracker (sustained bright high-contrast upper-quadrant silhouette hold)
  private var peaceHoldFrames: Int = 0
  private var peaceHoldStartMs: Long = 0L
  private var peaceHoldSide: Int = 0 // -1 left, +1 right
  // Static-scene latch: once Peace fires on a side, do not re-fire repeatedly until hand lowers or moves
  private var peaceLatchedSide: Int = 0
  private var peaceClearFrames: Int = 0

  /**
   * Immediately clears all temporal accumulators and wipes the in-RAM previous-frame luma scratch buffer.
   */
  fun reset() {
    prevLuma.fill(0)
    hasPrevFrame = false
    prevMeanLuma = 0f
    lastDetectionMs = Long.MIN_VALUE
    peaceLatchedSide = 0
    peaceClearFrames = 0
    resetWave()
    resetNod()
    resetPeace()
  }

  private fun resetWave() {
    waveStartMs = 0L
    lastWaveMotionMs = 0L
    prevWaveX = Float.NaN
    prevWaveY = Float.NaN
    lastWaveDirSign = 0
    waveReversals = 0
    waveActiveFrames = 0
    waveMinX = 1f
    waveMaxX = 0f
  }

  private fun resetNod() {
    nodStartMs = 0L
    lastNodMotionMs = 0L
    prevNodX = Float.NaN
    prevNodY = Float.NaN
    lastNodDirSign = 0
    nodReversals = 0
    nodActiveFrames = 0
    nodMinY = 1f
    nodMaxY = 0f
  }

  private fun resetPeace() {
    peaceHoldFrames = 0
    peaceHoldStartMs = 0L
    peaceHoldSide = 0
  }

  /**
   * Analyzes a single 160x120 Y-plane luma frame strictly in RAM.
   * Returns a [GestureMirrorDetection] when hysteresis & cooldown thresholds are satisfied, else null.
   */
  fun analyzeLumaFrame(
    luma: ByteArray,
    width: Int = FRAME_WIDTH,
    height: Int = FRAME_HEIGHT,
    timestampMs: Long
  ): GestureMirrorDetection? {
    if (width != FRAME_WIDTH || height != FRAME_HEIGHT || luma.size < FRAME_PIXELS) {
      return null
    }

    // 1. Compute global frame mean luma for illumination-normalized differencing (rejects global flicker/AE jumps)
    var totalSum = 0L
    for (i in 0 until FRAME_PIXELS) {
      totalSum += (luma[i].toInt() and 0xFF)
    }
    val curMean = totalSum.toFloat() / FRAME_PIXELS.toFloat()

    if (!hasPrevFrame) {
      luma.copyInto(prevLuma, destinationOffset = 0, startIndex = 0, endIndex = FRAME_PIXELS)
      prevMeanLuma = curMean
      hasPrevFrame = true
      return null
    }

    val deltaMean = curMean - prevMeanLuma

    // 2. Single pass over ROIs computing illumination-normalized motion centroids & quadrant silhouette stats
    // Upper Wave band: y in [4..72), x in [8..152)
    var upperMotionTotal = 0
    var upperPosMotionCount = 0
    var upperPosSumX = 0.0
    var upperPosSumY = 0.0
    var upperAbsSumX = 0.0
    var upperAbsSumY = 0.0

    // Center Nod box: x in [44..116), y in [14..98)
    var centerMotionTotal = 0
    var centerPosMotionCount = 0
    var centerPosSumX = 0.0
    var centerPosSumY = 0.0
    var centerAbsSumX = 0.0
    var centerAbsSumY = 0.0
    var sideBandMotionTotal = 0

    // Lower ambient band for Peace silhouette baseline: y in [78..114), x in [8..152)
    var lowerSum = 0L
    var lowerCount = 0

    // Upper-left (x in [6..66), y in [6..68)) & Upper-right (x in [94..154), y in [6..68)) motion counters
    var ulMotion = 0
    var urMotion = 0

    for (y in 4 until 114) {
      val rowOff = y * FRAME_WIDTH
      val inUpperWaveY = y < 72
      val inCenterNodY = y in 14 until 98
      val inQuadY = y in 6 until 68
      val inLowerY = y >= 78

      for (x in 6 until 154) {
        val idx = rowOff + x
        val cur = luma[idx].toInt() and 0xFF
        val prev = prevLuma[idx].toInt() and 0xFF
        val normDiff = (cur - prev) - deltaMean
        val absDiff = abs(normDiff)
        val isMotion = absDiff >= MOTION_DIFF_THRESHOLD

        if (inLowerY && x in 8 until 152) {
          lowerSum += cur
          lowerCount++
        }

        if (isMotion) {
          if (inUpperWaveY && x in 8 until 152) {
            upperMotionTotal++
            upperAbsSumX += x
            upperAbsSumY += y
            if (normDiff >= MOTION_DIFF_THRESHOLD) {
              upperPosMotionCount++
              upperPosSumX += x
              upperPosSumY += y
            }
          }
          if (inCenterNodY) {
            if (x in 44 until 116) {
              centerMotionTotal++
              centerAbsSumX += x
              centerAbsSumY += y
              if (normDiff >= MOTION_DIFF_THRESHOLD) {
                centerPosMotionCount++
                centerPosSumX += x
                centerPosSumY += y
              }
            } else if (x in 8 until 152) {
              sideBandMotionTotal++
            }
          }
          if (inQuadY) {
            if (x in 6 until 66) ulMotion++
            else if (x in 94 until 154) urMotion++
          }
        }
      }
    }

    // Save current frame into RAM scratch buffer before any early return
    luma.copyInto(prevLuma, destinationOffset = 0, startIndex = 0, endIndex = FRAME_PIXELS)
    prevMeanLuma = curMean

    // Cooldown gate (>= 2.0s after any recognized gesture)
    if (lastDetectionMs != Long.MIN_VALUE && (timestampMs - lastDetectionMs) < cooldownMs) {
      resetWave()
      resetNod()
      resetPeace()
      return null
    }

    // Expire stale temporal windows
    if (waveActiveFrames > 0 && (timestampMs - waveStartMs) > windowMs) {
      resetWave()
    }
    if (nodActiveFrames > 0 && (timestampMs - nodStartMs) > windowMs) {
      resetNod()
    }

    // 3. Evaluate WAVE (lateral periodic oscillation in upper frame)
    val upperArea = 144f * 68f
    val upperMotionFrac = upperMotionTotal / upperArea
    if (upperMotionFrac in 0.008f..0.55f) {
      val usePos = upperPosMotionCount >= 18
      val mx = ((if (usePos) upperPosSumX / upperPosMotionCount else upperAbsSumX / upperMotionTotal) / FRAME_WIDTH).toFloat()
      val my = ((if (usePos) upperPosSumY / upperPosMotionCount else upperAbsSumY / upperMotionTotal) / FRAME_HEIGHT).toFloat()
      if (waveActiveFrames == 0) {
        waveStartMs = timestampMs
        waveMinX = mx
        waveMaxX = mx
      } else {
        waveMinX = min(waveMinX, mx)
        waveMaxX = max(waveMaxX, mx)
      }
      if (!prevWaveX.isNaN()) {
        val dx = mx - prevWaveX
        val dy = my - prevWaveY
        if (abs(dx) >= 0.030f && abs(dx) > abs(dy) * 1.15f) {
          val dir = if (dx > 0f) 1 else -1
          if (lastWaveDirSign != 0 && dir != lastWaveDirSign) {
            waveReversals++
          }
          lastWaveDirSign = dir
          waveActiveFrames++
          lastWaveMotionMs = timestampMs
        }
      } else {
        waveActiveFrames = 1
        lastWaveMotionMs = timestampMs
      }
      prevWaveX = mx
      prevWaveY = my
    } else if (waveActiveFrames > 0 && (timestampMs - lastWaveMotionMs) > 450L) {
      resetWave()
    }

    val waveSpanX = (waveMaxX - waveMinX).coerceAtLeast(0f)
    if (waveReversals >= 2 && waveSpanX >= 0.14f && waveActiveFrames >= 4) {
      val confidence = (0.65f + (waveSpanX - 0.14f) * 1.2f).coerceIn(0.65f, 0.99f)
      return emitDetection(GestureMirrorKind.WAVE, confidence, timestampMs)
    }

    // 4. Evaluate NOD (vertical rhythmic center-head motion)
    val centerArea = 72f * 84f
    val centerMotionFrac = centerMotionTotal / centerArea
    val sideArea = 72f * 84f
    val sideMotionFrac = sideBandMotionTotal / sideArea
    if (centerMotionFrac in 0.008f..0.55f && centerMotionFrac >= sideMotionFrac * 1.15f) {
      val usePos = centerPosMotionCount >= 14
      val cx = ((if (usePos) centerPosSumX / centerPosMotionCount else centerAbsSumX / centerMotionTotal) / FRAME_WIDTH).toFloat()
      val cy = ((if (usePos) centerPosSumY / centerPosMotionCount else centerAbsSumY / centerMotionTotal) / FRAME_HEIGHT).toFloat()
      if (nodActiveFrames == 0) {
        nodStartMs = timestampMs
        nodMinY = cy
        nodMaxY = cy
      } else {
        nodMinY = min(nodMinY, cy)
        nodMaxY = max(nodMaxY, cy)
      }
      if (!prevNodY.isNaN()) {
        val dx = cx - prevNodX
        val dy = cy - prevNodY
        if (abs(dy) >= 0.025f && abs(dy) > abs(dx) * 1.25f) {
          val dir = if (dy > 0f) 1 else -1
          if (lastNodDirSign != 0 && dir != lastNodDirSign) {
            nodReversals++
          }
          lastNodDirSign = dir
          nodActiveFrames++
          lastNodMotionMs = timestampMs
        }
      } else {
        nodActiveFrames = 1
        lastNodMotionMs = timestampMs
      }
      prevNodX = cx
      prevNodY = cy
    } else if (nodActiveFrames > 0 && (timestampMs - lastNodMotionMs) > 450L) {
      resetNod()
    }

    val nodSpanY = (nodMaxY - nodMinY).coerceAtLeast(0f)
    if (nodReversals >= 2 && nodSpanY >= 0.06f && nodActiveFrames >= 4 && waveReversals < 2) {
      val confidence = (0.65f + (nodSpanY - 0.06f) * 2.0f).coerceIn(0.65f, 0.99f)
      return emitDetection(GestureMirrorKind.NOD, confidence, timestampMs)
    }

    // 5. Evaluate PEACE / HAND-RAISE (sustained bright/high-contrast upper-quadrant hold with low oscillation)
    val ambientMean = if (lowerCount > 0) lowerSum.toFloat() / lowerCount.toFloat() else curMean
    val quadArea = 60f * 62f
    val ulMotionFrac = ulMotion / quadArea
    val urMotionFrac = urMotion / quadArea

    val ulStats = measureQuadrantSilhouette(
      luma,
      xStart = 6,
      xEnd = 66,
      yStart = 6,
      yEnd = 68,
      ambientMean = ambientMean,
      outerOnLeft = true
    )
    val urStats = measureQuadrantSilhouette(
      luma,
      xStart = 94,
      xEnd = 154,
      yStart = 6,
      yEnd = 68,
      ambientMean = ambientMean,
      outerOnLeft = false
    )

    val ulSteadyHand = ulStats.brightFraction in 0.07f..0.68f &&
      ulStats.edgeFraction >= 0.020f &&
      ulStats.borderBrightFraction < 0.40f &&
      ulMotionFrac < 0.055f
    val urSteadyHand = urStats.brightFraction in 0.07f..0.68f &&
      urStats.edgeFraction >= 0.020f &&
      urStats.borderBrightFraction < 0.40f &&
      urMotionFrac < 0.055f

    val candidateSide = when {
      ulSteadyHand && !urSteadyHand -> -1
      urSteadyHand && !ulSteadyHand -> 1
      ulSteadyHand && urSteadyHand -> if (ulStats.brightFraction >= urStats.brightFraction) -1 else 1
      else -> 0
    }

    // Re-arm Peace latch only after hand lowers (>= 2 non-steady frames) or moves noticeably in that quadrant
    if (peaceLatchedSide != 0) {
      val latchedMotion = if (peaceLatchedSide < 0) ulMotionFrac else urMotionFrac
      if (candidateSide != peaceLatchedSide || latchedMotion >= 0.060f) {
        peaceClearFrames++
        if (peaceClearFrames >= 2 || latchedMotion >= 0.060f) {
          peaceLatchedSide = 0
          peaceClearFrames = 0
        }
      } else {
        peaceClearFrames = 0
      }
    }

    if (candidateSide != 0 && candidateSide != peaceLatchedSide && waveReversals == 0 && nodReversals == 0) {
      if (peaceHoldSide != candidateSide || peaceHoldFrames == 0) {
        peaceHoldSide = candidateSide
        peaceHoldFrames = 1
        peaceHoldStartMs = timestampMs
      } else {
        peaceHoldFrames++
      }
      val heldMs = timestampMs - peaceHoldStartMs
      if (peaceHoldFrames >= peaceMinFrames && heldMs >= peaceMinHoldMs) {
        val chosen = if (candidateSide < 0) ulStats else urStats
        val confidence = (0.68f + chosen.edgeFraction * 2.0f).coerceIn(0.68f, 0.98f)
        peaceLatchedSide = candidateSide
        peaceClearFrames = 0
        return emitDetection(GestureMirrorKind.PEACE, confidence, timestampMs)
      }
    } else {
      resetPeace()
    }

    return null
  }

  private fun emitDetection(
    gesture: GestureMirrorKind,
    confidence: Float,
    timestampMs: Long
  ): GestureMirrorDetection {
    lastDetectionMs = timestampMs
    resetWave()
    resetNod()
    resetPeace()
    return GestureMirrorDetection(
      gesture = gesture,
      confidence = confidence,
      timestampMs = timestampMs
    )
  }

  private data class QuadrantSilhouetteStats(
    val brightFraction: Float,
    val edgeFraction: Float,
    val borderBrightFraction: Float
  )

  private fun measureQuadrantSilhouette(
    luma: ByteArray,
    xStart: Int,
    xEnd: Int,
    yStart: Int,
    yEnd: Int,
    ambientMean: Float,
    outerOnLeft: Boolean
  ): QuadrantSilhouetteStats {
    val brightThreshold = min(245f, ambientMean + 32f)
    var brightCount = 0
    var edgeCount = 0
    var topBorderBright = 0
    var topBorderTotal = 0
    var sideBorderBright = 0
    var sideBorderTotal = 0
    var total = 0

    for (y in yStart until yEnd) {
      val rowOff = y * FRAME_WIDTH
      val prevRowOff = (y - 1) * FRAME_WIDTH
      val isTopBorder = y < (yStart + 3)
      for (x in xStart until xEnd) {
        val v = luma[rowOff + x].toInt() and 0xFF
        val vLeft = luma[rowOff + x - 1].toInt() and 0xFF
        val vUp = luma[prevRowOff + x].toInt() and 0xFF
        total++
        val isBright = v >= brightThreshold
        if (isBright) brightCount++
        if (abs(v - vLeft) >= 22 || abs(v - vUp) >= 22) edgeCount++
        if (isTopBorder) {
          topBorderTotal++
          if (isBright) topBorderBright++
        }
        val isOuterSide = if (outerOnLeft) x < (xStart + 3) else x >= (xEnd - 3)
        if (isOuterSide) {
          sideBorderTotal++
          if (isBright) sideBorderBright++
        }
      }
    }

    val denom = max(1, total).toFloat()
    val topFrac = topBorderBright / max(1, topBorderTotal).toFloat()
    val sideFrac = sideBorderBright / max(1, sideBorderTotal).toFloat()
    return QuadrantSilhouetteStats(
      brightFraction = brightCount / denom,
      edgeFraction = edgeCount / denom,
      borderBrightFraction = max(topFrac, sideFrac)
    )
  }
}

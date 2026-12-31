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
 * Pure RAM-only upper-body, hand-pose & micro-expression live mirror sample derived from
 * a single 160x120 Y-plane luma buffer. Zero disk I/O, zero Bitmaps, zero network calls.
 */
data class LiveMirrorPoseSample(
  val headYawRad: Float,
  val headPitchRad: Float,
  val headRollRad: Float,
  val torsoLeanRad: Float,
  val leftArmRaise01: Float,
  val rightArmRaise01: Float,
  val leftHandPeace01: Float,
  val rightHandPeace01: Float,
  val eyeBlinkLeft01: Float,
  val eyeBlinkRight01: Float,
  val mouthSmile01: Float,
  val timestampMs: Long,
  val headCxNorm: Float = 0.50f,
  val headCyNorm: Float = 0.35f
) {
  /**
   * Serializes into a compact U5 schemaVersion-2 LivePoseFrame JSON (`<= 4 KB`) consumable
   * by Three.js `CompanionBridge.setLivePoseFrame` and Unity Mobile `MiyukiMobileBridge`.
   */
  fun toLivePoseJson(): String {
    fun qEuler(rx: Float, ry: Float, rz: Float): String {
      val cx = kotlin.math.cos(rx * 0.5).toFloat()
      val sx = kotlin.math.sin(rx * 0.5).toFloat()
      val cy = kotlin.math.cos(ry * 0.5).toFloat()
      val sy = kotlin.math.sin(ry * 0.5).toFloat()
      val cz = kotlin.math.cos(rz * 0.5).toFloat()
      val sz = kotlin.math.sin(rz * 0.5).toFloat()
      val qx = sx * cy * cz + cx * sy * sz
      val qy = cx * sy * cz - sx * cy * sz
      val qz = cx * cy * sz + sx * sy * cz
      val qw = cx * cy * cz - sx * sy * sz
      return String.format(java.util.Locale.US, "[%.4f,%.4f,%.4f,%.4f]", qx, qy, qz, qw)
    }

    val lArmZ = -1.08f + leftArmRaise01.coerceIn(0f, 1f) * 1.65f
    val rArmZ = 1.08f - rightArmRaise01.coerceIn(0f, 1f) * 1.65f
    val lElbY = 0.25f + leftArmRaise01.coerceIn(0f, 1f) * 1.25f
    val rElbY = -0.25f - rightArmRaise01.coerceIn(0f, 1f) * 1.25f

    val lRingCurl = 0.35f + leftHandPeace01.coerceIn(0f, 1f) * 0.85f
    val rRingCurl = 0.35f + rightHandPeace01.coerceIn(0f, 1f) * 0.85f
    val lIdxCurl = 0.24f * (1f - leftHandPeace01.coerceIn(0f, 1f))
    val rIdxCurl = 0.24f * (1f - rightHandPeace01.coerceIn(0f, 1f))

    val bl = eyeBlinkLeft01.coerceIn(0f, 1f)
    val br = eyeBlinkRight01.coerceIn(0f, 1f)
    val sm = mouthSmile01.coerceIn(0f, 1f)

    val sb = StringBuilder(1400)
    sb.append("{\"type\":\"live_pose\",\"schemaVersion\":2,\"timestampMs\":").append(timestampMs)
    sb.append(",\"hipsOffset\":[0,0,0],\"stanceFeet\":{\"left\":true,\"right\":true},\"bones\":{")
    sb.append("\"Hips\":").append(qEuler(0f, 0f, torsoLeanRad * 0.25f))
    sb.append(",\"Spine\":").append(qEuler(0f, headYawRad * 0.15f, torsoLeanRad * 0.40f))
    sb.append(",\"Chest\":").append(qEuler(0f, headYawRad * 0.20f, torsoLeanRad * 0.35f))
    sb.append(",\"Neck\":").append(qEuler(headPitchRad * 0.35f, headYawRad * 0.35f, headRollRad * 0.35f))
    sb.append(",\"Head\":").append(qEuler(headPitchRad * 0.65f, headYawRad * 0.65f, headRollRad * 0.65f))
    sb.append(",\"LeftUpperArm\":").append(qEuler(-0.18f * leftArmRaise01, 0f, lArmZ))
    sb.append(",\"LeftLowerArm\":").append(qEuler(0f, lElbY, 0.20f * leftArmRaise01))
    sb.append(",\"LeftHand\":").append(qEuler(0f, 0f, 0.08f * leftArmRaise01))
    sb.append(",\"RightUpperArm\":").append(qEuler(-0.18f * rightArmRaise01, 0f, rArmZ))
    sb.append(",\"RightLowerArm\":").append(qEuler(0f, rElbY, -0.20f * rightArmRaise01))
    sb.append(",\"RightHand\":").append(qEuler(0f, 0f, -0.08f * rightArmRaise01))
    // 30-finger articulated chains (thumb + index/middle open on Peace, ring/little curled)
    sb.append(",\"LeftThumbProximal\":").append(qEuler(0.12f, 0.14f, 0.25f + leftHandPeace01 * 0.40f))
    sb.append(",\"LeftThumbIntermediate\":").append(qEuler(0f, 0f, 0.25f + leftHandPeace01 * 0.45f))
    sb.append(",\"LeftThumbDistal\":").append(qEuler(0f, 0f, 0.20f + leftHandPeace01 * 0.35f))
    sb.append(",\"LeftIndexProximal\":").append(qEuler(0f, -0.10f * leftHandPeace01, lIdxCurl))
    sb.append(",\"LeftIndexIntermediate\":").append(qEuler(0f, 0f, lIdxCurl * 1.1f))
    sb.append(",\"LeftIndexDistal\":").append(qEuler(0f, 0f, lIdxCurl * 0.8f))
    sb.append(",\"LeftMiddleProximal\":").append(qEuler(0f, 0.10f * leftHandPeace01, lIdxCurl))
    sb.append(",\"LeftMiddleIntermediate\":").append(qEuler(0f, 0f, lIdxCurl * 1.1f))
    sb.append(",\"LeftMiddleDistal\":").append(qEuler(0f, 0f, lIdxCurl * 0.8f))
    sb.append(",\"LeftRingProximal\":").append(qEuler(0f, 0f, lRingCurl * 0.85f))
    sb.append(",\"LeftRingIntermediate\":").append(qEuler(0f, 0f, lRingCurl))
    sb.append(",\"LeftRingDistal\":").append(qEuler(0f, 0f, lRingCurl * 0.72f))
    sb.append(",\"LeftLittleProximal\":").append(qEuler(0f, 0f, lRingCurl * 0.90f))
    sb.append(",\"LeftLittleIntermediate\":").append(qEuler(0f, 0f, lRingCurl * 1.05f))
    sb.append(",\"LeftLittleDistal\":").append(qEuler(0f, 0f, lRingCurl * 0.75f))
    sb.append(",\"RightThumbProximal\":").append(qEuler(0.12f, -0.14f, -(0.25f + rightHandPeace01 * 0.40f)))
    sb.append(",\"RightThumbIntermediate\":").append(qEuler(0f, 0f, -(0.25f + rightHandPeace01 * 0.45f)))
    sb.append(",\"RightThumbDistal\":").append(qEuler(0f, 0f, -(0.20f + rightHandPeace01 * 0.35f)))
    sb.append(",\"RightIndexProximal\":").append(qEuler(0f, 0.10f * rightHandPeace01, -rIdxCurl))
    sb.append(",\"RightIndexIntermediate\":").append(qEuler(0f, 0f, -rIdxCurl * 1.1f))
    sb.append(",\"RightIndexDistal\":").append(qEuler(0f, 0f, -rIdxCurl * 0.8f))
    sb.append(",\"RightMiddleProximal\":").append(qEuler(0f, -0.10f * rightHandPeace01, -rIdxCurl))
    sb.append(",\"RightMiddleIntermediate\":").append(qEuler(0f, 0f, -rIdxCurl * 1.1f))
    sb.append(",\"RightMiddleDistal\":").append(qEuler(0f, 0f, -rIdxCurl * 0.8f))
    sb.append(",\"RightRingProximal\":").append(qEuler(0f, 0f, -rRingCurl * 0.85f))
    sb.append(",\"RightRingIntermediate\":").append(qEuler(0f, 0f, -rRingCurl))
    sb.append(",\"RightRingDistal\":").append(qEuler(0f, 0f, -rRingCurl * 0.72f))
    sb.append(",\"RightLittleProximal\":").append(qEuler(0f, 0f, -rRingCurl * 0.90f))
    sb.append(",\"RightLittleIntermediate\":").append(qEuler(0f, 0f, -rRingCurl * 1.05f))
    sb.append(",\"RightLittleDistal\":").append(qEuler(0f, 0f, -rRingCurl * 0.75f))
    sb.append("},\"expressions\":{")
    sb.append(String.format(java.util.Locale.US, "\"blinkLeft\":%.3f,\"blinkRight\":%.3f,\"aa\":0.000,\"oh\":0.000", bl, br))
    sb.append("},\"arkit52\":{")
    sb.append(
      String.format(
        java.util.Locale.US,
        "\"eyeBlinkLeft\":%.3f,\"eyeBlinkRight\":%.3f,\"mouthSmileLeft\":%.3f,\"mouthSmileRight\":%.3f,\"cheekSquintLeft\":%.3f,\"cheekSquintRight\":%.3f",
        bl, br, sm, sm, sm * 0.55f, sm * 0.55f
      )
    )
    sb.append("}}")
    return sb.toString()
  }
}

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

  // EMA-smoothed RAM-only live practice mirror pose state (zero disk persistence)
  private var liveHeadYaw: Float = 0f
  private var liveHeadPitch: Float = 0f
  private var liveHeadRoll: Float = 0f
  private var liveTorsoLean: Float = 0f
  private var liveLeftArmRaise: Float = 0f
  private var liveRightArmRaise: Float = 0f
  private var liveLeftPeace: Float = 0f
  private var liveRightPeace: Float = 0f
  private var liveBlinkL: Float = 0f
  private var liveBlinkR: Float = 0f
  private var liveSmile: Float = 0f
  private var liveBaselineEyeDarkness: Float = -1f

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
    liveHeadYaw = 0f
    liveHeadPitch = 0f
    liveHeadRoll = 0f
    liveTorsoLean = 0f
    liveLeftArmRaise = 0f
    liveRightArmRaise = 0f
    liveLeftPeace = 0f
    liveRightPeace = 0f
    liveBlinkL = 0f
    liveBlinkR = 0f
    liveSmile = 0f
    liveBaselineEyeDarkness = -1f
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

  /**
   * Pure RAM-only upper-body, hand-raise, 30-finger & micro-expression live practice pose estimator
   * from a single 160x120 Y-plane luma buffer. Never writes files, never allocates Bitmaps, and
   * clears all internal smoothing state immediately in [reset].
   */
  fun analyzeLivePracticeMirrorFrame(
    luma: ByteArray,
    width: Int = FRAME_WIDTH,
    height: Int = FRAME_HEIGHT,
    timestampMs: Long
  ): LiveMirrorPoseSample? {
    if (width != FRAME_WIDTH || height != FRAME_HEIGHT || luma.size < FRAME_PIXELS) {
      return null
    }

    var lowerSum = 0L
    var lowerCount = 0
    for (y in 80 until 114) {
      val rowOff = y * FRAME_WIDTH
      for (x in 8 until 152) {
        lowerSum += (luma[rowOff + x].toInt() and 0xFF)
        lowerCount++
      }
    }
    val ambientMean = if (lowerCount > 0) lowerSum.toFloat() / lowerCount.toFloat() else 110f

    // Center head-box brightness centroid (x in [46..114), y in [12..72))
    var headWeightSum = 0.0
    var headXSum = 0.0
    var headYSum = 0.0
    var eyeLeftDark = 0L
    var eyeRightDark = 0L
    var eyeBandCount = 0
    for (y in 12 until 72) {
      val rowOff = y * FRAME_WIDTH
      for (x in 46 until 114) {
        val v = luma[rowOff + x].toInt() and 0xFF
        val w = max(0f, v - ambientMean + 12f)
        if (w > 1f) {
          headWeightSum += w
          headXSum += x * w
          headYSum += y * w
        }
        if (y in 28 until 42) {
          if (x in 58 until 76) {
            eyeLeftDark += (255 - v)
            eyeBandCount++
          } else if (x in 84 until 102) {
            eyeRightDark += (255 - v)
          }
        }
      }
    }

    val headCx = if (headWeightSum > 10.0) (headXSum / headWeightSum).toFloat() / FRAME_WIDTH else 0.5f
    val headCy = if (headWeightSum > 10.0) (headYSum / headWeightSum).toFloat() / FRAME_HEIGHT else 0.35f

    val targetYaw = ((headCx - 0.50f) * 2.2f).coerceIn(-0.48f, 0.48f)
    val targetPitch = ((headCy - 0.35f) * 1.8f).coerceIn(-0.32f, 0.32f)
    val targetRoll = (-(headCx - 0.50f) * 0.75f).coerceIn(-0.22f, 0.22f)
    val targetLean = ((headCx - 0.50f) * 0.55f).coerceIn(-0.18f, 0.18f)

    val ulStats = measureQuadrantSilhouette(luma, 6, 66, 6, 68, ambientMean, outerOnLeft = true)
    val urStats = measureQuadrantSilhouette(luma, 94, 154, 6, 68, ambientMean, outerOnLeft = false)
    val ulRaise = ((ulStats.brightFraction - 0.05f) / 0.28f).coerceIn(0f, 1f) *
      (if (ulStats.borderBrightFraction < 0.45f) 1f else 0.25f)
    val urRaise = ((urStats.brightFraction - 0.05f) / 0.28f).coerceIn(0f, 1f) *
      (if (urStats.borderBrightFraction < 0.45f) 1f else 0.25f)
    val ulPeace = if (ulRaise > 0.35f && ulStats.edgeFraction >= 0.025f) 1f else 0f
    val urPeace = if (urRaise > 0.35f && urStats.edgeFraction >= 0.025f) 1f else 0f

    val eyeAvgDark = if (eyeBandCount > 0) (eyeLeftDark + eyeRightDark).toFloat() / (2f * eyeBandCount) else 120f
    if (liveBaselineEyeDarkness < 0f) {
      liveBaselineEyeDarkness = eyeAvgDark
    } else {
      liveBaselineEyeDarkness = liveBaselineEyeDarkness * 0.96f + eyeAvgDark * 0.04f
    }
    val lDark = if (eyeBandCount > 0) eyeLeftDark.toFloat() / eyeBandCount else eyeAvgDark
    val rDark = if (eyeBandCount > 0) eyeRightDark.toFloat() / eyeBandCount else eyeAvgDark
    val targetBlinkL = ((liveBaselineEyeDarkness - lDark - 8f) / 28f).coerceIn(0f, 1f)
    val targetBlinkR = ((liveBaselineEyeDarkness - rDark - 8f) / 28f).coerceIn(0f, 1f)
    val targetSmile = (0.18f + 0.45f * max(ulRaise, urRaise)).coerceIn(0f, 0.85f)

    val alpha = 0.38f
    liveHeadYaw += (targetYaw - liveHeadYaw) * alpha
    liveHeadPitch += (targetPitch - liveHeadPitch) * alpha
    liveHeadRoll += (targetRoll - liveHeadRoll) * alpha
    liveTorsoLean += (targetLean - liveTorsoLean) * alpha
    liveLeftArmRaise += (ulRaise - liveLeftArmRaise) * alpha
    liveRightArmRaise += (urRaise - liveRightArmRaise) * alpha
    liveLeftPeace += (ulPeace - liveLeftPeace) * 0.30f
    liveRightPeace += (urPeace - liveRightPeace) * 0.30f
    liveBlinkL += (targetBlinkL - liveBlinkL) * 0.55f
    liveBlinkR += (targetBlinkR - liveBlinkR) * 0.55f
    liveSmile += (targetSmile - liveSmile) * 0.28f

    return LiveMirrorPoseSample(
      headYawRad = liveHeadYaw,
      headPitchRad = liveHeadPitch,
      headRollRad = liveHeadRoll,
      torsoLeanRad = liveTorsoLean,
      leftArmRaise01 = liveLeftArmRaise,
      rightArmRaise01 = liveRightArmRaise,
      leftHandPeace01 = liveLeftPeace,
      rightHandPeace01 = liveRightPeace,
      eyeBlinkLeft01 = liveBlinkL,
      eyeBlinkRight01 = liveBlinkR,
      mouthSmile01 = liveSmile,
      timestampMs = timestampMs,
      headCxNorm = headCx,
      headCyNorm = headCy
    )
  }
}

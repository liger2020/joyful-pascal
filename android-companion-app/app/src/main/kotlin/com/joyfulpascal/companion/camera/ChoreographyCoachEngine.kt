package com.joyfulpascal.companion.camera

import kotlin.math.abs
import kotlin.math.cos
import kotlin.math.max
import kotlin.math.min
import kotlin.math.roundToInt
import kotlin.math.sin
import kotlin.math.sqrt

enum class ChoreographyCoachJudgment {
  NONE,
  PERFECT,
  GREAT,
  GOOD,
  MISS;

  val wireLabel: String
    get() = when (this) {
      NONE -> "None"
      PERFECT -> "Perfect"
      GREAT -> "Great"
      GOOD -> "Good"
      MISS -> "Miss"
    }
}

enum class ChoreographyCoachLimbGroup {
  NONE,
  LEFT_ARM,
  RIGHT_ARM,
  TORSO,
  HEAD;

  val wireLabel: String
    get() = when (this) {
      NONE -> "None"
      LEFT_ARM -> "LeftArm"
      RIGHT_ARM -> "RightArm"
      TORSO -> "Torso"
      HEAD -> "Head"
    }
}

data class CoachQuaternion(val x: Float, val y: Float, val z: Float, val w: Float) {
  companion object {
    val IDENTITY = CoachQuaternion(0f, 0f, 0f, 1f)
  }
}

data class ChoreographyPoseScoreResult(
  val similarity01: Float,
  val judgment: ChoreographyCoachJudgment,
  val weakestLimb: ChoreographyCoachLimbGroup,
  val weakestLimbSimilarity01: Float,
  val coachingHint: String,
  val matchedBoneCount: Int
)

/**
 * Pure Kotlin, zero-disk, RAM-only upper-body joint-angle cosine similarity engine for
 * Roadmap #18 (C7) Live Webcam Choreography Coach & Rhythm Showdown.
 * Matches `tests/golden/c7_choreography_coach_vectors.json` and Desktop Shared Core
 * `ChoreographyCoachEvaluator.cs` 1:1.
 */
object ChoreographyCoachEngine {
  const val PERFECT_MIN_SIMILARITY = 0.88f
  const val GREAT_MIN_SIMILARITY = 0.74f
  const val GOOD_MIN_SIMILARITY = 0.58f
  const val LIMB_HINT_THRESHOLD = 0.78f

  const val MIN_LATENCY_OFFSET_MS = -250
  const val MAX_LATENCY_OFFSET_MS = 250
  const val DEFAULT_SESSION_DURATION_SEC = 60f
  const val MIN_SESSION_DURATION_SEC = 20f
  const val MAX_SESSION_DURATION_SEC = 180f

  const val COMBO_TIER_1_THRESHOLD = 5
  const val COMBO_TIER_2_THRESHOLD = 10
  const val COMBO_TIER_3_THRESHOLD = 20

  const val ROUTINE_COZY_POP = "Dance_Cozy_Pop_Groove"
  const val ROUTINE_CRYSTAL_IDOL = "Dance_Crystal_Idol_Step"
  const val ROUTINE_MELLOW_SWAY = "Dance_Mellow_Sway"

  const val BONE_LEFT_UPPER_ARM = "LeftUpperArm"
  const val BONE_RIGHT_UPPER_ARM = "RightUpperArm"
  const val BONE_LEFT_LOWER_ARM = "LeftLowerArm"
  const val BONE_RIGHT_LOWER_ARM = "RightLowerArm"
  const val BONE_SPINE = "Spine"
  const val BONE_CHEST = "Chest"
  const val BONE_HEAD = "Head"
  const val BONE_LEFT_HAND = "LeftHand"
  const val BONE_RIGHT_HAND = "RightHand"

  data class WeightedCoachBone(
    val boneName: String,
    val weight: Float,
    val group: ChoreographyCoachLimbGroup
  )

  val UPPER_BODY_BONES: Array<WeightedCoachBone> = arrayOf(
    WeightedCoachBone(BONE_LEFT_UPPER_ARM, 0.20f, ChoreographyCoachLimbGroup.LEFT_ARM),
    WeightedCoachBone(BONE_RIGHT_UPPER_ARM, 0.20f, ChoreographyCoachLimbGroup.RIGHT_ARM),
    WeightedCoachBone(BONE_LEFT_LOWER_ARM, 0.14f, ChoreographyCoachLimbGroup.LEFT_ARM),
    WeightedCoachBone(BONE_RIGHT_LOWER_ARM, 0.14f, ChoreographyCoachLimbGroup.RIGHT_ARM),
    WeightedCoachBone(BONE_SPINE, 0.10f, ChoreographyCoachLimbGroup.TORSO),
    WeightedCoachBone(BONE_CHEST, 0.10f, ChoreographyCoachLimbGroup.TORSO),
    WeightedCoachBone(BONE_HEAD, 0.06f, ChoreographyCoachLimbGroup.HEAD),
    WeightedCoachBone(BONE_LEFT_HAND, 0.03f, ChoreographyCoachLimbGroup.LEFT_ARM),
    WeightedCoachBone(BONE_RIGHT_HAND, 0.03f, ChoreographyCoachLimbGroup.RIGHT_ARM)
  )

  fun sanitizeQuaternion(q: CoachQuaternion): CoachQuaternion {
    if (!q.x.isFinite() || !q.y.isFinite() || !q.z.isFinite() || !q.w.isFinite()) {
      return CoachQuaternion.IDENTITY
    }
    val sqrMag = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w
    if (!sqrMag.isFinite() || sqrMag < 1e-8f) {
      return CoachQuaternion.IDENTITY
    }
    val inv = 1.0f / sqrt(sqrMag)
    return CoachQuaternion(q.x * inv, q.y * inv, q.z * inv, q.w * inv)
  }

  /**
   * Geodesic joint-angle cosine similarity: cos(theta) = clamp(2 * |dot(u, r)|^2 - 1, 0, 1).
   */
  fun computeBoneAngleCosine(userQuat: CoachQuaternion, refQuat: CoachQuaternion): Float {
    val u = sanitizeQuaternion(userQuat)
    val r = sanitizeQuaternion(refQuat)
    val absDot = min(1f, abs(u.x * r.x + u.y * r.y + u.z * r.z + u.w * r.w))
    return (2.0f * absDot * absDot - 1.0f).coerceIn(0f, 1f)
  }

  fun classifySimilarity(similarity01: Float): ChoreographyCoachJudgment {
    if (!similarity01.isFinite()) return ChoreographyCoachJudgment.MISS
    return when {
      similarity01 >= PERFECT_MIN_SIMILARITY -> ChoreographyCoachJudgment.PERFECT
      similarity01 >= GREAT_MIN_SIMILARITY -> ChoreographyCoachJudgment.GREAT
      similarity01 >= GOOD_MIN_SIMILARITY -> ChoreographyCoachJudgment.GOOD
      else -> ChoreographyCoachJudgment.MISS
    }
  }

  fun clampLatencyOffsetMs(offsetMs: Int): Int =
    offsetMs.coerceIn(MIN_LATENCY_OFFSET_MS, MAX_LATENCY_OFFSET_MS)

  fun applyLatencyOffsetToBeat(rawBeatFloat: Float, bpm: Float, latencyOffsetMs: Int): Float {
    if (!rawBeatFloat.isFinite()) return 0f
    val safeBpm = if (bpm.isFinite()) bpm.coerceIn(40f, 220f) else 120f
    val clampedMs = clampLatencyOffsetMs(latencyOffsetMs)
    val beatShift = (clampedMs / 1000f) * (safeBpm / 60f)
    return max(0f, rawBeatFloat - beatShift)
  }

  fun computeScoreDelta(judgment: ChoreographyCoachJudgment, currentComboAfterHit: Int): Int {
    val combo = max(0, currentComboAfterHit)
    return when (judgment) {
      ChoreographyCoachJudgment.PERFECT -> (100f * (1f + min(combo, 30) * 0.05f)).roundToInt()
      ChoreographyCoachJudgment.GREAT -> (70f * (1f + min(combo, 30) * 0.04f)).roundToInt()
      ChoreographyCoachJudgment.GOOD -> 40
      else -> 0
    }
  }

  fun resolveComboMilestoneTier(combo: Int): Int = when {
    combo >= COMBO_TIER_3_THRESHOLD -> 3
    combo >= COMBO_TIER_2_THRESHOLD -> 2
    combo >= COMBO_TIER_1_THRESHOLD -> 1
    else -> 0
  }

  fun computeSessionAccuracy01(perfect: Int, great: Int, good: Int, miss: Int): Float {
    val total = perfect + great + good + miss
    if (total <= 0) return 0f
    val weighted = perfect * 1.0f + great * 0.75f + good * 0.45f
    return (weighted / total).coerceIn(0f, 1f)
  }

  fun computeBondXpPayout(totalScore: Int, maxCombo: Int, accuracy01: Float, totalBeats: Int): Int {
    if (totalBeats <= 0) return 0
    val safeAcc = if (accuracy01.isFinite()) accuracy01.coerceIn(0f, 1f) else 0f
    val baseXp = 10
    val comboBonus = when {
      maxCombo >= COMBO_TIER_3_THRESHOLD -> 16
      maxCombo >= COMBO_TIER_2_THRESHOLD -> 10
      maxCombo >= COMBO_TIER_1_THRESHOLD -> 5
      else -> 0
    }
    val accBonus = (safeAcc * 12f).roundToInt()
    val scoreBonus = (max(0, totalScore) / 800).coerceIn(0, 7)
    return (baseXp + comboBonus + accBonus + scoreBonus).coerceIn(10, 45)
  }

  fun buildLimbHint(weakestLimb: ChoreographyCoachLimbGroup): String = when (weakestLimb) {
    ChoreographyCoachLimbGroup.LEFT_ARM -> "Match left arm angle & height"
    ChoreographyCoachLimbGroup.RIGHT_ARM -> "Match right arm angle & height"
    ChoreographyCoachLimbGroup.TORSO -> "Follow Miyuki's torso sway"
    ChoreographyCoachLimbGroup.HEAD -> "Sync head tilt with the beat"
    ChoreographyCoachLimbGroup.NONE -> "Clean form! Keep the groove!"
  }

  fun evaluateUpperBodyPose(
    userBones: Map<String, CoachQuaternion>,
    refBones: Map<String, CoachQuaternion>
  ): ChoreographyPoseScoreResult {
    if (userBones.isEmpty() || refBones.isEmpty()) {
      return ChoreographyPoseScoreResult(
        similarity01 = 0f,
        judgment = ChoreographyCoachJudgment.MISS,
        weakestLimb = ChoreographyCoachLimbGroup.NONE,
        weakestLimbSimilarity01 = 0f,
        coachingHint = "Step into camera view so Miyuki can score your pose.",
        matchedBoneCount = 0
      )
    }

    var totalWeight = 0f
    var weightedSimSum = 0f
    var matchedCount = 0

    var leftArmSum = 0f; var leftArmW = 0f
    var rightArmSum = 0f; var rightArmW = 0f
    var torsoSum = 0f; var torsoW = 0f
    var headSum = 0f; var headW = 0f

    for (entry in UPPER_BODY_BONES) {
      val uq = userBones[entry.boneName] ?: continue
      val rq = refBones[entry.boneName] ?: continue
      val sim = computeBoneAngleCosine(uq, rq)
      weightedSimSum += sim * entry.weight
      totalWeight += entry.weight
      matchedCount++

      when (entry.group) {
        ChoreographyCoachLimbGroup.LEFT_ARM -> { leftArmSum += sim * entry.weight; leftArmW += entry.weight }
        ChoreographyCoachLimbGroup.RIGHT_ARM -> { rightArmSum += sim * entry.weight; rightArmW += entry.weight }
        ChoreographyCoachLimbGroup.TORSO -> { torsoSum += sim * entry.weight; torsoW += entry.weight }
        ChoreographyCoachLimbGroup.HEAD -> { headSum += sim * entry.weight; headW += entry.weight }
        ChoreographyCoachLimbGroup.NONE -> Unit
      }
    }

    if (matchedCount == 0 || totalWeight <= 1e-5f) {
      return ChoreographyPoseScoreResult(
        similarity01 = 0f,
        judgment = ChoreographyCoachJudgment.MISS,
        weakestLimb = ChoreographyCoachLimbGroup.NONE,
        weakestLimbSimilarity01 = 0f,
        coachingHint = "Step into camera view so Miyuki can score your pose.",
        matchedBoneCount = 0
      )
    }

    val overallSim = (weightedSimSum / totalWeight).coerceIn(0f, 1f)
    val judgment = classifySimilarity(overallSim)

    var weakest = ChoreographyCoachLimbGroup.NONE
    var weakestSim = 1.0f

    fun consider(group: ChoreographyCoachLimbGroup, sum: Float, w: Float) {
      if (w <= 1e-5f) return
      val avg = (sum / w).coerceIn(0f, 1f)
      if (avg < LIMB_HINT_THRESHOLD && avg + 1e-5f < weakestSim) {
        weakestSim = avg
        weakest = group
      }
    }

    consider(ChoreographyCoachLimbGroup.LEFT_ARM, leftArmSum, leftArmW)
    consider(ChoreographyCoachLimbGroup.RIGHT_ARM, rightArmSum, rightArmW)
    consider(ChoreographyCoachLimbGroup.TORSO, torsoSum, torsoW)
    consider(ChoreographyCoachLimbGroup.HEAD, headSum, headW)

    return ChoreographyPoseScoreResult(
      similarity01 = overallSim,
      judgment = judgment,
      weakestLimb = weakest,
      weakestLimbSimilarity01 = if (weakest == ChoreographyCoachLimbGroup.NONE) overallSim else weakestSim,
      coachingHint = buildLimbHint(weakest),
      matchedBoneCount = matchedCount
    )
  }

  /**
   * Converts a RAM-only [LiveMirrorPoseSample] directly into the 9 upper-body quaternions
   * (zero JSON serialization / zero WebView round-trip), optionally mirroring Left/Right
   * for natural mirror-facing dance coaching.
   */
  private fun finiteOrZero(v: Float): Float = if (v.isFinite()) v else 0f

  fun sampleToUpperBodyMap(
    sample: LiveMirrorPoseSample,
    mirrorMode: Boolean,
    dst: MutableMap<String, CoachQuaternion>
  ) {
    dst.clear()
    val rawLeft = finiteOrZero(sample.leftArmRaise01).coerceIn(0f, 1f)
    val rawRight = finiteOrZero(sample.rightArmRaise01).coerceIn(0f, 1f)
    val lRaise = if (mirrorMode) rawRight else rawLeft
    val rRaise = if (mirrorMode) rawLeft else rawRight
    val sign = if (mirrorMode) -1f else 1f
    val yaw = finiteOrZero(sample.headYawRad) * sign
    val pitch = finiteOrZero(sample.headPitchRad)
    val roll = finiteOrZero(sample.headRollRad) * sign
    val lean = finiteOrZero(sample.torsoLeanRad) * sign

    val lArmZ = -1.08f + lRaise * 1.65f
    val rArmZ = 1.08f - rRaise * 1.65f
    val lElbY = 0.25f + lRaise * 1.25f
    val rElbY = -0.25f - rRaise * 1.25f

    dst[BONE_LEFT_UPPER_ARM] = quatFromEulerRad(-0.18f * lRaise, 0f, lArmZ)
    dst[BONE_RIGHT_UPPER_ARM] = quatFromEulerRad(-0.18f * rRaise, 0f, rArmZ)
    dst[BONE_LEFT_LOWER_ARM] = quatFromEulerRad(0f, lElbY, 0.20f * lRaise)
    dst[BONE_RIGHT_LOWER_ARM] = quatFromEulerRad(0f, rElbY, -0.20f * rRaise)
    dst[BONE_SPINE] = quatFromEulerRad(0f, yaw * 0.15f, lean * 0.40f)
    dst[BONE_CHEST] = quatFromEulerRad(0f, yaw * 0.20f, lean * 0.35f)
    dst[BONE_HEAD] = quatFromEulerRad(pitch * 0.65f, yaw * 0.65f, roll * 0.65f)
    dst[BONE_LEFT_HAND] = quatFromEulerRad(0f, 0f, 0.08f * lRaise)
    dst[BONE_RIGHT_HAND] = quatFromEulerRad(0f, 0f, -0.08f * rRaise)
  }

  /**
   * Deterministic built-in beat reference upper-body poses matching C#
   * `ChoreographyCoachEvaluator.SampleBuiltInBeatReferencePose` 1:1.
   */
  fun sampleBuiltInBeatReferencePose(
    routineId: String,
    beatIndex: Int,
    dst: MutableMap<String, CoachQuaternion>
  ) {
    dst.clear()
    val phase = ((beatIndex % 8) + 8) % 8
    val sign = if (phase % 2 == 0) 1f else -1f
    val wave = sin(phase * Math.PI * 0.25).toFloat()
    val lift = 0.5f + 0.5f * cos(phase * Math.PI * 0.25).toFloat()

    val trimmed = routineId.trim()
    val isCrystal = trimmed.contains("Crystal", ignoreCase = true)
    val isMellow = trimmed.contains("Mellow", ignoreCase = true)

    val armAmp = when {
      isCrystal -> 0.85f
      isMellow -> 0.42f
      else -> 0.65f
    }
    val swayAmp = when {
      isCrystal -> 0.14f
      isMellow -> 0.18f
      else -> 0.12f
    }

    val lArmZ = -0.85f + (if (phase < 4) lift else 1f - lift) * 1.45f * armAmp
    val rArmZ = 0.85f - (if (phase < 4) 1f - lift else lift) * 1.45f * armAmp
    val lElbY = 0.25f + lift * 0.85f * armAmp
    val rElbY = -0.25f - (1f - lift) * 0.85f * armAmp

    dst[BONE_LEFT_UPPER_ARM] = quatFromEulerRad(-0.14f * lift, 0f, lArmZ)
    dst[BONE_RIGHT_UPPER_ARM] = quatFromEulerRad(-0.14f * (1f - lift), 0f, rArmZ)
    dst[BONE_LEFT_LOWER_ARM] = quatFromEulerRad(0f, lElbY, 0.15f * lift)
    dst[BONE_RIGHT_LOWER_ARM] = quatFromEulerRad(0f, rElbY, -0.15f * (1f - lift))
    dst[BONE_SPINE] = quatFromEulerRad(0f, wave * 0.08f, sign * swayAmp * 0.5f)
    dst[BONE_CHEST] = quatFromEulerRad(0f, wave * 0.10f, sign * swayAmp * 0.5f)
    dst[BONE_HEAD] = quatFromEulerRad(0.05f * sign, wave * 0.14f, -sign * swayAmp * 0.6f)
    dst[BONE_LEFT_HAND] = quatFromEulerRad(0f, 0f, 0.06f * lift)
    dst[BONE_RIGHT_HAND] = quatFromEulerRad(0f, 0f, -0.06f * (1f - lift))
  }

  fun formatRoutineDisplayName(routineId: String): String = when {
    routineId.equals(ROUTINE_COZY_POP, ignoreCase = true) -> "Cozy Pop Groove"
    routineId.equals(ROUTINE_MELLOW_SWAY, ignoreCase = true) -> "Mellow Sway"
    routineId.equals(ROUTINE_CRYSTAL_IDOL, ignoreCase = true) -> "Crystal Idol Step"
    routineId.isNotBlank() -> routineId.trim()
    else -> "Crystal Idol Step"
  }

  private fun quatFromEulerRad(rx: Float, ry: Float, rz: Float): CoachQuaternion {
    val cx = cos(rx * 0.5).toFloat()
    val sx = sin(rx * 0.5).toFloat()
    val cy = cos(ry * 0.5).toFloat()
    val sy = sin(ry * 0.5).toFloat()
    val cz = cos(rz * 0.5).toFloat()
    val sz = sin(rz * 0.5).toFloat()
    return sanitizeQuaternion(
      CoachQuaternion(
        x = sx * cy * cz + cx * sy * sz,
        y = cx * sy * cz - sx * cy * sz,
        z = cx * cy * sz + sx * sy * cz,
        w = cx * cy * cz - sx * sy * sz
      )
    )
  }
}

package com.joyfulpascal.companion.ai

import java.util.Locale
import kotlin.math.PI
import kotlin.math.max
import kotlin.math.tan
import kotlinx.serialization.Serializable

@Serializable
enum class DeskWindow3DMode(val code: Int, val displayLabel: String) {
  OFF(0, "Off"),
  OFF_AXIS_2D_WINDOW(1, "2D Off-Axis"),
  SIDE_BY_SIDE_STEREO(2, "SBS Stereo"),
  ANAGLYPH_PREVIEW(3, "Anaglyph"),
  AUTO_LIGHT_FIELD(4, "Auto Light-Field");

  companion object {
    fun fromCode(code: Int): DeskWindow3DMode = entries.firstOrNull { it.code == code } ?: OFF
  }
}

@Serializable
enum class DeskWindowInputSource(val code: Int, val displayLabel: String) {
  MOUSE_SUBTLE_FALLBACK(0, "Mouse Fallback"),
  WEBCAM_HEAD_TRACK(1, "Front-Cam Head"),
  PHONE_TILT_GYRO(2, "Phone Tilt");

  companion object {
    fun fromCode(code: Int): DeskWindowInputSource =
      entries.firstOrNull { it.code == code } ?: PHONE_TILT_GYRO
  }
}

data class ViewerHeadPose(
  val x: Float = 0f,
  val y: Float = 0f,
  val z: Float = DeskWindow3DEngine.DEFAULT_NOMINAL_DISTANCE_M,
  val yawDeg: Float = 0f,
  val pitchDeg: Float = 0f,
  val rollDeg: Float = 0f,
  val confidence01: Float = 1f,
  val timestampMs: Long = 0L,
  val isValid: Boolean = true
)

@Serializable
data class DeskWindow3DPreferences(
  val enabled: Boolean = false,
  val mode: DeskWindow3DMode = DeskWindow3DMode.OFF_AXIS_2D_WINDOW,
  val inputSource: DeskWindowInputSource = DeskWindowInputSource.PHONE_TILT_GYRO,
  val depthStrength01: Float = 0.65f,
  val comfortIpdMm: Float = 50f,
  val neutralTiltX: Float = 0f,
  val neutralTiltY: Float = 0f,
  val neutralHeadX: Float = 0f,
  val neutralHeadY: Float = 0f,
  val neutralHeadZ: Float = DeskWindow3DEngine.DEFAULT_NOMINAL_DISTANCE_M
) {
  fun sanitized(): DeskWindow3DPreferences = copy(
    depthStrength01 = DeskWindow3DEngine.sanitizeFinite(depthStrength01, 0f, 1f, 0.65f),
    comfortIpdMm = DeskWindow3DEngine.sanitizeFinite(
      comfortIpdMm,
      DeskWindow3DEngine.MIN_IPD_M * 1000f,
      DeskWindow3DEngine.MAX_IPD_M * 1000f,
      DeskWindow3DEngine.DEFAULT_IPD_M * 1000f
    ),
    neutralTiltX = DeskWindow3DEngine.sanitizeFinite(neutralTiltX, -1f, 1f, 0f),
    neutralTiltY = DeskWindow3DEngine.sanitizeFinite(neutralTiltY, -1f, 1f, 0f),
    neutralHeadX = DeskWindow3DEngine.sanitizeFinite(neutralHeadX, -DeskWindow3DEngine.MAX_HEAD_OFFSET_X_M, DeskWindow3DEngine.MAX_HEAD_OFFSET_X_M, 0f),
    neutralHeadY = DeskWindow3DEngine.sanitizeFinite(neutralHeadY, -DeskWindow3DEngine.MAX_HEAD_OFFSET_Y_M, DeskWindow3DEngine.MAX_HEAD_OFFSET_Y_M, 0f),
    neutralHeadZ = DeskWindow3DEngine.sanitizeFinite(neutralHeadZ, DeskWindow3DEngine.MIN_EYE_DISTANCE_M, DeskWindow3DEngine.MAX_EYE_DISTANCE_M, DeskWindow3DEngine.DEFAULT_NOMINAL_DISTANCE_M)
  )
}

data class KooimaFrustumResult(
  val isActive: Boolean,
  val left: Float,
  val right: Float,
  val bottom: Float,
  val top: Float,
  val near: Float,
  val far: Float,
  val eyeOffsetX: Float,
  val eyeOffsetY: Float,
  val eyeOffsetZ: Float,
  val effectiveVirtualIpdMeters: Float = 0f,
  val disparityScreenFraction: Float = 0f,
  val isDisparityClamped: Boolean = false
)

data class StereoKooimaPairResult(
  val leftEye: KooimaFrustumResult,
  val rightEye: KooimaFrustumResult,
  val clampedPhysicalIpdMeters: Float,
  val effectiveVirtualIpdMeters: Float,
  val disparityScreenFraction: Float,
  val isDisparityClamped: Boolean
)

/**
 * 1:1 Kotlin mirror of shared C# `DeskWindow3DSolver` (`DeskWindow3DContracts.cs`) for Roadmap #21 (F1).
 * Matches `tests/golden/f1_desk_window_3d_vectors.json` across C#, Kotlin, WebGL2 JS, and Python.
 */
object DeskWindow3DEngine {
  const val MAX_HEAD_OFFSET_X_M = 0.35f
  const val MAX_HEAD_OFFSET_Y_M = 0.25f
  const val MIN_EYE_DISTANCE_M = 0.25f
  const val MAX_EYE_DISTANCE_M = 1.50f
  const val DEFAULT_NOMINAL_DISTANCE_M = 0.60f
  const val MIN_ASPECT = 0.35f
  const val MAX_ASPECT = 4.0f
  const val MIN_FOV_DEG = 12f
  const val MAX_FOV_DEG = 90f
  const val MIN_IPD_M = 0.025f
  const val MAX_IPD_M = 0.065f
  const val DEFAULT_IPD_M = 0.050f
  const val MAX_SCREEN_DISPARITY_FRACTION = 0.025f
  const val DISPARITY_REFERENCE_DEPTH_RATIO = 0.35f / 1.35f
  const val HOLO_CHALK_PARALLAX_SCALE = 0.50f
  const val MAX_VIRTUAL_SHIFT_FRACTION_X = 0.72f
  const val MAX_VIRTUAL_SHIFT_FRACTION_Y = 0.65f
  const val PHONE_TILT_MAX_SHIFT_X_M = 0.13f
  const val PHONE_TILT_MAX_SHIFT_Y_M = 0.09f

  fun sanitizeFinite(v: Float, minVal: Float, maxVal: Float, fallback: Float): Float {
    if (!v.isFinite()) return fallback
    return v.coerceIn(minVal, maxVal)
  }

  fun resolveEffectiveMode(
    requested: DeskWindow3DMode,
    supportsNativeStereo: Boolean = false
  ): DeskWindow3DMode = when (requested) {
    DeskWindow3DMode.OFF -> DeskWindow3DMode.OFF
    DeskWindow3DMode.AUTO_LIGHT_FIELD ->
      if (supportsNativeStereo) DeskWindow3DMode.SIDE_BY_SIDE_STEREO else DeskWindow3DMode.OFF_AXIS_2D_WINDOW
    else -> requested
  }

  fun solvePhoneTiltHeadPose(
    tiltX: Float,
    tiltY: Float,
    neutralTiltX: Float = 0f,
    neutralTiltY: Float = 0f,
    timestampMs: Long = 0L
  ): ViewerHeadPose {
    val nx = sanitizeFinite(tiltX - sanitizeFinite(neutralTiltX, -1f, 1f, 0f), -1f, 1f, 0f)
    val ny = sanitizeFinite(tiltY - sanitizeFinite(neutralTiltY, -1f, 1f, 0f), -1f, 1f, 0f)
    return ViewerHeadPose(
      x = nx * PHONE_TILT_MAX_SHIFT_X_M,
      y = ny * PHONE_TILT_MAX_SHIFT_Y_M,
      z = DEFAULT_NOMINAL_DISTANCE_M,
      timestampMs = timestampMs,
      isValid = true
    )
  }

  fun solveFrontCameraCentroidHeadPose(
    headCxNorm: Float,
    headCyNorm: Float,
    timestampMs: Long = 0L
  ): ViewerHeadPose {
    val cx = sanitizeFinite(headCxNorm, 0f, 1f, 0.50f)
    val cy = sanitizeFinite(headCyNorm, 0f, 1f, 0.35f)
    // Center of front-cam head box is (0.50, 0.35); viewer moving right shifts face left in front cam.
    val nx = sanitizeFinite(-(cx - 0.50f) * 2.2f, -1f, 1f, 0f)
    val ny = sanitizeFinite((0.35f - cy) * 2.2f, -1f, 1f, 0f)
    return ViewerHeadPose(
      x = nx * 0.16f,
      y = ny * 0.11f,
      z = DEFAULT_NOMINAL_DISTANCE_M,
      confidence01 = 0.85f,
      timestampMs = timestampMs,
      isValid = true
    )
  }

  fun sanitizeHeadPose(
    raw: ViewerHeadPose,
    neutralX: Float = 0f,
    neutralY: Float = 0f,
    neutralZ: Float = DEFAULT_NOMINAL_DISTANCE_M,
    depthStrength01: Float = 0.65f,
    lateralScale01: Float = 1f
  ): ViewerHeadPose {
    val strength = sanitizeFinite(depthStrength01, 0f, 1f, 0.65f)
    val latScale = sanitizeFinite(lateralScale01, 0f, 1f, 1f)
    val effLat = strength * latScale

    val safeNeuX = sanitizeFinite(neutralX, -MAX_HEAD_OFFSET_X_M, MAX_HEAD_OFFSET_X_M, 0f)
    val safeNeuY = sanitizeFinite(neutralY, -MAX_HEAD_OFFSET_Y_M, MAX_HEAD_OFFSET_Y_M, 0f)
    val safeNeuZ = sanitizeFinite(neutralZ, MIN_EYE_DISTANCE_M, MAX_EYE_DISTANCE_M, DEFAULT_NOMINAL_DISTANCE_M)

    if (!raw.isValid) {
      return ViewerHeadPose(timestampMs = raw.timestampMs, isValid = true)
    }

    val rawX = sanitizeFinite(raw.x, -MAX_HEAD_OFFSET_X_M, MAX_HEAD_OFFSET_X_M, safeNeuX)
    val rawY = sanitizeFinite(raw.y, -MAX_HEAD_OFFSET_Y_M, MAX_HEAD_OFFSET_Y_M, safeNeuY)
    val rawZ = sanitizeFinite(raw.z, MIN_EYE_DISTANCE_M, MAX_EYE_DISTANCE_M, safeNeuZ)

    val dx = sanitizeFinite((rawX - safeNeuX) * effLat, -MAX_HEAD_OFFSET_X_M, MAX_HEAD_OFFSET_X_M, 0f)
    val dy = sanitizeFinite((rawY - safeNeuY) * effLat, -MAX_HEAD_OFFSET_Y_M, MAX_HEAD_OFFSET_Y_M, 0f)
    val dz = sanitizeFinite(
      DEFAULT_NOMINAL_DISTANCE_M + (rawZ - safeNeuZ) * strength,
      MIN_EYE_DISTANCE_M,
      MAX_EYE_DISTANCE_M,
      DEFAULT_NOMINAL_DISTANCE_M
    )

    return ViewerHeadPose(
      x = dx,
      y = dy,
      z = dz,
      yawDeg = sanitizeFinite(raw.yawDeg, -45f, 45f, 0f),
      pitchDeg = sanitizeFinite(raw.pitchDeg, -35f, 35f, 0f),
      rollDeg = sanitizeFinite(raw.rollDeg, -30f, 30f, 0f),
      confidence01 = sanitizeFinite(raw.confidence01, 0f, 1f, 1f),
      timestampMs = raw.timestampMs,
      isValid = true
    )
  }

  fun solveOffAxisFrustum(
    headOffsetXMeters: Float,
    headOffsetYMeters: Float,
    eyeDistanceMeters: Float,
    baseFovDeg: Float,
    aspect: Float,
    nearClip: Float,
    farClip: Float,
    convergenceDistanceMeters: Float,
    additionalVirtualEyeShiftX: Float = 0f,
    effectiveVirtualIpdMeters: Float = 0f,
    disparityScreenFraction: Float = 0f,
    isDisparityClamped: Boolean = false
  ): KooimaFrustumResult {
    val safeFov = sanitizeFinite(baseFovDeg, MIN_FOV_DEG, MAX_FOV_DEG, 28f)
    val safeAspect = sanitizeFinite(aspect, MIN_ASPECT, MAX_ASPECT, 16f / 9f)
    val safeNear = sanitizeFinite(nearClip, 0.01f, 2.0f, 0.05f)
    val safeFar = sanitizeFinite(farClip, safeNear + 1f, 1000f, 100f)
    val safeConv = sanitizeFinite(convergenceDistanceMeters, max(0.35f, safeNear + 0.20f), 10f, 1.5f)

    val dx = sanitizeFinite(headOffsetXMeters, -MAX_HEAD_OFFSET_X_M, MAX_HEAD_OFFSET_X_M, 0f)
    val dy = sanitizeFinite(headOffsetYMeters, -MAX_HEAD_OFFSET_Y_M, MAX_HEAD_OFFSET_Y_M, 0f)
    val minSafeEyeZ = max(MIN_EYE_DISTANCE_M, safeNear + 0.15f)
    val d = sanitizeFinite(eyeDistanceMeters, minSafeEyeZ, MAX_EYE_DISTANCE_M, DEFAULT_NOMINAL_DISTANCE_M)

    val halfH = safeConv * tan((safeFov * 0.5 * PI / 180.0)).toFloat()
    val halfW = halfH * safeAspect

    val unitRatio = safeConv / DEFAULT_NOMINAL_DISTANCE_M
    val maxShiftX = halfW * MAX_VIRTUAL_SHIFT_FRACTION_X
    val maxShiftY = halfH * MAX_VIRTUAL_SHIFT_FRACTION_Y
    val extraShiftX = sanitizeFinite(additionalVirtualEyeShiftX, -maxShiftX * 0.5f, maxShiftX * 0.5f, 0f)

    val ex = (dx * unitRatio + extraShiftX).coerceIn(-maxShiftX, maxShiftX)
    val ey = (dy * unitRatio).coerceIn(-maxShiftY, maxShiftY)
    val ez = max(safeNear + 0.15f, safeConv * (d / DEFAULT_NOMINAL_DISTANCE_M))

    val nearOverEz = safeNear / ez
    val left = (-halfW - ex) * nearOverEz
    val right = (halfW - ex) * nearOverEz
    val bottom = (-halfH - ey) * nearOverEz
    val top = (halfH - ey) * nearOverEz

    return KooimaFrustumResult(
      isActive = true,
      left = left,
      right = right,
      bottom = bottom,
      top = top,
      near = safeNear,
      far = safeFar,
      eyeOffsetX = ex,
      eyeOffsetY = ey,
      eyeOffsetZ = safeConv - ez,
      effectiveVirtualIpdMeters = effectiveVirtualIpdMeters,
      disparityScreenFraction = disparityScreenFraction,
      isDisparityClamped = isDisparityClamped
    )
  }

  fun solveStereoPair(
    headOffsetXMeters: Float,
    headOffsetYMeters: Float,
    eyeDistanceMeters: Float,
    requestedIpdMeters: Float,
    baseFovDeg: Float,
    aspect: Float,
    nearClip: Float,
    farClip: Float,
    convergenceDistanceMeters: Float
  ): StereoKooimaPairResult {
    val safeFov = sanitizeFinite(baseFovDeg, MIN_FOV_DEG, MAX_FOV_DEG, 28f)
    val safeAspect = sanitizeFinite(aspect, MIN_ASPECT, MAX_ASPECT, 16f / 9f)
    val safeNear = sanitizeFinite(nearClip, 0.01f, 2.0f, 0.05f)
    val safeConv = sanitizeFinite(convergenceDistanceMeters, max(0.35f, safeNear + 0.20f), 10f, 1.5f)

    val clampedPhysicalIpd = sanitizeFinite(requestedIpdMeters, MIN_IPD_M, MAX_IPD_M, DEFAULT_IPD_M)
    val halfH = safeConv * tan((safeFov * 0.5 * PI / 180.0)).toFloat()
    val screenWidthVirtual = 2f * halfH * safeAspect

    val unitRatio = safeConv / DEFAULT_NOMINAL_DISTANCE_M
    val rawVirtualIpd = clampedPhysicalIpd * unitRatio
    val maxVirtualIpdForDisparity = (MAX_SCREEN_DISPARITY_FRACTION * screenWidthVirtual) / DISPARITY_REFERENCE_DEPTH_RATIO

    val clampedDisparity = rawVirtualIpd > maxVirtualIpdForDisparity
    val effectiveVirtualIpd = if (clampedDisparity) maxVirtualIpdForDisparity else rawVirtualIpd
    val disparityFrac = if (screenWidthVirtual > 1e-5f) {
      (effectiveVirtualIpd * DISPARITY_REFERENCE_DEPTH_RATIO) / screenWidthVirtual
    } else {
      0f
    }

    val halfVirtualIpd = 0.5f * effectiveVirtualIpd
    val leftEye = solveOffAxisFrustum(
      headOffsetXMeters = headOffsetXMeters,
      headOffsetYMeters = headOffsetYMeters,
      eyeDistanceMeters = eyeDistanceMeters,
      baseFovDeg = safeFov,
      aspect = safeAspect,
      nearClip = safeNear,
      farClip = farClip,
      convergenceDistanceMeters = safeConv,
      additionalVirtualEyeShiftX = -halfVirtualIpd,
      effectiveVirtualIpdMeters = effectiveVirtualIpd,
      disparityScreenFraction = disparityFrac,
      isDisparityClamped = clampedDisparity
    )
    val rightEye = solveOffAxisFrustum(
      headOffsetXMeters = headOffsetXMeters,
      headOffsetYMeters = headOffsetYMeters,
      eyeDistanceMeters = eyeDistanceMeters,
      baseFovDeg = safeFov,
      aspect = safeAspect,
      nearClip = safeNear,
      farClip = farClip,
      convergenceDistanceMeters = safeConv,
      additionalVirtualEyeShiftX = halfVirtualIpd,
      effectiveVirtualIpdMeters = effectiveVirtualIpd,
      disparityScreenFraction = disparityFrac,
      isDisparityClamped = clampedDisparity
    )

    return StereoKooimaPairResult(
      leftEye = leftEye,
      rightEye = rightEye,
      clampedPhysicalIpdMeters = clampedPhysicalIpd,
      effectiveVirtualIpdMeters = effectiveVirtualIpd,
      disparityScreenFraction = disparityFrac,
      isDisparityClamped = clampedDisparity
    )
  }

  fun buildViewportPayloadJson(
    active: Boolean,
    mode: DeskWindow3DMode,
    headPose: ViewerHeadPose,
    comfortIpdMm: Float
  ): String {
    val dx = sanitizeFinite(headPose.x, -MAX_HEAD_OFFSET_X_M, MAX_HEAD_OFFSET_X_M, 0f)
    val dy = sanitizeFinite(headPose.y, -MAX_HEAD_OFFSET_Y_M, MAX_HEAD_OFFSET_Y_M, 0f)
    val dz = sanitizeFinite(headPose.z, MIN_EYE_DISTANCE_M, MAX_EYE_DISTANCE_M, DEFAULT_NOMINAL_DISTANCE_M)
    val ipdMm = sanitizeFinite(comfortIpdMm, MIN_IPD_M * 1000f, MAX_IPD_M * 1000f, DEFAULT_IPD_M * 1000f)
    return String.format(
      Locale.US,
      "{\"active\":%s,\"mode\":%d,\"dx\":%.4f,\"dy\":%.4f,\"dz\":%.4f,\"ipdMm\":%.1f}",
      if (active) "true" else "false",
      mode.code,
      dx,
      dy,
      dz,
      ipdMm
    )
  }
}

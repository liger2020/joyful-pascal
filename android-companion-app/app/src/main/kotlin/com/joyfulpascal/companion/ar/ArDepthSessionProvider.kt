package com.joyfulpascal.companion.ar

import android.Manifest
import android.content.Context
import android.content.pm.PackageManager
import android.media.Image
import androidx.core.content.ContextCompat
import com.google.ar.core.ArCoreApk
import com.google.ar.core.Config
import com.google.ar.core.Session
import java.nio.ByteOrder
import java.util.Base64
import java.util.Locale
import kotlin.math.acos
import kotlin.math.max
import kotlin.math.min
import kotlin.math.roundToInt
import kotlin.math.sqrt

/**
 * Ephemeral RAM-only depth surface &amp; 64x48 occlusion grid snapshot for #40 (U7).
 * Never written to disk and never transmitted over any network socket.
 */
data class ArDepthFrameSnapshot(
  val isDepthApiActive: Boolean = false,
  val surfaceHeightY: Float = 0f,
  val normalX: Float = 0f,
  val normalY: Float = 1f,
  val normalZ: Float = 0f,
  val confidence01: Float = 0f,
  val gridWidth: Int = ArDepthMath.DEFAULT_GRID_WIDTH,
  val gridHeight: Int = ArDepthMath.DEFAULT_GRID_HEIGHT,
  val minRangeM: Float = ArDepthMath.DEPTH_RANGE_MIN_M,
  val maxRangeM: Float = ArDepthMath.DEPTH_RANGE_MAX_M,
  val avatarDepthM: Float = 1.45f,
  val depthGridBase64: String = ""
) {
  val surfaceSlopeDeg: Float
    get() {
      val mag = sqrt(normalX * normalX + normalY * normalY + normalZ * normalZ)
      if (!mag.isFinite() || mag < 1e-5f) return 0f
      val cosTheta = (normalY / mag).coerceIn(-1f, 1f)
      return Math.toDegrees(acos(cosTheta.toDouble())).toFloat()
    }

  fun toBridgeJson(): String {
    // Strictly allow RFC 4648 Base64 alphabet only (eliminates quote/backslash/script injection)
    val safeB64 = buildString(depthGridBase64.length) {
      for (ch in depthGridBase64) {
        if ((ch in 'A'..'Z') || (ch in 'a'..'z') || (ch in '0'..'9') || ch == '+' || ch == '/' || ch == '=') {
          append(ch)
        }
      }
    }
    return String.format(
      Locale.US,
      """{"active":%s,"surfaceHeightY":%.4f,"normalX":%.4f,"normalY":%.4f,"normalZ":%.4f,"confidence01":%.4f,"gridWidth":%d,"gridHeight":%d,"minRangeM":%.3f,"maxRangeM":%.3f,"avatarDepthM":%.3f,"depthGridBase64":"%s"}""",
      isDepthApiActive.toString(),
      if (surfaceHeightY.isFinite()) surfaceHeightY.coerceIn(-0.45f, 0.45f) else 0f,
      if (normalX.isFinite()) normalX.coerceIn(-1f, 1f) else 0f,
      if (normalY.isFinite()) normalY.coerceIn(0.1f, 1f) else 1f,
      if (normalZ.isFinite()) normalZ.coerceIn(-1f, 1f) else 0f,
      if (confidence01.isFinite()) confidence01.coerceIn(0f, 1f) else 0f,
      gridWidth.coerceIn(1, 128),
      gridHeight.coerceIn(1, 128),
      minRangeM.coerceIn(0.05f, 2.0f),
      maxRangeM.coerceIn(1.0f, 10.0f),
      if (avatarDepthM.isFinite()) avatarDepthM.coerceIn(0.35f, 4.0f) else 1.45f,
      safeB64
    )
  }

  companion object {
    val FLAT_FALLBACK = ArDepthFrameSnapshot(
      isDepthApiActive = false,
      surfaceHeightY = 0f,
      normalX = 0f,
      normalY = 1f,
      normalZ = 0f,
      confidence01 = 0f,
      depthGridBase64 = ""
    )
  }
}

/**
 * Pure deterministic ARCore 16-bit depth quantization, thermal rate throttling, and tabletop
 * surface-plane estimator matching `tests/golden/u7_motion_matching_depth_ik_vectors.json`.
 */
object ArDepthMath {
  const val DEPTH_RANGE_MIN_M: Float = 0.15f
  const val DEPTH_RANGE_MAX_M: Float = 4.00f
  const val DEFAULT_GRID_WIDTH: Int = 64
  const val DEFAULT_GRID_HEIGHT: Int = 48
  const val MAX_ANKLE_SLOPE_DEG: Float = 22.0f
  const val MAX_PELVIS_DROP_M: Float = 0.18f

  fun resolveTargetDepthHz(thermalTier: String?): Float =
    when (thermalTier?.trim()?.lowercase(Locale.US)) {
      "severe" -> 0.0f
      "moderate_30" -> 5.0f
      "moderate" -> 10.0f
      else -> 15.0f
    }

  fun quantizeDepthMm(
    depthMm: Int,
    minRangeM: Float = DEPTH_RANGE_MIN_M,
    maxRangeM: Float = DEPTH_RANGE_MAX_M
  ): Float {
    if (depthMm <= 0) return 0f
    val depthM = depthMm / 1000.0f
    val span = max(1e-5f, maxRangeM - minRangeM)
    val t = ((depthM - minRangeM) / span).coerceIn(0f, 1f)
    return (1.0f + t * 254.0f) / 255.0f
  }

  fun quantizeDepthMmToByte(
    depthMm: Int,
    minRangeM: Float = DEPTH_RANGE_MIN_M,
    maxRangeM: Float = DEPTH_RANGE_MAX_M
  ): Int {
    if (depthMm <= 0) return 0
    return (quantizeDepthMm(depthMm, minRangeM, maxRangeM) * 255.0f).roundToInt().coerceIn(1, 255)
  }

  /**
   * Downsamples a raw 16-bit millimeter depth buffer strictly in ephemeral RAM into a compact
   * `dstW x dstH` unsigned byte grid + estimated tabletop plane height &amp; surface normal,
   * with optional display-rotation compensation (0/90/180/270 deg).
   */
  fun downsampleDepth16BitsToSnapshot(
    depthMm: IntArray,
    srcWidth: Int,
    srcHeight: Int,
    dstWidth: Int = DEFAULT_GRID_WIDTH,
    dstHeight: Int = DEFAULT_GRID_HEIGHT,
    avatarDepthM: Float = 1.45f,
    displayRotationDeg: Int = 0,
    base64Encoder: (ByteArray) -> String = { bytes -> Base64.getEncoder().encodeToString(bytes) }
  ): ArDepthFrameSnapshot {
    if (srcWidth <= 0 || srcHeight <= 0 || dstWidth <= 0 || dstHeight <= 0 || depthMm.size < srcWidth * srcHeight) {
      return ArDepthFrameSnapshot.FLAT_FALLBACK
    }

    val rotNorm = ((displayRotationDeg % 360) + 360) % 360
    val grid = ByteArray(dstWidth * dstHeight)
    var validCount = 0
    var lowerBandSumM = 0.0
    var lowerBandCount = 0

    var leftSum = 0.0; var leftCnt = 0
    var rightSum = 0.0; var rightCnt = 0
    var nearSum = 0.0; var nearCnt = 0
    var farSum = 0.0; var farCnt = 0

    val yDeskStart = (dstHeight * 0.52f).toInt().coerceIn(0, dstHeight - 1)
    val yDeskMid = (dstHeight * 0.72f).toInt().coerceIn(yDeskStart, dstHeight - 1)
    val yDeskEnd = (dstHeight * 0.92f).toInt().coerceIn(yDeskMid, dstHeight - 1)
    val xDeskStart = (dstWidth * 0.25f).toInt().coerceIn(0, dstWidth - 1)
    val xDeskMid = dstWidth / 2
    val xDeskEnd = (dstWidth * 0.75f).toInt().coerceIn(xDeskMid, dstWidth - 1)

    for (dy in 0 until dstHeight) {
      val dstRow = dy * dstWidth
      val vNorm = (dy + 0.5f) / dstHeight
      for (dx in 0 until dstWidth) {
        val uNorm = (dx + 0.5f) / dstWidth
        val (suNorm, svNorm) = when (rotNorm) {
          90 -> vNorm to (1f - uNorm)
          180 -> (1f - uNorm) to (1f - vNorm)
          270 -> (1f - vNorm) to uNorm
          else -> uNorm to vNorm
        }
        val sx = (suNorm * srcWidth).toInt().coerceIn(0, srcWidth - 1)
        val sy = (svNorm * srcHeight).toInt().coerceIn(0, srcHeight - 1)
        val mm = depthMm[sy * srcWidth + sx] and 0xFFFF
        val qByte = quantizeDepthMmToByte(mm)
        grid[dstRow + dx] = qByte.toByte()
        if (qByte > 0) {
          validCount++
          if (dy in yDeskStart..yDeskEnd && dx in xDeskStart..xDeskEnd) {
            val dm = mm / 1000.0
            lowerBandSumM += dm
            lowerBandCount++
            if (dx < xDeskMid) { leftSum += dm; leftCnt++ } else { rightSum += dm; rightCnt++ }
            if (dy < yDeskMid) { farSum += dm; farCnt++ } else { nearSum += dm; nearCnt++ }
          }
        }
      }
    }

    val coverage = validCount.toFloat() / max(1, dstWidth * dstHeight).toFloat()
    if (coverage < 0.08f || lowerBandCount < 8) {
      return ArDepthFrameSnapshot.FLAT_FALLBACK
    }

    val meanDeskDepthM = (lowerBandSumM / lowerBandCount).toFloat().coerceIn(DEPTH_RANGE_MIN_M, DEPTH_RANGE_MAX_M)
    val leftAvg = if (leftCnt > 0) (leftSum / leftCnt).toFloat() else meanDeskDepthM
    val rightAvg = if (rightCnt > 0) (rightSum / rightCnt).toFloat() else meanDeskDepthM
    val nearAvg = if (nearCnt > 0) (nearSum / nearCnt).toFloat() else meanDeskDepthM
    val farAvg = if (farCnt > 0) (farSum / farCnt).toFloat() else meanDeskDepthM

    val slopeX = ((leftAvg - rightAvg) * 0.45f).coerceIn(-0.36f, 0.36f)
    val slopeZ = ((farAvg - nearAvg - 0.14f) * 0.30f).coerceIn(-0.36f, 0.36f)
    val nyRaw = 1.0f
    val nMag = sqrt(slopeX * slopeX + nyRaw * nyRaw + slopeZ * slopeZ).coerceAtLeast(1e-5f)
    val nx = slopeX / nMag
    val ny = nyRaw / nMag
    val nz = slopeZ / nMag

    val heightDeltaY = ((avatarDepthM - meanDeskDepthM) * 0.12f).coerceIn(-MAX_PELVIS_DROP_M, 0.12f)
    val confidence = (coverage * 1.35f).coerceIn(0.15f, 1.0f)

    return ArDepthFrameSnapshot(
      isDepthApiActive = true,
      surfaceHeightY = heightDeltaY,
      normalX = nx,
      normalY = ny,
      normalZ = nz,
      confidence01 = confidence,
      gridWidth = dstWidth,
      gridHeight = dstHeight,
      minRangeM = DEPTH_RANGE_MIN_M,
      maxRangeM = DEPTH_RANGE_MAX_M,
      avatarDepthM = meanDeskDepthM.coerceIn(0.55f, 3.20f),
      depthGridBase64 = base64Encoder(grid)
    )
  }

  /**
   * Produces a zero-camera-contention live tabletop contact snapshot from the device's gravity
   * sensor while Camera2 owns the rear AR passthrough stream (no occlusion false positives,
   * smooth bounded tabletop slope contact for Miyuki's feet).
   */
  fun createSurfaceSnapshotFromGravity(
    gx: Float,
    gy: Float,
    gz: Float,
    avatarDepthM: Float = 1.45f
  ): ArDepthFrameSnapshot {
    if (!gx.isFinite() || !gy.isFinite() || !gz.isFinite()) return ArDepthFrameSnapshot.FLAT_FALLBACK
    val mag = sqrt(gx * gx + gy * gy + gz * gz)
    if (mag < 1.0f) return ArDepthFrameSnapshot.FLAT_FALLBACK
    // Map subtle device tilt relative to vertical into a gentle clamped tabletop slope (<= 14 deg)
    val nx = (-(gx / mag) * 0.22f).coerceIn(-0.24f, 0.24f)
    val nz = (((gz / mag) - 0.35f) * 0.18f).coerceIn(-0.24f, 0.24f)
    val ny = 1.0f
    val nMag = sqrt(nx * nx + ny * ny + nz * nz)
    return ArDepthFrameSnapshot(
      isDepthApiActive = true,
      surfaceHeightY = 0f,
      normalX = nx / nMag,
      normalY = ny / nMag,
      normalZ = nz / nMag,
      confidence01 = 0.65f,
      gridWidth = DEFAULT_GRID_WIDTH,
      gridHeight = DEFAULT_GRID_HEIGHT,
      minRangeM = DEPTH_RANGE_MIN_M,
      maxRangeM = DEPTH_RANGE_MAX_M,
      avatarDepthM = avatarDepthM.coerceIn(0.55f, 3.20f),
      depthGridBase64 = ""
    )
  }

  fun computeSurfaceContactMetrics(
    rootY: Float,
    leftSurfaceY: Float,
    rightSurfaceY: Float,
    nx: Float,
    ny: Float,
    nz: Float,
    weight: Float = 1.0f
  ): Triple<Float, Float, Float> {
    var x = if (nx.isFinite()) nx else 0f
    var y = if (ny.isFinite()) ny else 1f
    var z = if (nz.isFinite()) nz else 0f
    val mag = sqrt(x * x + y * y + z * z)
    if (mag < 1e-6f) {
      x = 0f; y = 1f; z = 0f
    } else {
      x /= mag; y /= mag; z /= mag
    }
    if (y < 0f) { x = -x; y = -y; z = -z }

    val w = if (weight.isFinite()) weight.coerceIn(0f, 1f) else 1f
    val minDelta = min(leftSurfaceY - rootY, rightSurfaceY - rootY)
    val pelvisDrop = minDelta.coerceIn(-MAX_PELVIS_DROP_M, 0f) * w
    val safeNy = max(y, 1e-5f)
    val pitchDeg = Math.toDegrees(kotlin.math.atan2(z.toDouble(), safeNy.toDouble())).toFloat()
      .coerceIn(-MAX_ANKLE_SLOPE_DEG, MAX_ANKLE_SLOPE_DEG)
    val rollDeg = Math.toDegrees(kotlin.math.atan2((-x).toDouble(), safeNy.toDouble())).toFloat()
      .coerceIn(-MAX_ANKLE_SLOPE_DEG, MAX_ANKLE_SLOPE_DEG)
    return Triple(pelvisDrop, pitchDeg, rollDeg)
  }
}

/**
 * Strictly optional ARCore Depth API probe &amp; thread-safe ephemeral session helper.
 * Privacy &amp; Lifecycle Guarantees:
 * 1. Never requires ARCore installation (`android:value="optional"`).
 * 2. Requires granted `CAMERA` permission and an explicit GLES camera texture ID before calling
 *    `Session.update()` so it never contends with Camera2 or throws `MissingGlContextException`.
 * 3. Synchronizes all native JNI session calls under `sessionLock`, closes every acquired `Image`
 *    inside `finally`, writes zero disk/network bytes, and tears down cleanly on `stopAndRelease()`.
 */
class ArDepthSessionProvider(
  private val context: Context? = null
) {
  private val sessionLock = Any()
  private var session: Session? = null
  private var boundCameraTextureId: Int = -1
  @Volatile private var depthSupported: Boolean = false
  private var reusableDepthBuffer: IntArray = IntArray(0)

  val isDepthApiSupported: Boolean
    get() = depthSupported

  fun probeSupport(): Boolean {
    val ctx = context ?: return false
    val supported = runCatching {
      val availability = ArCoreApk.getInstance().checkAvailability(ctx)
      availability.isSupported
    }.getOrDefault(false)
    depthSupported = supported
    return supported
  }

  /**
   * Starts an ARCore Depth session ONLY when `CAMERA` permission is granted, ARCore Depth
   * `AUTOMATIC` is supported, and a valid GLES external camera texture ID (`> 0`) is supplied
   * by a dedicated GL host (preventing Camera2 contention and `MissingGlContextException`).
   */
  fun startIfSupported(glCameraTextureId: Int = -1): Boolean {
    val ctx = context ?: return false
    if (glCameraTextureId <= 0) return false
    val hasPerm = runCatching {
      ContextCompat.checkSelfPermission(ctx, Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED
    }.getOrDefault(false)
    if (!hasPerm) return false

    synchronized(sessionLock) {
      if (session != null) return true
      return runCatching {
        if (!probeSupport()) return@runCatching false
        val newSession = Session(ctx)
        if (!newSession.isDepthModeSupported(Config.DepthMode.AUTOMATIC)) {
          newSession.close()
          depthSupported = false
          return@runCatching false
        }
        val cfg = newSession.config
        cfg.depthMode = Config.DepthMode.AUTOMATIC
        cfg.updateMode = Config.UpdateMode.LATEST_CAMERA_IMAGE
        newSession.configure(cfg)
        newSession.setCameraTextureName(glCameraTextureId)
        newSession.resume()
        session = newSession
        boundCameraTextureId = glCameraTextureId
        depthSupported = true
        true
      }.getOrElse {
        stopAndReleaseLocked()
        false
      }
    }
  }

  fun pollDepthSnapshot(displayRotationDeg: Int = 0): ArDepthFrameSnapshot? {
    synchronized(sessionLock) {
      val active = session ?: return null
      if (boundCameraTextureId <= 0) return null
      return runCatching {
        val frame = active.update()
        val depthImage: Image = frame.acquireDepthImage16Bits()
        try {
          val plane = depthImage.planes[0]
          val width = depthImage.width
          val height = depthImage.height
          val rowStride = plane.rowStride
          val pixelStride = plane.pixelStride
          val buf = plane.buffer.duplicate().order(ByteOrder.LITTLE_ENDIAN)
          val total = width * height
          if (reusableDepthBuffer.size < total) {
            reusableDepthBuffer = IntArray(total)
          }
          var outIdx = 0
          for (y in 0 until height) {
            val rowBase = y * rowStride
            for (x in 0 until width) {
              val offset = rowBase + x * pixelStride
              val mm = buf.getShort(offset).toInt() and 0xFFFF
              reusableDepthBuffer[outIdx++] = mm
            }
          }
          ArDepthMath.downsampleDepth16BitsToSnapshot(
            depthMm = reusableDepthBuffer,
            srcWidth = width,
            srcHeight = height,
            displayRotationDeg = displayRotationDeg
          )
        } finally {
          depthImage.close()
        }
      }.getOrNull()
    }
  }

  fun pause() {
    synchronized(sessionLock) {
      runCatching { session?.pause() }
    }
  }

  fun stopAndRelease() {
    synchronized(sessionLock) {
      stopAndReleaseLocked()
    }
  }

  private fun stopAndReleaseLocked() {
    val cur = session
    session = null
    boundCameraTextureId = -1
    runCatching { cur?.pause() }
    runCatching { cur?.close() }
  }
}

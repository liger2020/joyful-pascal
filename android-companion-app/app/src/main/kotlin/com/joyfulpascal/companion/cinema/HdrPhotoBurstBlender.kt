package com.joyfulpascal.companion.cinema

import kotlin.math.abs
import kotlin.math.exp
import kotlin.math.max
import kotlin.math.min
import kotlin.math.pow
import kotlin.math.roundToInt
import kotlin.math.sqrt

/**
 * Round 3 (#11 / U16): Pure-JVM / Android Mertens well-exposedness + saturation + local Laplacian
 * contrast exposure-bracket HDR fusion and aspect-ratio center cropping.
 * Matches tests/golden/u16_cinema_mv_photo2_vectors.json identically with Desktop C# & Python.
 */
data class AspectCropRect(
  val x: Int,
  val y: Int,
  val width: Int,
  val height: Int
)

object HdrPhotoBurstBlender {

  fun aspectRatioForPreset(preset: String): Double = when (preset) {
    "Ratio9x16" -> 9.0 / 16.0
    "Ratio1x1" -> 1.0
    "Ratio239x1" -> 2.39
    else -> 16.0 / 9.0
  }

  fun computeAspectCropRect(srcWidth: Int, srcHeight: Int, preset: String): AspectCropRect {
    val w = max(2, srcWidth)
    val h = max(2, srcHeight)
    val targetRatio = aspectRatioForPreset(preset)
    val srcRatio = w.toDouble() / h.toDouble()
    if (abs(srcRatio - targetRatio) < 1e-4) {
      return AspectCropRect(0, 0, w, h)
    }
    return if (srcRatio > targetRatio) {
      var cropW = (h * targetRatio).roundToInt()
      if (cropW >= 2 && (cropW and 1) != 0) cropW -= 1
      cropW = cropW.coerceIn(2, w)
      AspectCropRect((w - cropW) / 2, 0, cropW, h)
    } else {
      var cropH = (w / targetRatio).roundToInt()
      if (cropH >= 2 && (cropH and 1) != 0) cropH -= 1
      cropH = cropH.coerceIn(2, h)
      AspectCropRect(0, (h - cropH) / 2, w, cropH)
    }
  }

  /**
   * Fuses K sRGB [0..1] RGB triplets (width * height * 3 floats per bracket) using Mertens
   * well-exposedness + saturation + local Laplacian contrast weights.
   */
  fun fuseExposureBracketsFloatRgb(
    bracketsRgb: List<FloatArray>,
    width: Int,
    height: Int
  ): FloatArray {
    if (bracketsRgb.isEmpty() || width <= 0 || height <= 0) return FloatArray(0)
    val pixelCount = width * height
    val requiredLen = pixelCount * 3
    if (bracketsRgb.size == 1) {
      return bracketsRgb[0].copyOf(requiredLen)
    }

    val kCount = bracketsRgb.size
    val lumas = Array(kCount) { k ->
      val frame = bracketsRgb[k]
      FloatArray(pixelCount) { idx ->
        val o = idx * 3
        val r = frame[o].coerceIn(0f, 1f)
        val g = frame[o + 1].coerceIn(0f, 1f)
        val b = frame[o + 2].coerceIn(0f, 1f)
        0.2126f * r + 0.7152f * g + 0.0722f * b
      }
    }

    val out = FloatArray(requiredLen)
    val weights = DoubleArray(kCount)

    for (y in 0 until height) {
      val yUp = max(0, y - 1)
      val yDown = min(height - 1, y + 1)
      val rowOff = y * width
      val rowUp = yUp * width
      val rowDown = yDown * width

      for (x in 0 until width) {
        val idx = rowOff + x
        val xLeft = max(0, x - 1)
        val xRight = min(width - 1, x + 1)
        val o = idx * 3
        var wSum = 0.0

        for (k in 0 until kCount) {
          val frame = bracketsRgb[k]
          val r = frame[o].coerceIn(0f, 1f).toDouble()
          val g = frame[o + 1].coerceIn(0f, 1f).toDouble()
          val b = frame[o + 2].coerceIn(0f, 1f).toDouble()

          val dr = (r - 0.5) / 0.2
          val dg = (g - 0.5) / 0.2
          val db = (b - 0.5) / 0.2
          val wellExp = exp(-0.5 * (dr * dr + dg * dg + db * db))

          val mu = (r + g + b) / 3.0
          val sat = sqrt(((r - mu) * (r - mu) + (g - mu) * (g - mu) + (b - mu) * (b - mu)) / 3.0)

          val lum = lumas[k]
          val contrast = abs(
            4.0 * lum[idx] -
              lum[rowOff + xLeft] -
              lum[rowOff + xRight] -
              lum[rowUp + x] -
              lum[rowDown + x]
          )

          val wk = (contrast + 1e-4).pow(0.35) * (sat + 1e-4).pow(0.25) * (wellExp + 1e-4) + 1e-6
          weights[k] = wk
          wSum += wk
        }

        var fr = 0.0
        var fg = 0.0
        var fb = 0.0
        if (wSum > 1e-12) {
          val inv = 1.0 / wSum
          for (k in 0 until kCount) {
            val nw = weights[k] * inv
            val frame = bracketsRgb[k]
            fr += nw * frame[o].coerceIn(0f, 1f)
            fg += nw * frame[o + 1].coerceIn(0f, 1f)
            fb += nw * frame[o + 2].coerceIn(0f, 1f)
          }
        }
        out[o] = fr.toFloat().coerceIn(0f, 1f)
        out[o + 1] = fg.toFloat().coerceIn(0f, 1f)
        out[o + 2] = fb.toFloat().coerceIn(0f, 1f)
      }
    }
    return out
  }

  /**
   * Convenience ARGB_8888 pixel array fusion for Android Bitmaps + optional center crop.
   */
  fun fuseExposureBracketsArgb(
    bracketsArgb: List<IntArray>,
    width: Int,
    height: Int,
    aspectPreset: String = "Ratio16x9"
  ): Pair<IntArray, AspectCropRect> {
    val crop = computeAspectCropRect(width, height, aspectPreset)
    if (bracketsArgb.isEmpty() || width <= 0 || height <= 0) return IntArray(0) to crop
    val pixelCount = width * height
    val floatBrackets = bracketsArgb.map { argb ->
      FloatArray(pixelCount * 3).also { dst ->
        for (i in 0 until pixelCount) {
          val p = argb[i]
          val o = i * 3
          dst[o] = ((p ushr 16) and 0xFF) / 255f
          dst[o + 1] = ((p ushr 8) and 0xFF) / 255f
          dst[o + 2] = (p and 0xFF) / 255f
        }
      }
    }
    val fused = fuseExposureBracketsFloatRgb(floatBrackets, width, height)
    val out = IntArray(crop.width * crop.height)
    for (cy in 0 until crop.height) {
      val srcY = crop.y + cy
      for (cx in 0 until crop.width) {
        val srcIdx = (srcY * width + (crop.x + cx)) * 3
        val r = (fused[srcIdx] * 255f).roundToInt().coerceIn(0, 255)
        val g = (fused[srcIdx + 1] * 255f).roundToInt().coerceIn(0, 255)
        val b = (fused[srcIdx + 2] * 255f).roundToInt().coerceIn(0, 255)
        out[cy * crop.width + cx] = (0xFF shl 24) or (r shl 16) or (g shl 8) or b
      }
    }
    return out to crop
  }
}

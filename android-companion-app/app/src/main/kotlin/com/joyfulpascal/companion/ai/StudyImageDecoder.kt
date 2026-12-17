package com.joyfulpascal.companion.ai

import android.content.ContentResolver
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.net.Uri
import java.io.ByteArrayOutputStream
import kotlin.math.max
import kotlin.math.roundToInt

/**
 * Zero-disk RAM-only sampled image decoder for Vision Q&A.
 * Never writes selected screenshots or photos to filesDir, cacheDir, SQLite, or SharedPreferences.
 */
object StudyImageDecoder {
  const val MAX_IMAGE_BYTES = 16 * 1024 * 1024
  const val DEFAULT_MAX_DIM_PX = 1024
  const val MAX_IMAGE_DIMENSION_PX = 16384
  const val MAX_IMAGE_PIXELS = 64_000_000L

  fun decodeSampledBitmapFromUri(
    contentResolver: ContentResolver,
    uri: Uri,
    maxDimPx: Int = DEFAULT_MAX_DIM_PX
  ): Result<Bitmap> = runCatching {
    val bytes = contentResolver.openInputStream(uri)?.use { input ->
      val out = ByteArrayOutputStream()
      val buf = ByteArray(16384)
      var total = 0
      while (true) {
        val read = input.read(buf)
        if (read < 0) break
        total += read
        if (total > MAX_IMAGE_BYTES) {
          throw IllegalArgumentException("Selected image exceeds 16 MB safety limit.")
        }
        out.write(buf, 0, read)
      }
      out.toByteArray()
    } ?: throw IllegalStateException("Cannot open selected image URI.")

    decodeSampledBitmapFromBytes(bytes, maxDimPx).getOrThrow()
  }

  fun decodeSampledBitmapFromBytes(
    bytes: ByteArray,
    maxDimPx: Int = DEFAULT_MAX_DIM_PX
  ): Result<Bitmap> = runCatching {
    if (bytes.isEmpty() || bytes.size > MAX_IMAGE_BYTES) {
      throw IllegalArgumentException("Image payload empty or exceeds 16 MB.")
    }
    val safeMaxDim = maxDimPx.coerceIn(64, 2048)

    val bounds = BitmapFactory.Options().apply { inJustDecodeBounds = true }
    BitmapFactory.decodeByteArray(bytes, 0, bytes.size, bounds)
    validateImageBounds(bounds.outWidth, bounds.outHeight).getOrThrow()

    val sampleSize = calculateInSampleSize(bounds.outWidth, bounds.outHeight, safeMaxDim)
    val decodeOpts = BitmapFactory.Options().apply {
      inJustDecodeBounds = false
      inSampleSize = sampleSize
      inPreferredConfig = Bitmap.Config.ARGB_8888
    }
    val decoded = BitmapFactory.decodeByteArray(bytes, 0, bytes.size, decodeOpts)
      ?: throw IllegalStateException("BitmapFactory failed to decode image.")

    val maxSide = max(decoded.width, decoded.height)
    val sized = if (maxSide > safeMaxDim) {
      val scale = safeMaxDim.toFloat() / maxSide.toFloat()
      val targetW = max(1, (decoded.width * scale).roundToInt())
      val targetH = max(1, (decoded.height * scale).roundToInt())
      val scaled = Bitmap.createScaledBitmap(decoded, targetW, targetH, true)
      if (scaled !== decoded) decoded.recycle()
      scaled
    } else {
      decoded
    }

    if (sized.config != Bitmap.Config.ARGB_8888) {
      val argb = sized.copy(Bitmap.Config.ARGB_8888, false)
      if (argb != null && argb !== sized) {
        sized.recycle()
        return@runCatching argb
      }
    }
    sized
  }

  internal fun validateImageBounds(width: Int, height: Int): Result<Unit> = runCatching {
    if (width <= 0 || height <= 0) {
      throw IllegalArgumentException("Unable to decode image dimensions.")
    }
    val totalPixels = width.toLong() * height.toLong()
    if (width > MAX_IMAGE_DIMENSION_PX || height > MAX_IMAGE_DIMENSION_PX || totalPixels > MAX_IMAGE_PIXELS) {
      throw IllegalArgumentException("Image dimensions (${width}x${height}) exceed safety limit.")
    }
  }

  internal fun calculateInSampleSize(width: Int, height: Int, maxDimPx: Int): Int {
    val safeMaxDim = maxDimPx.coerceAtLeast(1)
    var inSampleSize = 1
    if (width > safeMaxDim || height > safeMaxDim) {
      val halfW = width / 2
      val halfH = height / 2
      while (inSampleSize < Int.MAX_VALUE / 2 &&
        ((halfW / inSampleSize) >= safeMaxDim || (halfH / inSampleSize) >= safeMaxDim)
      ) {
        inSampleSize *= 2
      }
    }
    return inSampleSize
  }
}

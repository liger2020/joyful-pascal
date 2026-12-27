package com.joyfulpascal.companion.ai

import java.io.ByteArrayOutputStream
import java.nio.charset.StandardCharsets
import java.util.zip.DataFormatException
import java.util.zip.Inflater

/**
 * Pure JVM/Kotlin PDF text extractor supporting uncompressed and /FlateDecode streams,
 * literal (...) and hex <...> Tj/TJ/'/" operators, with 16 MB payload and 8 MB stream caps.
 */
object ManagedPdfTextExtractor {
  const val MAX_PDF_BYTES = 16 * 1024 * 1024
  const val MAX_DECOMPRESSED_STREAM_BYTES = 8 * 1024 * 1024
  const val MAX_TOTAL_DECOMPRESSED_BYTES = 16 * 1024 * 1024
  const val MAX_STREAM_COUNT = 256
  const val MAX_EXTRACTED_CHARS = 2_000_000

  private val STREAM_TOKEN = "stream".toByteArray(StandardCharsets.US_ASCII)
  private val END_STREAM_TOKEN = "endstream".toByteArray(StandardCharsets.US_ASCII)
  private val END_OBJ_TOKEN = "endobj".toByteArray(StandardCharsets.US_ASCII)
  private val SKIP_DICT_TOKENS = listOf(
    "/Subtype /Image", "/Subtype/Image", "/DCTDecode",
    "/ASCII85Decode", "/ASCIIHexDecode", "/LZWDecode", "/JPXDecode"
  )
  private val PDF_INT_WIDTH_REGEX = Regex("/Width\\s+(\\d{1,6})\\b")
  private val PDF_INT_HEIGHT_REGEX = Regex("/Height\\s+(\\d{1,6})\\b")
  private val PDF_INT_BPC_REGEX = Regex("/BitsPerComponent\\s+(\\d{1,3})\\b")

  fun tryExtractText(pdfBytes: ByteArray): Result<String> {
    if (pdfBytes.size < 8 || pdfBytes.size > MAX_PDF_BYTES) {
      return Result.failure(IllegalArgumentException("PDF payload empty or exceeds 16 MB."))
    }
    if (!hasPdfHeader(pdfBytes)) {
      return Result.failure(IllegalArgumentException("Invalid PDF header (expected %PDF-)."))
    }

    val output = StringBuilder(4096)
    var pos = 0
    var streamCount = 0
    var totalDecompressedBytes = 0
    while (pos < pdfBytes.size) {
      val streamIdx = indexOfToken(pdfBytes, STREAM_TOKEN, pos)
      if (streamIdx < 0) break
      val payloadStart = findStreamPayloadStart(pdfBytes, streamIdx)
      if (payloadStart < 0) { pos = streamIdx + STREAM_TOKEN.size; continue }
      val endIdx = indexOfToken(pdfBytes, END_STREAM_TOKEN, payloadStart)
      if (endIdx < 0) break

      streamCount++
      if (streamCount > MAX_STREAM_COUNT) {
        return Result.failure(IllegalArgumentException("PDF exceeded maximum stream count limit ($MAX_STREAM_COUNT)."))
      }

      var payloadEnd = endIdx
      if (payloadEnd > payloadStart && pdfBytes[payloadEnd - 1] == '\n'.code.toByte()) payloadEnd--
      if (payloadEnd > payloadStart && pdfBytes[payloadEnd - 1] == '\r'.code.toByte()) payloadEnd--

      val searchFrom = maxOf(pos, streamIdx - 2048)
      val lastEndObj = lastIndexOfToken(pdfBytes, END_OBJ_TOKEN, searchFrom, streamIdx)
      val dictStart = if (lastEndObj >= 0) lastEndObj + END_OBJ_TOKEN.size else searchFrom
      val dictHeader = String(pdfBytes, dictStart, streamIdx - dictStart, StandardCharsets.US_ASCII)
      val skipStream = SKIP_DICT_TOKENS.any { dictHeader.contains(it, ignoreCase = true) }

      if (!skipStream && payloadEnd > payloadStart) {
        val remainingBudget = MAX_TOTAL_DECOMPRESSED_BYTES - totalDecompressedBytes
        if (remainingBudget <= 0) {
          return Result.failure(IllegalArgumentException("PDF exceeded 16 MB cumulative decompression-bomb limit."))
        }
        val streamCap = minOf(MAX_DECOMPRESSED_STREAM_BYTES, remainingBudget)
        val len = payloadEnd - payloadStart
        val contentBytes = if (dictHeader.contains("/FlateDecode", ignoreCase = true)) {
          val decomp = tryDecompressFlate(pdfBytes, payloadStart, len, streamCap)
          if (decomp.isFailure) return Result.failure(decomp.exceptionOrNull()!!)
          decomp.getOrThrow()
        } else {
          if (len > streamCap) {
            val msg = if (len > MAX_DECOMPRESSED_STREAM_BYTES) {
              "PDF stream exceeds 8 MB safety cap."
            } else {
              "PDF exceeded 16 MB cumulative decompression-bomb limit."
            }
            return Result.failure(IllegalArgumentException(msg))
          }
          pdfBytes.copyOfRange(payloadStart, payloadEnd)
        }
        if (contentBytes.isNotEmpty()) {
          totalDecompressedBytes += contentBytes.size
          extractTextOperators(contentBytes, output, MAX_EXTRACTED_CHARS)
          if (output.length >= MAX_EXTRACTED_CHARS) {
            return Result.failure(IllegalArgumentException("PDF exceeded maximum extracted character budget."))
          }
        }
      }
      pos = endIdx + END_STREAM_TOKEN.size
    }

    val normalized = normalizeWhitespace(output.toString())
    return if (normalized.isEmpty()) Result.failure(IllegalStateException("No readable text operators found in PDF."))
    else Result.success(normalized)
  }

  private fun hasPdfHeader(data: ByteArray): Boolean {
    val limit = minOf(data.size - 5, 1024)
    for (i in 0..limit) {
      if (data[i] == '%'.code.toByte() && data[i + 1] == 'P'.code.toByte() &&
        data[i + 2] == 'D'.code.toByte() && data[i + 3] == 'F'.code.toByte() && data[i + 4] == '-'.code.toByte()
      ) return true
    }
    return false
  }

  private fun findStreamPayloadStart(data: ByteArray, idx: Int): Int {
    if (idx > 0) {
      val prev = data[idx - 1].toInt() and 0xFF
      if (prev != '>'.code && prev != ' '.code && prev != '\r'.code && prev != '\n'.code && prev != '\t'.code) return -1
    }
    val after = idx + STREAM_TOKEN.size
    if (after >= data.size) return -1
    if (data[after] == '\r'.code.toByte() && after + 1 < data.size && data[after + 1] == '\n'.code.toByte()) return after + 2
    return if (data[after] == '\n'.code.toByte() || data[after] == '\r'.code.toByte()) after + 1 else -1
  }

  internal fun hasRfc1950ZlibHeader(src: ByteArray, offset: Int, length: Int): Boolean {
    if (length < 2 || offset < 0 || offset + 1 >= src.size) return false
    val b0 = src[offset].toInt() and 0xFF
    val b1 = src[offset + 1].toInt() and 0xFF
    return (b0 and 0x0F) == 8 && (((b0 shl 8) or b1) % 31) == 0
  }

  private fun tryDecompressFlate(src: ByteArray, offset: Int, length: Int, maxOutputBytes: Int): Result<ByteArray> {
    if (length <= 0) return Result.success(ByteArray(0))
    val hasZlibHeader = hasRfc1950ZlibHeader(src, offset, length)
    val primary = inflateWithNowrap(src, offset, length, nowrap = !hasZlibHeader, maxOutputBytes = maxOutputBytes)
    if (primary.isSuccess) return primary
    if (primary.exceptionOrNull() is DataFormatException) {
      val fallback = inflateWithNowrap(src, offset, length, nowrap = hasZlibHeader, maxOutputBytes = maxOutputBytes)
      if (fallback.isSuccess) return fallback
    }
    return primary
  }

  private fun inflateWithNowrap(src: ByteArray, offset: Int, length: Int, nowrap: Boolean, maxOutputBytes: Int): Result<ByteArray> {
    val inflater = Inflater(nowrap)
    return try {
      inflater.setInput(src, offset, length)
      val output = ByteArrayOutputStream(minOf(length * 4, 65536))
      val buffer = ByteArray(16384)
      var total = 0
      while (!inflater.finished()) {
        val count = inflater.inflate(buffer)
        if (count > 0) {
          total += count
          if (total > maxOutputBytes) {
            val msg = if (maxOutputBytes < MAX_DECOMPRESSED_STREAM_BYTES) {
              "PDF exceeded 16 MB cumulative decompression-bomb limit."
            } else {
              "PDF FlateDecode stream exceeded 8 MB decompression-bomb limit."
            }
            return Result.failure(IllegalArgumentException(msg))
          }
          output.write(buffer, 0, count)
        } else if (inflater.needsDictionary()) {
          return Result.failure(DataFormatException("PDF FlateDecode stream requires preset dictionary."))
        } else if (inflater.needsInput()) {
          if (total == 0) return Result.failure(DataFormatException("Truncated or non-matching PDF FlateDecode stream."))
          break
        } else if (inflater.finished()) break
      }
      Result.success(output.toByteArray())
    } catch (ex: Exception) {
      Result.failure(ex)
    } finally {
      inflater.end()
    }
  }

  private fun extractTextOperators(streamBytes: ByteArray, sb: StringBuilder, maxChars: Int) {
    val pending = StringBuilder(128)
    var inArray = false
    var i = 0
    while (i < streamBytes.size && sb.length < maxChars) {
      val b = streamBytes[i].toInt() and 0xFF
      if (b == '('.code) { val (s, next) = readLiteralString(streamBytes, i); pending.append(s); i = next; continue }
      if (b == '<'.code && i + 1 < streamBytes.size && (streamBytes[i + 1].toInt() and 0xFF) != '<'.code) {
        val (s, next) = readHexString(streamBytes, i); pending.append(s); i = next; continue
      }
      if (b == '['.code) { inArray = true; i++; continue }
      if (b == ']'.code) { inArray = false; i++; continue }
      if (inArray && (b == '-'.code || b in '0'.code..'9'.code)) {
        val ns = i; if (b == '-'.code) i++
        while (i < streamBytes.size && ((streamBytes[i].toInt() and 0xFF).let { it in '0'.code..'9'.code || it == '.'.code })) i++
        val kern = String(streamBytes, ns, i - ns, StandardCharsets.US_ASCII).toDoubleOrNull()
        if (kern != null && kern < -120.0 && pending.isNotEmpty() && pending[pending.length - 1] != ' ') pending.append(' ')
        continue
      }
      if (b == '\''.code || b == '"'.code) {
        if (pending.isNotEmpty()) { appendCapped(sb, pending, maxChars); if (sb.length < maxChars) sb.append('\n'); pending.setLength(0) }
        i++; continue
      }
      if (b in 'A'.code..'Z'.code || b in 'a'.code..'z'.code || b == '*'.code) {
        val ts = i
        while (i < streamBytes.size && ((streamBytes[i].toInt() and 0xFF).let { it in 'A'.code..'Z'.code || it in 'a'.code..'z'.code || it == '*'.code })) i++
        when (String(streamBytes, ts, i - ts, StandardCharsets.US_ASCII)) {
          "Tj", "TJ" -> if (pending.isNotEmpty()) { appendCapped(sb, pending, maxChars); pending.setLength(0) }
          "Td", "TD", "T*", "ET" -> { pending.setLength(0); if (sb.isNotEmpty() && sb.length < maxChars && sb[sb.length - 1] != '\n') sb.append('\n') }
          "Tm" -> { pending.setLength(0); if (sb.isNotEmpty() && sb.length < maxChars && sb[sb.length - 1] != ' ' && sb[sb.length - 1] != '\n') sb.append(' ') }
        }
        continue
      }
      i++
    }
  }

  private fun appendCapped(dest: StringBuilder, src: StringBuilder, maxChars: Int) {
    val remaining = maxChars - dest.length
    if (remaining <= 0 || src.isEmpty()) return
    if (src.length <= remaining) dest.append(src) else dest.append(src.substring(0, remaining))
  }

  private fun readLiteralString(data: ByteArray, startIdx: Int): Pair<String, Int> {
    var idx = startIdx + 1
    val sb = StringBuilder(64)
    var depth = 1
    while (idx < data.size && depth > 0) {
      val b = data[idx++].toInt() and 0xFF
      if (b == '\\'.code && idx < data.size) {
        when (val esc = data[idx++].toInt() and 0xFF) {
          'n'.code -> sb.append('\n'); 'r'.code -> sb.append('\r'); 't'.code -> sb.append('\t')
          'b'.code -> sb.append('\b'); 'f'.code -> sb.append('\u000C')
          '('.code, ')'.code, '\\'.code -> sb.append(esc.toChar())
          '\r'.code -> if (idx < data.size && (data[idx].toInt() and 0xFF) == '\n'.code) idx++
          in '0'.code..'7'.code -> {
            var oct = esc - '0'.code
            repeat(2) {
              if (idx < data.size && (data[idx].toInt() and 0xFF) in '0'.code..'7'.code) {
                oct = (oct shl 3) + ((data[idx++].toInt() and 0xFF) - '0'.code)
              }
            }
            sb.append(oct.toChar())
          }
          else -> if (esc != '\n'.code) sb.append(esc.toChar())
        }
      } else if (b == '('.code) { depth++; sb.append('(') }
      else if (b == ')'.code) { depth--; if (depth > 0) sb.append(')') }
      else sb.append(b.toChar())
    }
    return sb.toString() to idx
  }

  private fun readHexString(data: ByteArray, startIdx: Int): Pair<String, Int> {
    var idx = startIdx + 1
    val hex = StringBuilder(64)
    while (idx < data.size) {
      val c = (data[idx].toInt() and 0xFF).toChar()
      if (c == '>') break
      if (c in '0'..'9' || c in 'A'..'F' || c in 'a'..'f') hex.append(c)
      idx++
    }
    if (idx < data.size && (data[idx].toInt() and 0xFF) == '>'.code) idx++
    if (hex.isEmpty()) return "" to idx
    if ((hex.length and 1) == 1) hex.append('0')
    val raw = ByteArray(hex.length / 2) { hex.substring(it * 2, it * 2 + 2).toInt(16).toByte() }
    val decoded = if (raw.size >= 2 && (raw[0].toInt() and 0xFF) == 0xFE && (raw[1].toInt() and 0xFF) == 0xFF) {
      String(raw, 2, raw.size - 2, StandardCharsets.UTF_16BE)
    } else String(raw, StandardCharsets.ISO_8859_1)
    return decoded to idx
  }

  private fun indexOfToken(haystack: ByteArray, needle: ByteArray, start: Int): Int {
    for (i in start..(haystack.size - needle.size)) if (matchAt(haystack, needle, i)) return i
    return -1
  }

  private fun lastIndexOfToken(haystack: ByteArray, needle: ByteArray, minStart: Int, endExclusive: Int): Int {
    for (i in (endExclusive - needle.size) downTo minStart) if (matchAt(haystack, needle, i)) return i
    return -1
  }

  private fun matchAt(haystack: ByteArray, needle: ByteArray, idx: Int): Boolean {
    for (j in needle.indices) if (haystack[idx + j] != needle[j]) return false
    return true
  }

  private fun normalizeWhitespace(raw: String): String {
    if (raw.isBlank()) return ""
    val sb = StringBuilder(raw.length)
    var lastNl = true; var lastSp = false
    for (c in raw) {
      if (c == '\r') continue
      if (c == '\n') { if (!lastNl) { sb.append('\n'); lastNl = true; lastSp = false } }
      else if (c.isWhitespace()) { if (!lastNl && !lastSp) { sb.append(' '); lastSp = true } }
      else if (!c.isISOControl()) { sb.append(c); lastNl = false; lastSp = false }
    }
    return sb.toString().trim()
  }

  /**
   * Round 3 (#10 / U11) bounded embedded PDF diagram / math image extractor matching Desktop C#
   * 1:1 (<= 8 images, <= 4 MB raw stream, <= 4096x4096 px / 16 MP, <= 16 MB cumulative budget).
   */
  fun extractEmbeddedDiagramImages(pdfBytes: ByteArray): Result<List<ExtractedPdfDiagramImage>> {
    if (pdfBytes.size < 8 || pdfBytes.size > MAX_PDF_BYTES) {
      return Result.failure(IllegalArgumentException("PDF payload empty or exceeds 16 MB."))
    }
    if (!hasPdfHeader(pdfBytes)) {
      return Result.failure(IllegalArgumentException("Invalid PDF header (expected %PDF-)."))
    }

    val images = ArrayList<ExtractedPdfDiagramImage>()
    var pos = 0
    var streamCount = 0
    var totalImageBytes = 0L

    while (pos < pdfBytes.size && images.size < StudyVaultCaps.MAX_EXTRACTED_IMAGES_PER_PDF) {
      val streamIdx = indexOfToken(pdfBytes, STREAM_TOKEN, pos)
      if (streamIdx < 0) break
      val payloadStart = findStreamPayloadStart(pdfBytes, streamIdx)
      if (payloadStart < 0) { pos = streamIdx + STREAM_TOKEN.size; continue }
      val endIdx = indexOfToken(pdfBytes, END_STREAM_TOKEN, payloadStart)
      if (endIdx < 0) break

      streamCount++
      if (streamCount > MAX_STREAM_COUNT) {
        return Result.failure(IllegalArgumentException("PDF exceeded maximum stream count limit ($MAX_STREAM_COUNT)."))
      }

      var payloadEnd = endIdx
      if (payloadEnd > payloadStart && pdfBytes[payloadEnd - 1] == '\n'.code.toByte()) payloadEnd--
      if (payloadEnd > payloadStart && pdfBytes[payloadEnd - 1] == '\r'.code.toByte()) payloadEnd--

      val searchFrom = maxOf(pos, streamIdx - 2048)
      val lastEndObj = lastIndexOfToken(pdfBytes, END_OBJ_TOKEN, searchFrom, streamIdx)
      val dictStart = if (lastEndObj >= 0) lastEndObj + END_OBJ_TOKEN.size else searchFrom
      val dictHeader = String(pdfBytes, dictStart, streamIdx - dictStart, StandardCharsets.US_ASCII)

      val isImage = dictHeader.contains("/Subtype /Image", ignoreCase = true) ||
        dictHeader.contains("/Subtype/Image", ignoreCase = true)

      if (isImage && payloadEnd > payloadStart) {
        val rawLen = payloadEnd - payloadStart
        if (rawLen > StudyVaultCaps.MAX_IMAGE_STREAM_BYTES) {
          return Result.failure(IllegalArgumentException("Embedded PDF image stream exceeds 4 MB safety budget."))
        }
        val dictW = parseDictInt(PDF_INT_WIDTH_REGEX, dictHeader)
        val dictH = parseDictInt(PDF_INT_HEIGHT_REGEX, dictHeader)
        if ((dictW > 0 && dictW > StudyVaultCaps.MAX_IMAGE_DIMENSION_PX) ||
          (dictH > 0 && dictH > StudyVaultCaps.MAX_IMAGE_DIMENSION_PX) ||
          (dictW > 0 && dictH > 0 && dictW.toLong() * dictH.toLong() > StudyVaultCaps.MAX_IMAGE_PIXELS)
        ) {
          return Result.failure(IllegalArgumentException("Embedded PDF image exceeds 4096x4096 pixel-bomb safety cap."))
        }

        if (dictHeader.contains("/DCTDecode", ignoreCase = true)) {
          if (totalImageBytes + rawLen > StudyVaultCaps.MAX_TOTAL_IMAGE_BYTES_PER_PDF) {
            return Result.failure(IllegalArgumentException("Embedded PDF images exceeded 16 MB cumulative budget."))
          }
          val jpegBytes = pdfBytes.copyOfRange(payloadStart, payloadEnd)
          val dims = tryReadJpegDimensions(jpegBytes)
          if (dims == null) {
            pos = endIdx + END_STREAM_TOKEN.size
            continue
          }
          val (jw, jh) = dims
          if (jw <= 0 || jh <= 0 ||
            jw > StudyVaultCaps.MAX_IMAGE_DIMENSION_PX ||
            jh > StudyVaultCaps.MAX_IMAGE_DIMENSION_PX ||
            jw.toLong() * jh.toLong() > StudyVaultCaps.MAX_IMAGE_PIXELS
          ) {
            return Result.failure(IllegalArgumentException("Embedded JPEG diagram exceeds 4096x4096 pixel-bomb safety cap."))
          }
          totalImageBytes += jpegBytes.size
          images.add(
            ExtractedPdfDiagramImage(
              imageIndex = images.size,
              width = jw,
              height = jh,
              mimeType = "image/jpeg",
              filterKind = "DCTDecode",
              imageBytes = jpegBytes
            )
          )
        } else if (dictHeader.contains("/FlateDecode", ignoreCase = true) && dictW > 0 && dictH > 0) {
          val bpc = parseDictInt(PDF_INT_BPC_REGEX, dictHeader)
          val hasUnsupportedColorOrPredictor =
            dictHeader.contains("/DeviceCMYK", ignoreCase = true) ||
            dictHeader.contains("/Indexed", ignoreCase = true) ||
            dictHeader.contains("/ICCBased", ignoreCase = true) ||
            dictHeader.contains("/Separation", ignoreCase = true) ||
            dictHeader.contains("/Predictor", ignoreCase = true)
          if ((bpc != 0 && bpc != 8) || hasUnsupportedColorOrPredictor) {
            pos = endIdx + END_STREAM_TOKEN.size
            continue
          }
          val isGray = dictHeader.contains("/DeviceGray", ignoreCase = true)
          val isRgb = dictHeader.contains("/DeviceRGB", ignoreCase = true)
          val channels = if (isGray) 1 else if (isRgb) 3 else 0
          if (channels > 0) {
            val expectedBytes = dictW.toLong() * dictH.toLong() * channels
            val remaining = StudyVaultCaps.MAX_TOTAL_IMAGE_BYTES_PER_PDF - totalImageBytes
            if (expectedBytes > StudyVaultCaps.MAX_IMAGE_STREAM_BYTES || expectedBytes > remaining) {
              return Result.failure(IllegalArgumentException("Embedded PDF Flate image exceeds 4 MB/16 MB decompression-bomb budget."))
            }
            val decomp = tryDecompressFlate(pdfBytes, payloadStart, rawLen, minOf(expectedBytes.toInt(), StudyVaultCaps.MAX_IMAGE_STREAM_BYTES))
            if (decomp.isFailure) return Result.failure(decomp.exceptionOrNull()!!)
            val pixels = decomp.getOrThrow()
            if (pixels.size >= expectedBytes) {
              val bmp = if (channels == 1) {
                encodeGrayPixelsToBmp8(pixels, dictW, dictH)
              } else {
                encodeRawPixelsToBmp24(pixels, dictW, dictH, channels)
              }
              if (bmp.isNotEmpty() && totalImageBytes + bmp.size <= StudyVaultCaps.MAX_TOTAL_IMAGE_BYTES_PER_PDF) {
                totalImageBytes += bmp.size
                images.add(
                  ExtractedPdfDiagramImage(
                    imageIndex = images.size,
                    width = dictW,
                    height = dictH,
                    mimeType = "image/bmp",
                    filterKind = "FlateDecode",
                    imageBytes = bmp
                  )
                )
              }
            }
          }
        }
      }
      pos = endIdx + END_STREAM_TOKEN.size
    }
    return Result.success(images)
  }

  private fun parseDictInt(rx: Regex, header: String): Int =
    rx.find(header)?.groupValues?.getOrNull(1)?.toIntOrNull() ?: 0

  internal fun tryReadJpegDimensions(data: ByteArray): Pair<Int, Int>? {
    if (data.size < 4 || (data[0].toInt() and 0xFF) != 0xFF || (data[1].toInt() and 0xFF) != 0xD8) return null
    var i = 2
    while (i + 3 < data.size) {
      if ((data[i].toInt() and 0xFF) != 0xFF) { i++; continue }
      while (i < data.size && (data[i].toInt() and 0xFF) == 0xFF) i++
      if (i >= data.size) break
      val marker = data[i++].toInt() and 0xFF
      if (marker == 0xD9 || marker == 0xDA) break
      if (marker == 0x01 || marker in 0xD0..0xD7) continue
      if (i + 1 >= data.size) break
      val segLen = ((data[i].toInt() and 0xFF) shl 8) or (data[i + 1].toInt() and 0xFF)
      if (segLen < 2 || i + segLen > data.size) break
      val isSof = marker in 0xC0..0xC3 || marker in 0xC5..0xC7 || marker in 0xC9..0xCB || marker in 0xCD..0xCF
      if (isSof && segLen >= 7) {
        val h = ((data[i + 3].toInt() and 0xFF) shl 8) or (data[i + 4].toInt() and 0xFF)
        val w = ((data[i + 5].toInt() and 0xFF) shl 8) or (data[i + 6].toInt() and 0xFF)
        return if (w > 0 && h > 0) w to h else null
      }
      i += segLen
    }
    return null
  }

  private fun encodeGrayPixelsToBmp8(pixels: ByteArray, width: Int, height: Int): ByteArray {
    if (width <= 0 || height <= 0) return ByteArray(0)
    val rowStride = (width + 3) and 3.inv()
    val pixelDataLen = rowStride.toLong() * height.toLong()
    if (pixelDataLen > StudyVaultCaps.MAX_IMAGE_STREAM_BYTES) return ByteArray(0)
    val headerAndPalette = 54 + 1024
    val fileSize = headerAndPalette + pixelDataLen.toInt()
    val bmp = ByteArray(fileSize)
    bmp[0] = 'B'.code.toByte(); bmp[1] = 'M'.code.toByte()
    writeLeInt(bmp, 2, fileSize)
    writeLeInt(bmp, 10, headerAndPalette)
    writeLeInt(bmp, 14, 40)
    writeLeInt(bmp, 18, width)
    writeLeInt(bmp, 22, height)
    bmp[26] = 1
    bmp[28] = 8
    writeLeInt(bmp, 34, pixelDataLen.toInt())
    writeLeInt(bmp, 46, 256)
    for (c in 0 until 256) {
      val p = 54 + c * 4
      bmp[p] = c.toByte(); bmp[p + 1] = c.toByte(); bmp[p + 2] = c.toByte(); bmp[p + 3] = 0
    }
    for (y in 0 until height) {
      System.arraycopy(pixels, (height - 1 - y) * width, bmp, headerAndPalette + y * rowStride, width)
    }
    return bmp
  }

  private fun encodeRawPixelsToBmp24(pixels: ByteArray, width: Int, height: Int, channels: Int): ByteArray {
    if (width <= 0 || height <= 0 || (channels != 1 && channels != 3)) return ByteArray(0)
    val rowStride = ((width * 3) + 3) and 3.inv()
    val pixelDataLen = rowStride.toLong() * height.toLong()
    if (pixelDataLen > StudyVaultCaps.MAX_IMAGE_STREAM_BYTES) return ByteArray(0)
    val fileSize = 54 + pixelDataLen.toInt()
    val bmp = ByteArray(fileSize)
    bmp[0] = 'B'.code.toByte(); bmp[1] = 'M'.code.toByte()
    writeLeInt(bmp, 2, fileSize)
    writeLeInt(bmp, 10, 54)
    writeLeInt(bmp, 14, 40)
    writeLeInt(bmp, 18, width)
    writeLeInt(bmp, 22, height)
    bmp[26] = 1
    bmp[28] = 24
    writeLeInt(bmp, 34, pixelDataLen.toInt())
    for (y in 0 until height) {
      val srcRow = (height - 1 - y) * width * channels
      val dstRow = 54 + y * rowStride
      for (x in 0 until width) {
        val si = srcRow + x * channels
        val di = dstRow + x * 3
        if (channels == 3) {
          bmp[di] = pixels[si + 2]
          bmp[di + 1] = pixels[si + 1]
          bmp[di + 2] = pixels[si]
        } else {
          val g = pixels[si]
          bmp[di] = g; bmp[di + 1] = g; bmp[di + 2] = g
        }
      }
    }
    return bmp
  }

  private fun writeLeInt(dst: ByteArray, offset: Int, value: Int) {
    dst[offset] = (value and 0xFF).toByte()
    dst[offset + 1] = ((value ushr 8) and 0xFF).toByte()
    dst[offset + 2] = ((value ushr 16) and 0xFF).toByte()
    dst[offset + 3] = ((value ushr 24) and 0xFF).toByte()
  }
}

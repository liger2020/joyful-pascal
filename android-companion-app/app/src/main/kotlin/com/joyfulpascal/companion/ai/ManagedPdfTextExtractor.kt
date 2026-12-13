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

  private val STREAM_TOKEN = "stream".toByteArray(StandardCharsets.US_ASCII)
  private val END_STREAM_TOKEN = "endstream".toByteArray(StandardCharsets.US_ASCII)
  private val END_OBJ_TOKEN = "endobj".toByteArray(StandardCharsets.US_ASCII)
  private val SKIP_DICT_TOKENS = listOf(
    "/Subtype /Image", "/Subtype/Image", "/DCTDecode",
    "/ASCII85Decode", "/ASCIIHexDecode", "/LZWDecode", "/JPXDecode"
  )

  fun tryExtractText(pdfBytes: ByteArray): Result<String> {
    if (pdfBytes.size < 8 || pdfBytes.size > MAX_PDF_BYTES) {
      return Result.failure(IllegalArgumentException("PDF payload empty or exceeds 16 MB."))
    }
    if (!hasPdfHeader(pdfBytes)) {
      return Result.failure(IllegalArgumentException("Invalid PDF header (expected %PDF-)."))
    }

    val output = StringBuilder(4096)
    var pos = 0
    while (pos < pdfBytes.size) {
      val streamIdx = indexOfToken(pdfBytes, STREAM_TOKEN, pos)
      if (streamIdx < 0) break
      val payloadStart = findStreamPayloadStart(pdfBytes, streamIdx)
      if (payloadStart < 0) { pos = streamIdx + STREAM_TOKEN.size; continue }
      val endIdx = indexOfToken(pdfBytes, END_STREAM_TOKEN, payloadStart)
      if (endIdx < 0) break

      var payloadEnd = endIdx
      if (payloadEnd > payloadStart && pdfBytes[payloadEnd - 1] == '\n'.code.toByte()) payloadEnd--
      if (payloadEnd > payloadStart && pdfBytes[payloadEnd - 1] == '\r'.code.toByte()) payloadEnd--

      val searchFrom = maxOf(pos, streamIdx - 2048)
      val lastEndObj = lastIndexOfToken(pdfBytes, END_OBJ_TOKEN, searchFrom, streamIdx)
      val dictStart = if (lastEndObj >= 0) lastEndObj + END_OBJ_TOKEN.size else searchFrom
      val dictHeader = String(pdfBytes, dictStart, streamIdx - dictStart, StandardCharsets.US_ASCII)
      val skipStream = SKIP_DICT_TOKENS.any { dictHeader.contains(it, ignoreCase = true) }

      if (!skipStream && payloadEnd > payloadStart) {
        val len = payloadEnd - payloadStart
        val contentBytes = if (dictHeader.contains("/FlateDecode", ignoreCase = true)) {
          val decomp = tryDecompressFlate(pdfBytes, payloadStart, len)
          if (decomp.isFailure) return Result.failure(decomp.exceptionOrNull()!!)
          decomp.getOrThrow()
        } else {
          if (len > MAX_DECOMPRESSED_STREAM_BYTES) {
            return Result.failure(IllegalArgumentException("PDF stream exceeds 8 MB safety cap."))
          }
          pdfBytes.copyOfRange(payloadStart, payloadEnd)
        }
        if (contentBytes.isNotEmpty()) extractTextOperators(contentBytes, output)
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

  private fun tryDecompressFlate(src: ByteArray, offset: Int, length: Int): Result<ByteArray> {
    if (length <= 0) return Result.success(ByteArray(0))
    val hasZlibHeader = hasRfc1950ZlibHeader(src, offset, length)
    val primary = inflateWithNowrap(src, offset, length, nowrap = !hasZlibHeader)
    if (primary.isSuccess) return primary
    if (primary.exceptionOrNull() is DataFormatException) {
      val fallback = inflateWithNowrap(src, offset, length, nowrap = hasZlibHeader)
      if (fallback.isSuccess) return fallback
    }
    return primary
  }

  private fun inflateWithNowrap(src: ByteArray, offset: Int, length: Int, nowrap: Boolean): Result<ByteArray> {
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
          if (total > MAX_DECOMPRESSED_STREAM_BYTES) {
            return Result.failure(IllegalArgumentException("PDF FlateDecode stream exceeded 8 MB decompression-bomb limit."))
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

  private fun extractTextOperators(streamBytes: ByteArray, sb: StringBuilder) {
    val pending = StringBuilder(128)
    var inArray = false
    var i = 0
    while (i < streamBytes.size) {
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
        if (pending.isNotEmpty()) { sb.append(pending).append('\n'); pending.setLength(0) }
        i++; continue
      }
      if (b in 'A'.code..'Z'.code || b in 'a'.code..'z'.code || b == '*'.code) {
        val ts = i
        while (i < streamBytes.size && ((streamBytes[i].toInt() and 0xFF).let { it in 'A'.code..'Z'.code || it in 'a'.code..'z'.code || it == '*'.code })) i++
        when (String(streamBytes, ts, i - ts, StandardCharsets.US_ASCII)) {
          "Tj", "TJ" -> if (pending.isNotEmpty()) { sb.append(pending); pending.setLength(0) }
          "Td", "TD", "T*", "ET" -> { pending.setLength(0); if (sb.isNotEmpty() && sb[sb.length - 1] != '\n') sb.append('\n') }
          "Tm" -> { pending.setLength(0); if (sb.isNotEmpty() && sb[sb.length - 1] != ' ' && sb[sb.length - 1] != '\n') sb.append(' ') }
        }
        continue
      }
      i++
    }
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
}

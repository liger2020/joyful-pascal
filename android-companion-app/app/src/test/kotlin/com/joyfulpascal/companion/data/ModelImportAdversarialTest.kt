package com.joyfulpascal.companion.data

import java.io.ByteArrayInputStream
import java.io.File
import java.io.InputStream
import java.nio.ByteBuffer
import java.nio.ByteOrder
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * Adversarial empirical tests for 3D Custom Model Import Validation.
 *
 * Verifies:
 * 1. Strict validation of binary glTF magic bytes (0x46546C67 / "glTF" little-endian).
 * 2. Strict rejection of non-glTF files (ZIP, APK, PNG, PDF, plain text, truncated files).
 * 3. Strict 100MB maximum size limit (100MB boundary, 100MB + 1 byte rejection).
 * 4. Verification that shiba_miyuki.vrm conforms to glTF magic and size specifications.
 */
class ModelImportAdversarialTest {

  companion object {
    private const val GLTF_MAGIC_LE = 0x46546C67 // "glTF" in ASCII, little-endian uint32
    private const val GLB_VERSION = 2
    private const val GLB_CHUNK_JSON = 0x4E4F534A
    private const val GLB_CHUNK_BIN = 0x004E4942
    private const val MAX_MODEL_SIZE_BYTES = DataRepository.MAX_MODEL_BYTES // 100MB maximum
    private val GLTF_MAGIC_BYTES = byteArrayOf('g'.code.toByte(), 'l'.code.toByte(), 'T'.code.toByte(), 'F'.code.toByte())

    private fun buildValidGlbPrefix(totalLength: Long, includeBinChunk: Boolean): ByteArray {
      val jsonRaw = """{"asset":{"version":"2.0"}}""".toByteArray(Charsets.UTF_8)
      val jsonPad = (4 - (jsonRaw.size % 4)) % 4
      val jsonChunkLen = jsonRaw.size + jsonPad
      val prefixSize = 12 + 8 + jsonChunkLen + if (includeBinChunk) 8 else 0
      val buf = ByteBuffer.allocate(prefixSize).order(ByteOrder.LITTLE_ENDIAN)
      buf.putInt(GLTF_MAGIC_LE)
      buf.putInt(GLB_VERSION)
      buf.putInt(totalLength.toInt())
      buf.putInt(jsonChunkLen)
      buf.putInt(GLB_CHUNK_JSON)
      buf.put(jsonRaw)
      repeat(jsonPad) { buf.put(0x20.toByte()) }
      if (includeBinChunk) {
        val binLen = (totalLength - prefixSize).toInt()
        buf.putInt(binLen)
        buf.putInt(GLB_CHUNK_BIN)
      }
      return buf.array()
    }
  }

  @Test
  fun testGltfMagicBytesConstantMatchesLittleEndianGltf() {
    val bb = ByteBuffer.wrap(GLTF_MAGIC_BYTES).order(ByteOrder.LITTLE_ENDIAN)
    val parsedMagic = bb.int
    assertEquals(
      "Binary 'glTF' in little-endian must match GLTF_MAGIC_LE (0x46546C67)",
      GLTF_MAGIC_LE,
      parsedMagic
    )
  }

  @Test
  fun testEmptyAndTruncatedFilesRejected() {
    // 0 bytes
    val empty = ByteArrayInputStream(ByteArray(0))
    val (emptyOk, _) = DataRepository.validateModelStream(empty)
    assertFalse("0-byte file must be rejected", emptyOk)

    // 1 byte
    val oneByte = ByteArrayInputStream(byteArrayOf('g'.code.toByte()))
    val (oneByteOk, _) = DataRepository.validateModelStream(oneByte)
    assertFalse("1-byte file must be rejected", oneByteOk)

    // 3 bytes
    val threeBytes = ByteArrayInputStream(byteArrayOf('g'.code.toByte(), 'l'.code.toByte(), 'T'.code.toByte()))
    val (threeBytesOk, _) = DataRepository.validateModelStream(threeBytes)
    assertFalse("3-byte file must be rejected", threeBytesOk)
  }

  @Test
  fun testNonGltfSignaturesRejected() {
    val testCases = mapOf(
      "ZIP/APK signature (PK..)" to byteArrayOf(0x50, 0x4B, 0x03, 0x04),
      "PNG signature" to byteArrayOf(0x89.toByte(), 0x50, 0x4E, 0x47),
      "PDF signature (%PDF)" to byteArrayOf(0x25, 0x50, 0x44, 0x46),
      "Plain text (JSON {..})" to "{\"asset\":{\"version\":\"2.0\"}}".toByteArray(Charsets.UTF_8),
      "Big-endian glTF uint32" to byteArrayOf(0x46, 0x54, 0x6C, 0x67)
    )

    for ((desc, bytes) in testCases) {
      val (accepted, _) = DataRepository.validateModelStream(ByteArrayInputStream(bytes))
      assertFalse("Non-glTF payload '$desc' must be rejected", accepted)
    }
  }

  @Test
  fun testValidGltfHeaderAccepted() {
    // Minimal structurally valid GLB 2.0 (12B header + 8B JSON chunk header + 28B JSON)
    val minimalBytes = buildValidGlbPrefix(totalLength = 48L, includeBinChunk = false)
    val (accepted, size) = DataRepository.validateModelStream(ByteArrayInputStream(minimalBytes))
    assertTrue("Minimal valid GLB 2.0 must be accepted", accepted)
    assertEquals(minimalBytes.size.toLong(), size)

    // Valid GLB 2.0 with 1024-byte BIN chunk
    val binLen = 1024
    val totalWithBin = 48L + 8L + binLen
    val withPayload = buildValidGlbPrefix(totalLength = totalWithBin, includeBinChunk = true) + ByteArray(binLen)
    val (acceptedPayload, payloadSize) = DataRepository.validateModelStream(ByteArrayInputStream(withPayload))
    assertTrue("Valid GLB 2.0 with BIN payload must be accepted", acceptedPayload)
    assertEquals(totalWithBin, payloadSize)
  }

  @Test
  fun testExact100MbBoundaryAccepted() {
    // Synthetic valid GLB 2.0 stream that yields exactly 100MB (104,857,600 bytes)
    val prefix = buildValidGlbPrefix(totalLength = MAX_MODEL_SIZE_BYTES, includeBinChunk = true)
    val stream = object : InputStream() {
      private var position = 0L
      private val totalLength = MAX_MODEL_SIZE_BYTES

      override fun read(): Int {
        if (position >= totalLength) return -1
        val b = if (position < prefix.size) {
          prefix[position.toInt()].toInt() and 0xFF
        } else {
          0
        }
        position++
        return b
      }

      override fun read(b: ByteArray, off: Int, len: Int): Int {
        if (position >= totalLength) return -1
        val available = (totalLength - position).coerceAtMost(len.toLong()).toInt()
        var written = 0
        while (written < available && position < prefix.size) {
          b[off + written] = prefix[position.toInt()]
          position++
          written++
        }
        if (written < available) {
          val remaining = available - written
          b.fill(0, off + written, off + written + remaining)
          position += remaining
          written += remaining
        }
        return written
      }
    }

    val (accepted, total) = DataRepository.validateModelStream(stream)
    assertTrue("Exact 100MB file (104,857,600 bytes) must be accepted", accepted)
    assertEquals(MAX_MODEL_SIZE_BYTES, total)
  }

  @Test
  fun testOversized100MbPlusOneByteRejected() {
    // Synthetic stream that declares valid 100MB GLB header but streams 100MB + 1 byte (104,857,601 bytes)
    val prefix = buildValidGlbPrefix(totalLength = MAX_MODEL_SIZE_BYTES, includeBinChunk = true)
    val stream = object : InputStream() {
      private var position = 0L
      private val totalLength = MAX_MODEL_SIZE_BYTES + 1L

      override fun read(): Int {
        if (position >= totalLength) return -1
        val b = if (position < prefix.size) {
          prefix[position.toInt()].toInt() and 0xFF
        } else {
          0
        }
        position++
        return b
      }

      override fun read(b: ByteArray, off: Int, len: Int): Int {
        if (position >= totalLength) return -1
        val available = (totalLength - position).coerceAtMost(len.toLong()).toInt()
        var written = 0
        while (written < available && position < prefix.size) {
          b[off + written] = prefix[position.toInt()]
          position++
          written++
        }
        if (written < available) {
          val remaining = available - written
          b.fill(0, off + written, off + written + remaining)
          position += remaining
          written += remaining
        }
        return written
      }
    }

    val (accepted, total) = DataRepository.validateModelStream(stream)
    assertFalse("File exceeding 100MB by 1 byte must be rejected", accepted)
    assertTrue("Total bytes read before abort must exceed limit", total > MAX_MODEL_SIZE_BYTES)
  }

  @Test
  fun testBundledShibaMiyukiVrmConformsToSpecification() {
    val modelFile = File("src/main/assets/models/shiba_miyuki.vrm")
    assertTrue("shiba_miyuki.vrm asset file must exist", modelFile.exists())
    assertTrue("shiba_miyuki.vrm must be under 100MB limit", modelFile.length() <= MAX_MODEL_SIZE_BYTES)

    val (accepted, size) = modelFile.inputStream().use { DataRepository.validateModelStream(it) }
    assertTrue("shiba_miyuki.vrm must have valid glTF magic and be accepted", accepted)
    assertEquals("Validated size must match file size", modelFile.length(), size)
  }
}

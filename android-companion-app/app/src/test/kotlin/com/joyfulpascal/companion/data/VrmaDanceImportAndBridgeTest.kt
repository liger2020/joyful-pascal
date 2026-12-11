package com.joyfulpascal.companion.data

import com.joyfulpascal.companion.ui.components.MiyukiBridgeScriptBuilder
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.io.File
import java.nio.ByteBuffer
import java.nio.ByteOrder
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Test

class VrmaDanceImportAndBridgeTest {

  private fun buildSyntheticGlb(jsonText: String, trailingBinBytes: Int = 0): ByteArray {
    val rawJson = jsonText.toByteArray(Charsets.UTF_8)
    val padLen = (4 - (rawJson.size % 4)) % 4
    val jsonPadded = rawJson + ByteArray(padLen) { ' '.code.toByte() }
    val binChunk = if (trailingBinBytes > 0) ByteArray(trailingBinBytes) else ByteArray(0)
    val totalLen = 12 + 8 + jsonPadded.size + (if (binChunk.isNotEmpty()) 8 + binChunk.size else 0)

    val out = ByteBuffer.allocate(totalLen).order(ByteOrder.LITTLE_ENDIAN)
    out.putInt(VrmaDanceValidator.GLTF_MAGIC_LE)
    out.putInt(2)
    out.putInt(totalLen)
    out.putInt(jsonPadded.size)
    out.putInt(VrmaDanceValidator.JSON_CHUNK_TYPE_LE)
    out.put(jsonPadded)
    if (binChunk.isNotEmpty()) {
      out.putInt(binChunk.size)
      out.putInt(0x004E4942)
      out.put(binChunk)
    }
    return out.array()
  }

  @Test
  fun validateVrmaStream_acceptsValidVrmaAndRejectsInvalidPayloads() {
    val validJson = """{"asset":{"version":"2.0"},"extensions":{"VRMC_vrm_animation":{"specVersion":"1.0","humanoid":{"humanBones":{"hips":{"node":0}}}}}}"""
    val validBytes = buildSyntheticGlb(validJson, trailingBinBytes = 16)
    val outValid = ByteArrayOutputStream()
    val okRes = VrmaDanceValidator.validateVrmaStream(ByteArrayInputStream(validBytes), outValid)
    assertTrue("Expected valid VRMA GLB to pass: ${okRes.errorMessage}", okRes.isValid)
    assertEquals(validBytes.size.toLong(), okRes.totalBytes)
    assertEquals(validBytes.size, outValid.size())

    val plainGlb = buildSyntheticGlb("""{"asset":{"version":"2.0"}}""")
    val missingExtRes = VrmaDanceValidator.validateVrmaStream(
      ByteArrayInputStream(plainGlb),
      ByteArrayOutputStream()
    )
    assertFalse("GLB lacking VRMC_vrm_animation must fail", missingExtRes.isValid)
    assertTrue(missingExtRes.errorMessage.contains("VRMC_vrm_animation"))

    val nonGlb = "NOT_A_GLB_FILE_0123456789".toByteArray()
    val nonGlbRes = VrmaDanceValidator.validateVrmaStream(
      ByteArrayInputStream(nonGlb),
      ByteArrayOutputStream()
    )
    assertFalse(nonGlbRes.isValid)

    val oversizedRes = VrmaDanceValidator.validateVrmaStream(
      ByteArrayInputStream(validBytes),
      ByteArrayOutputStream(),
      maxBytes = (validBytes.size - 4).toLong()
    )
    assertFalse("Stream exceeding maxBytes must fail", oversizedRes.isValid)
  }

  @Test
  fun bridgeScriptBuilder_enforcesCustomDanceUrlAllowlistAndEscaping() {
    val safeUrl = "https://appassets.androidplatform.net/custom-dances/idol_spin.vrma"
    val script = MiyukiBridgeScriptBuilder.buildLoadVrmaDance(
      url = safeUrl,
      name = "Idol 'Spin'\n\";alert(1);//",
      loop = true
    )
    assertTrue(script.contains("window.CompanionBridge.loadVrmaDance("))
    assertTrue(script.contains(safeUrl))
    assertFalse("Raw newline must be escaped", script.contains("\n"))

    val rejectedUrls = listOf(
      "",
      "https://evil.com/dance.vrma",
      "javascript:alert(1)",
      "https://appassets.androidplatform.net/assets/models/shiba_miyuki.vrm",
      "https://appassets.androidplatform.net/custom-dances/../models/evil.vrma",
      "https://appassets.androidplatform.net/custom-dances/dance.glb",
      "https://appassets.androidplatform.net/custom-dances/dance.vrma?x=1"
    )
    for (bad in rejectedUrls) {
      assertThrows(IllegalArgumentException::class.java) {
        MiyukiBridgeScriptBuilder.buildLoadVrmaDance(bad, "bad")
      }
    }

    assertEquals(
      "window.CompanionBridge && window.CompanionBridge.stopVrmaDance();",
      MiyukiBridgeScriptBuilder.buildStopVrmaDance()
    )
    assertTrue(MiyukiBridgeScriptBuilder.buildSetVrmaDanceSpeed(0.05f).contains("0.25"))
    assertTrue(MiyukiBridgeScriptBuilder.buildSetVrmaDanceSpeed(4.5f).contains("2.0"))
    assertTrue(MiyukiBridgeScriptBuilder.buildSetVrmaDanceSpeed(Float.NaN).contains("1.0"))
  }

  @Test
  fun indexHtml_containsSelfContainedVrmaPlayerWithoutCdnImports() {
    val candidates = listOf(
      File("app/src/main/assets/viewer/index.html"),
      File("src/main/assets/viewer/index.html"),
      File("android-companion-app/app/src/main/assets/viewer/index.html")
    )
    val indexHtml = candidates.firstOrNull { it.isFile }
      ?: error("Could not locate index.html from ${File(".").absolutePath}")

    val content = indexHtml.readText()
    assertTrue(content.contains("loadVrmaDance("))
    assertTrue(content.contains("stopVrmaDance("))
    assertTrue(content.contains("setVrmaDanceSpeed("))
    assertTrue(content.contains("VRMC_vrm_animation"))
    assertTrue(content.contains("getNormalizedBoneNode"))
    assertTrue(content.contains("autoUpdateHumanBones"))
    assertTrue(content.contains("sanitizeNodeName"))
    assertTrue(content.contains("EMOTIONS.includes(exprEntry.name)"))
    assertFalse("index.html must not import remote CDN scripts", content.contains("https://cdn."))
  }
}

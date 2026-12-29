package com.joyfulpascal.companion

import com.joyfulpascal.companion.data.CompanionSettings
import com.joyfulpascal.companion.data.LookDevShaderLabProfile
import com.joyfulpascal.companion.ui.components.MiyukiBridgeScriptBuilder
import com.joyfulpascal.companion.ui.components.UnityCommandEnvelopeBuilder
import java.io.File
import java.security.MessageDigest
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class F6LumenMirrorLightAndroidTest {

  private fun locateRepoRoot(): File {
    var cur: File? = File(".").absoluteFile
    while (cur != null) {
      if (File(cur, "tests/golden/f6_lumen_mirror_light_vectors.json").isFile) return cur
      cur = cur.parentFile
    }
    error("Could not locate repo root from ${File(".").absolutePath}")
  }

  @Test
  fun celQuantizerAndExternalTintClamp_matchGoldenVectors() {
    val root = locateRepoRoot()
    val doc = Json.parseToJsonElement(
      File(root, "tests/golden/f6_lumen_mirror_light_vectors.json").readText(Charsets.UTF_8)
    ).jsonObject

    val celSpec = doc["cel_quantizer_3band"]!!.jsonObject
    val softness = celSpec["band_softness"]!!.jsonPrimitive.content.toFloat()
    val tol = celSpec["tolerance"]!!.jsonPrimitive.content.toFloat()
    val cases = celSpec["cases"]!!.jsonArray
    assertEquals(8, cases.size)

    for (elem in cases) {
      val obj = elem.jsonObject
      val name = obj["name"]!!.jsonPrimitive.content
      val rgb = obj["rgb"]!!.jsonArray.map { it.jsonPrimitive.content.toFloat() }.toFloatArray()
      val exp = obj["expected"]!!.jsonArray.map { it.jsonPrimitive.content.toFloat() }
      val got = LookDevShaderLabProfile.quantizeAnimeCelRadiance3Band(rgb, softness)
      for (i in 0 until 3) {
        assertEquals("Cel3 $name[$i]", exp[i], got[i], tol)
      }
    }

    val tintSpec = doc["external_tint_clamp"]!!.jsonObject
    val maxDev = tintSpec["max_deviation"]!!.jsonPrimitive.content.toFloat()
    for (elem in tintSpec["cases"]!!.jsonArray) {
      val obj = elem.jsonObject
      val inp = obj["input"]!!.jsonArray.map { it.jsonPrimitive.content.toFloat() }.toFloatArray()
      val exp = obj["expected"]!!.jsonArray.map { it.jsonPrimitive.content.toFloat() }
      val got = LookDevShaderLabProfile.clampExternalBounceTint(inp, maxDev)
      for (i in 0 until 3) {
        assertEquals(exp[i], got[i], 1e-4f)
      }
    }

    // NaN/Inf safety
    val nanTint = LookDevShaderLabProfile.clampExternalBounceTint(floatArrayOf(Float.NaN, Float.POSITIVE_INFINITY, Float.NEGATIVE_INFINITY))
    assertEquals(1.0f, nanTint[0], 1e-5f)
    assertEquals(1.0f, nanTint[1], 1e-5f)
    assertEquals(1.0f, nanTint[2], 1e-5f)
  }

  @Test
  fun lumenTierResolution_bridgeScripts_andGuardrailLocksRemainIntact() {
    assertEquals("Ultra12Gb", LookDevShaderLabProfile.resolveEffectiveLumenTier("Auto", "nominal"))
    assertEquals("Balanced8Gb", LookDevShaderLabProfile.resolveEffectiveLumenTier("Auto", "moderate"))
    assertEquals("Balanced8Gb", LookDevShaderLabProfile.resolveEffectiveLumenTier("Auto", "moderate_30"))
    assertEquals("Compact6Gb", LookDevShaderLabProfile.resolveEffectiveLumenTier("Auto", "severe"))
    assertEquals("EcoOff", LookDevShaderLabProfile.resolveEffectiveLumenTier("EcoOff", "nominal"))

    val js = MiyukiBridgeScriptBuilder.buildSetLumenMirrorConfig("""{"tier":"Balanced8Gb","enabled":true}""")
    assertTrue(js.contains("window.MiyukiVisualLabBridge"))
    assertFalse(js.contains("window.CompanionBridge"))

    val xssJs = MiyukiBridgeScriptBuilder.buildSetLumenMirrorConfig("""{"tier":"<script>x</script>"}""")
    assertFalse(xssJs.contains("<script>"))

    val env = UnityCommandEnvelopeBuilder.buildSetLumenMirrorConfig("""{"tier":"Compact6Gb","enabled":true}""")
    assertTrue(env.contains("\"cmd\":\"setLumenMirrorConfig\""))

    assertTrue(ViewerTestBundle.MODULE_ORDER.contains("lumenMirrorLight.js"))

    val root = locateRepoRoot()
    val vrmBytes = File(root, "android-companion-app/app/src/main/assets/models/shiba_miyuki.vrm").readBytes()
    val sha = MessageDigest.getInstance("SHA-256").digest(vrmBytes).joinToString("") { "%02X".format(it) }
    assertEquals("2E8F9167B3EE90798D320153CFCF7FF5BE99801754484D160BB50B8273D031FF", sha)

    val vmLines = File(root, "android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/main/MainScreenViewModel.kt")
      .readLines(Charsets.UTF_8).size
    assertTrue("MainScreenViewModel.kt lines=$vmLines must stay < 1350", vmLines < 1350)
    assertEquals(24, CompanionSettings.serializer().descriptor.elementsCount)
  }
}

package com.joyfulpascal.companion.data

import com.joyfulpascal.companion.ViewerTestBundle
import com.joyfulpascal.companion.ui.components.MiyukiBridgeScriptBuilder
import java.io.File
import java.security.MessageDigest
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class DualStylePbrAndBridgeTest {

  private val json = Json {
    ignoreUnknownKeys = true
    encodeDefaults = true
  }

  private val indexHtmlFile = File("src/main/assets/viewer/index.html").let {
    if (it.exists()) it else File("app/src/main/assets/viewer/index.html")
  }

  private val modelsDir = File("src/main/assets/models").let {
    if (it.exists()) it else File("app/src/main/assets/models")
  }

  @Test
  fun companionSettings_avatarRenderStyle_defaultsRoundTripsAndHandlesLegacyJson() {
    val defaultSettings = CompanionSettings()
    assertEquals("Auto", defaultSettings.avatarRenderStyle)

    val pbrSettings = defaultSettings.copy(avatarRenderStyle = "SemiRealisticPBR")
    val encoded = json.encodeToString(pbrSettings)
    assertTrue(encoded.contains("SemiRealisticPBR"))

    val decoded = json.decodeFromString<CompanionSettings>(encoded)
    assertEquals("SemiRealisticPBR", decoded.avatarRenderStyle)

    val legacyJson = """{"outlineEnabled":true,"backgroundTheme":"magic-academy","workPeriod":"Noon"}"""
    val legacyDecoded = json.decodeFromString<CompanionSettings>(legacyJson)
    assertEquals("Auto", legacyDecoded.avatarRenderStyle)
  }

  @Test
  fun bridgeScriptBuilder_buildSetRenderStyle_normalizesAliasesAndRejectsXss() {
    assertEquals(
      """window.CompanionBridge && window.CompanionBridge.setRenderStyle("Auto");""",
      MiyukiBridgeScriptBuilder.buildSetRenderStyle("Auto")
    )
    assertEquals(
      """window.CompanionBridge && window.CompanionBridge.setRenderStyle("AnimeToon");""",
      MiyukiBridgeScriptBuilder.buildSetRenderStyle("anime")
    )
    assertEquals(
      """window.CompanionBridge && window.CompanionBridge.setRenderStyle("AnimeToon");""",
      MiyukiBridgeScriptBuilder.buildSetRenderStyle("Anime Cel")
    )
    assertEquals(
      """window.CompanionBridge && window.CompanionBridge.setRenderStyle("SemiRealisticPBR");""",
      MiyukiBridgeScriptBuilder.buildSetRenderStyle("Semi-Realistic PBR")
    )
    assertEquals(
      """window.CompanionBridge && window.CompanionBridge.setRenderStyle("SemiRealisticPBR");""",
      MiyukiBridgeScriptBuilder.buildSetRenderStyle("pbr")
    )

    val maliciousInputs = listOf(
      "\"; alert(1); //",
      "<script>evil()</script>",
      "SemiRealisticPBR'); window.location='http://evil",
      "\r\n\u0000"
    )
    for (bad in maliciousInputs) {
      val script = MiyukiBridgeScriptBuilder.buildSetRenderStyle(bad)
      assertEquals("""window.CompanionBridge && window.CompanionBridge.setRenderStyle("Auto");""", script)
      assertFalse(script.contains("alert"))
      assertFalse(script.contains("script"))
    }
  }

  @Test
  fun indexHtml_containsPbrPmremAces_preservesNeutralInitBridgeV2AndAssetsModels() {
    assertTrue("Missing index.html at ${indexHtmlFile.absolutePath}", indexHtmlFile.exists())
    val html = ViewerTestBundle.readCombinedViewerText()

    // Dual-Style PBR + PMREM + ACES assertions
    assertTrue(html.contains("setRenderStyle(mode)"))
    assertTrue(html.contains("new THREE.PMREMGenerator(renderer)"))
    assertTrue(html.contains("new THREE.MeshPhysicalMaterial("))
    assertTrue(html.contains("THREE.ACESFilmicToneMapping"))
    assertTrue(html.contains("detectRenderProfile("))
    assertTrue(html.contains("applyRenderStyleProfile("))
    assertTrue(html.contains("srcMat.isOutline"))
    assertTrue(html.contains("face_skin"))

    // Guardrail assertions: NeutralToneMapping & 1.05 preserved + Bridge v2 methods intact
    assertTrue(html.contains("renderer.toneMapping = THREE.NeutralToneMapping"))
    assertTrue(html.contains("renderer.toneMappingExposure = 1.05"))
    val bridgeMethods = listOf(
      "setExpression(", "setGesture(", "setViseme(", "setSpeaking(",
      "setBodyProportions(", "setCameraPreset(", "setEnvironmentPreset(", "setLookAtTarget(",
      "setArPassthrough(", "setOutline(", "setTheme(", "setWorkPeriod(",
      "setWeatherPreset(", "setActivity(", "setLiveliness(", "loadModelUrl(",
      "setMicroExpression(", "loadVrmaDance(", "setRenderStyle("
    )
    for (fn in bridgeMethods) {
      assertTrue("index.html missing Bridge method: $fn", html.contains(fn))
    }

    // Strict 5 files in assets/models/ and locked shiba_miyuki.vrm SHA-256
    assertTrue("Missing models dir", modelsDir.exists())
    val modelFiles = modelsDir.listFiles()?.filter { it.isFile } ?: emptyList()
    assertEquals(5, modelFiles.size)

    val vrmFile = File(modelsDir, "shiba_miyuki.vrm")
    assertTrue(vrmFile.exists())
    val digest = MessageDigest.getInstance("SHA-256").digest(vrmFile.readBytes())
    val hex = digest.joinToString("") { "%02X".format(it) }
    assertEquals("2E8F9167B3EE90798D320153CFCF7FF5BE99801754484D160BB50B8273D031FF", hex)
  }
}

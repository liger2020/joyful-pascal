package com.joyfulpascal.companion.data

import com.joyfulpascal.companion.ViewerTestBundle
import com.joyfulpascal.companion.sync.LanSyncMergeEngine
import com.joyfulpascal.companion.ui.components.MiyukiBridgeScriptBuilder
import java.io.File
import java.security.MessageDigest
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class DualStylePhaseCDParityTest {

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
  fun companionSettings_roomRealismAndBackdropPreset_roundTripAndMergeCleanly() {
    val defaults = CompanionSettings()
    assertEquals("Cozy Study Desk", defaults.backdropPreset)
    assertEquals(0.0f, defaults.roomRealismBlend, 1e-4f)

    val custom = defaults.copy(
      backdropPreset = "Modern Loft",
      roomRealismBlend = 0.75f,
      avatarRenderStyle = "SemiRealisticPBR"
    )
    val encoded = json.encodeToString(custom)
    val decoded = json.decodeFromString<CompanionSettings>(encoded)
    assertEquals("Modern Loft", decoded.backdropPreset)
    assertEquals(0.75f, decoded.roomRealismBlend, 1e-4f)

    // LAN Sync Merge preserves valid backdrop & clamps roomRealismBlend
    val local = CompanionSyncBundle(settings = defaults)
    val remote = CompanionSyncBundle(
      exportedAtMs = 9999999999L,
      settings = custom.copy(backdropPreset = "Cafe Window", roomRealismBlend = 2.5f)
    )
    val (mergedBundle, report) = LanSyncMergeEngine.mergeBundles(local, remote)
    assertTrue(report.adoptedRemoteSettings)
    assertEquals("Cafe Window", mergedBundle.settings.backdropPreset)
    assertEquals(1.0f, mergedBundle.settings.roomRealismBlend, 1e-4f)
  }

  @Test
  fun bridgeScriptBuilder_roomStageAndRealismBlend_normalizeAndRejectInjection() {
    assertEquals(
      """window.CompanionBridge && window.CompanionBridge.setRoomStage("Cozy Study Desk");""",
      MiyukiBridgeScriptBuilder.buildSetRoomStage("Cozy Study Desk")
    )
    assertEquals(
      """window.CompanionBridge && window.CompanionBridge.setRoomStage("Modern Loft");""",
      MiyukiBridgeScriptBuilder.buildSetRoomStage("modern-loft")
    )
    assertEquals(
      """window.CompanionBridge && window.CompanionBridge.setRoomStage("Cafe Window");""",
      MiyukiBridgeScriptBuilder.buildSetRoomStage("cafe_window")
    )

    val hostile = MiyukiBridgeScriptBuilder.buildSetRoomStage("\"; alert(1); //")
    assertEquals(
      """window.CompanionBridge && window.CompanionBridge.setRoomStage("Cozy Study Desk");""",
      hostile
    )
    assertFalse(hostile.contains("alert"))

    assertEquals(
      """window.CompanionBridge && window.CompanionBridge.setRoomRealismBlend(0.75);""",
      MiyukiBridgeScriptBuilder.buildSetRoomRealismBlend(0.75f)
    )
    assertEquals(
      """window.CompanionBridge && window.CompanionBridge.setRoomRealismBlend(0.0);""",
      MiyukiBridgeScriptBuilder.buildSetRoomRealismBlend(Float.NaN)
    )
    assertEquals(
      """window.CompanionBridge && window.CompanionBridge.setRoomRealismBlend(1.0);""",
      MiyukiBridgeScriptBuilder.buildSetRoomRealismBlend(4.2f)
    )
  }

  @Test
  fun indexHtml_containsArkit52RoomsRealismAndPreservesModelsLock() {
    assertTrue("Missing index.html at ${indexHtmlFile.absolutePath}", indexHtmlFile.exists())
    val html = ViewerTestBundle.readCombinedViewerText()

    assertTrue(html.contains("ARKIT52_CANONICAL_NAMES"))
    assertTrue(html.contains("applyArkit52FallbackWeights"))
    assertTrue(html.contains("setRoomRealismBlend("))
    assertTrue(html.contains("setRoomStage("))
    assertTrue(html.contains("modernLoftGroup"))
    assertTrue(html.contains("cafeWindowGroup"))
    assertTrue(html.contains("renderer.toneMapping = THREE.NeutralToneMapping"))
    assertTrue(html.contains("renderer.toneMappingExposure = 1.05"))

    val modelFiles = modelsDir.listFiles()?.filter { it.isFile } ?: emptyList()
    assertEquals(5, modelFiles.size)

    val vrmFile = File(modelsDir, "shiba_miyuki.vrm")
    val digest = MessageDigest.getInstance("SHA-256").digest(vrmFile.readBytes())
    val hex = digest.joinToString("") { "%02X".format(it) }
    assertEquals("2E8F9167B3EE90798D320153CFCF7FF5BE99801754484D160BB50B8273D031FF", hex)
  }
}

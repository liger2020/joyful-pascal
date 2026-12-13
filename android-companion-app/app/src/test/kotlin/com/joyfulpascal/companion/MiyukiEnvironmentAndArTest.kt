package com.joyfulpascal.companion

import com.joyfulpascal.companion.data.CompanionSettings
import com.joyfulpascal.companion.ui.components.ArCameraController
import com.joyfulpascal.companion.ui.components.MiyukiBridgeScriptBuilder
import java.io.File
import java.io.FileInputStream
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.security.MessageDigest
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * Milestone 4 (Track 4) Unit Test Suite:
 * Validates:
 * 1. Feature F14: Author Lightweight 3D Room Backdrop (miyuki_studio_room.glb) glTF 2.0 binary asset.
 * 2. Feature F15: 5 Environment Mood Presets & Encrypted Persistence in CompanionSettings.
 * 3. Feature F16 & F17: AR Camera Pass-Through Mode, Privacy Badge, Lifecycle & Denial Fallback.
 * 4. UI Touch Targets (>= 48dp) and Accessibility (TalkBack semantics) in MainScreen.kt.
 * 5. AndroidManifest CAMERA permissions and non-required feature declaration.
 */
class MiyukiEnvironmentAndArTest {

  private val json = Json {
    ignoreUnknownKeys = true
    encodeDefaults = true
  }

  private val modelsDir = File("src/main/assets/models").let {
    if (it.exists()) it else File("app/src/main/assets/models")
  }

  private val indexHtmlFile = File("src/main/assets/viewer/index.html").let {
    if (it.exists()) it else File("app/src/main/assets/viewer/index.html")
  }

  private val mainScreenFile = File("src/main/kotlin/com/joyfulpascal/companion/ui/main/MainScreen.kt").let {
    if (it.exists()) it else File("app/src/main/kotlin/com/joyfulpascal/companion/ui/main/MainScreen.kt")
  }

  private val manifestFile = File("src/main/AndroidManifest.xml").let {
    if (it.exists()) it else File("app/src/main/AndroidManifest.xml")
  }

  // =========================================================================
  // 1. ENVIRONMENT PRESETS & SETTINGS PERSISTENCE (Feature F15)
  // =========================================================================

  @Test
  fun testEnvironmentPreset_allFivePresetsInScriptBuilder() {
    val expectedPresets = listOf(
      "Studio Dark",
      "Daylight Sun",
      "Sunset Warmth",
      "Midnight Neon",
      "AR Desk Mode"
    )
    for (preset in expectedPresets) {
      assertTrue(
        "ScriptBuilder must validate preset: $preset",
        preset in MiyukiBridgeScriptBuilder.VALID_ENVIRONMENT_PRESETS
      )
      val script = MiyukiBridgeScriptBuilder.buildSetEnvironmentPreset(preset)
      assertTrue(
        "Script must contain setEnvironmentPreset(\"$preset\"): $script",
        script.contains("""setEnvironmentPreset("$preset")""")
      )
    }
  }

  @Test
  fun testEnvironmentPreset_sanitizationAndFallback() {
    // Variations with dashes or underscores
    assertEquals(
      """window.CompanionBridge && window.CompanionBridge.setEnvironmentPreset("AR Desk Mode");""",
      MiyukiBridgeScriptBuilder.buildSetEnvironmentPreset("ar-desk-mode")
    )
    assertEquals(
      """window.CompanionBridge && window.CompanionBridge.setEnvironmentPreset("Midnight Neon");""",
      MiyukiBridgeScriptBuilder.buildSetEnvironmentPreset("midnight_neon")
    )
    // Invalid / adversarial input falls back to default "Studio Dark"
    assertEquals(
      """window.CompanionBridge && window.CompanionBridge.setEnvironmentPreset("Studio Dark");""",
      MiyukiBridgeScriptBuilder.buildSetEnvironmentPreset("NonExistentTheme")
    )
    assertEquals(
      """window.CompanionBridge && window.CompanionBridge.setEnvironmentPreset("Studio Dark");""",
      MiyukiBridgeScriptBuilder.buildSetEnvironmentPreset("""<script>alert(1)</script>""")
    )
  }

  @Test
  fun testCompanionSettings_defaultEnvironmentPresetIsStudioDark() {
    val settings = CompanionSettings()
    assertEquals("Studio Dark", settings.environmentPreset)
  }

  @Test
  fun testCompanionSettings_serializationRoundTripWithEnvironmentPreset() {
    for (preset in MiyukiBridgeScriptBuilder.VALID_ENVIRONMENT_PRESETS) {
      val settings = CompanionSettings(environmentPreset = preset)
      val encoded = json.encodeToString(settings)
      val decoded = json.decodeFromString<CompanionSettings>(encoded)
      assertEquals("Decoded environment preset must match original", preset, decoded.environmentPreset)
    }
  }

  @Test
  fun testCompanionSettings_backwardCompatibilityWithLegacyJson() {
    // Legacy JSON lacking environmentPreset field must deserialize cleanly with "Studio Dark" default
    val legacyJson = """
      {
        "characterName": "Miyuki",
        "backgroundTheme": "magic-academy",
        "temperature": 0.65
      }
    """.trimIndent()
    val decoded = json.decodeFromString<CompanionSettings>(legacyJson)
    assertEquals("Studio Dark", decoded.environmentPreset)
    assertEquals("magic-academy", decoded.backgroundTheme)
    assertEquals("Miyuki", decoded.characterName)
  }

  // =========================================================================
  // 2. AR CAMERA PASS-THROUGH, PERMISSION & LIFECYCLE (Feature F16 & F17)
  // =========================================================================

  @Test
  fun testArPassthroughScript_booleanValues() {
    assertEquals(
      "window.CompanionBridge && window.CompanionBridge.setArPassthrough(true);",
      MiyukiBridgeScriptBuilder.buildSetArPassthrough(true)
    )
    assertEquals(
      "window.CompanionBridge && window.CompanionBridge.setArPassthrough(false);",
      MiyukiBridgeScriptBuilder.buildSetArPassthrough(false)
    )
  }

  @Test
  fun testArCameraController_safeDisposalAndIdempotence() {
    var activeState = false
    var errorReported: String? = null
    val controller = ArCameraController(
      mainHandler = android.os.Handler(android.os.Looper.getMainLooper()),
      onActiveChanged = { activeState = it },
      onError = { errorReported = it }
    )

    // Repeated stopCamera calls must be completely safe and idempotent
    controller.stopCamera()
    controller.stopCamera()
    assertFalse("Camera session must not be active after stop", activeState)
  }

  @Test
  fun testAndroidManifest_cameraPermissionAndFeature() {
    assertTrue("AndroidManifest.xml must exist", manifestFile.exists())
    val content = manifestFile.readText()
    assertTrue(
      "Manifest must declare android.permission.CAMERA",
      content.contains("""android.permission.CAMERA""")
    )
    assertTrue(
      "Manifest must declare android.hardware.camera with required=false",
      content.contains("""android.hardware.camera""") && content.contains("""android:required="false"""")
    )
  }

  // =========================================================================
  // 3. 3D COMPANION ROOM BACKDROP glTF 2.0 VALIDATION (Feature F14)
  // =========================================================================

  @Test
  fun testAssetHygiene_onlyRequiredModelsPresent() {
    assertTrue("models directory must exist", modelsDir.exists())
    val allowedModels = setOf(
      "shiba_miyuki.vrm",
      "shiba_miyuki_v2_mobile.vrm",
      "miyuki_animations.glb",
      "miyuki_mellow_animations.glb",
      "miyuki_studio_room.glb"
    )
    val files = modelsDir.listFiles() ?: emptyArray()
    val actualNames = files.map { it.name }.toSet()

    assertEquals(
      "assets/models must contain strictly the 5 required companion assets (no duplicates)",
      allowedModels,
      actualNames
    )
  }

  @Test
  fun testMobileCharacter2VrmAndMellowAnimationsAndLockedV1Integrity() {
    val lockedVrm = File(modelsDir, "shiba_miyuki.vrm")
    assertTrue("Locked shiba_miyuki.vrm must exist", lockedVrm.exists())
    val digest = MessageDigest.getInstance("SHA-256").digest(lockedVrm.readBytes())
    val shaHex = digest.joinToString("") { "%02X".format(it) }
    assertEquals(
      "Option A VRM lock violated: shiba_miyuki.vrm SHA-256 mismatch",
      "2E8F9167B3EE90798D320153CFCF7FF5BE99801754484D160BB50B8273D031FF",
      shaHex
    )

    val mobileVrm = File(modelsDir, "shiba_miyuki_v2_mobile.vrm")
    assertTrue("shiba_miyuki_v2_mobile.vrm must exist", mobileVrm.exists())
    val mobileBytes = mobileVrm.length()
    assertTrue(
      "shiba_miyuki_v2_mobile.vrm ($mobileBytes bytes) must be < 12 MB (12,582,912 bytes)",
      mobileBytes in 1_000_000L until 12_582_912L
    )
    val vrmHeader = ByteBuffer.wrap(mobileVrm.readBytes().copyOfRange(0, 12)).order(ByteOrder.LITTLE_ENDIAN)
    assertEquals("Mobile VRM magic must be 0x46546C67", 0x46546C67, vrmHeader.int)
    assertEquals("Mobile VRM version must be 2", 2, vrmHeader.int)

    val mellowGlb = File(modelsDir, "miyuki_mellow_animations.glb")
    assertTrue("miyuki_mellow_animations.glb must exist", mellowGlb.exists())
    val mellowBytes = mellowGlb.readBytes()
    val mBuf = ByteBuffer.wrap(mellowBytes).order(ByteOrder.LITTLE_ENDIAN)
    assertEquals(0x46546C67, mBuf.int)
    assertEquals(2, mBuf.int)
    assertEquals(mellowBytes.size, mBuf.int)
    val jLen = mBuf.int
    assertEquals(0x4E4F534A, mBuf.int)
    val jBytes = ByteArray(jLen)
    mBuf.get(jBytes)
    val mellowJson = Json.parseToJsonElement(String(jBytes, Charsets.UTF_8).trim()).jsonObject
    val clipNames = mellowJson["animations"]!!.jsonArray
      .mapNotNull { it.jsonObject["name"]?.jsonPrimitive?.content }
      .toSet()
    val expectedMellowClips = setOf(
      "Seated_Idle_Breathe",
      "Seated_Typing_CAD",
      "Seated_Sip_Tea",
      "Seated_Overhead_Stretch_Yawn",
      "StandUp_Wave_And_Sit",
      "Seated_Chat_Listen",
      "Desk_HeadRest_ASMR_Loop"
    )
    assertEquals("All 7 Mellow animation clips must exist", expectedMellowClips, clipNames)
  }

  @Test
  fun testMiyukiStudioRoomGlb_validBinaryStructureAndSpec() {
    val roomFile = File(modelsDir, "miyuki_studio_room.glb")
    assertTrue("miyuki_studio_room.glb must exist in assets/models/", roomFile.exists())
    val fileSize = roomFile.length()
    assertTrue(
      "miyuki_studio_room.glb size ($fileSize bytes) must be < 500KB (512,000 bytes)",
      fileSize < 500 * 1024
    )
    assertTrue("miyuki_studio_room.glb must be > 10KB (real 3D geometry)", fileSize > 10 * 1024)

    FileInputStream(roomFile).use { fis ->
      val bytes = fis.readBytes()
      val buf = ByteBuffer.wrap(bytes).order(ByteOrder.LITTLE_ENDIAN)

      // 12-byte header
      val magic = buf.int
      val version = buf.int
      val totalLength = buf.int

      assertEquals("Magic must be 0x46546C67 (glTF)", 0x46546C67, magic)
      assertEquals("Version must be 2", 2, version)
      assertEquals("Total length in header must match physical file size", fileSize.toInt(), totalLength)

      // Chunk 0: JSON
      val jsonLen = buf.int
      val jsonType = buf.int
      assertEquals("Chunk 0 type must be 0x4E4F534A (JSON)", 0x4E4F534A, jsonType)

      val jsonBytes = ByteArray(jsonLen)
      buf.get(jsonBytes)
      val jsonStr = String(jsonBytes, Charsets.UTF_8).trim()
      val gltfObj = Json.parseToJsonElement(jsonStr).jsonObject

      assertTrue("glTF JSON must contain meshes", gltfObj.containsKey("meshes"))
      assertTrue("glTF JSON must contain nodes", gltfObj.containsKey("nodes"))
      assertTrue("glTF JSON must contain materials", gltfObj.containsKey("materials"))
      assertTrue("glTF JSON must contain bufferViews", gltfObj.containsKey("bufferViews"))
      assertTrue("glTF JSON must contain accessors", gltfObj.containsKey("accessors"))

      // Chunk 1: BIN
      val binLen = buf.int
      val binType = buf.int
      assertEquals("Chunk 1 type must be 0x004E4942 (BIN)", 0x004E4942, binType)

      val remainingBytes = buf.remaining()
      assertTrue("BIN data must match or exceed declared bin chunk length", remainingBytes >= binLen)
    }
  }

  // =========================================================================
  // 4. VIEWPORT & UI INTEGRATION (Feature F14, F15, F16)
  // =========================================================================

  @Test
  fun testIndexHtml_roomBackdropAndEnvironmentHandling() {
    assertTrue("index.html must exist", indexHtmlFile.exists())
    val html = ViewerTestBundle.readCombinedViewerText()

    // Room loading
    assertTrue(
      "index.html must reference miyuki_studio_room.glb",
      html.contains("miyuki_studio_room.glb")
    )
    assertTrue(
      "index.html must call loadStudioRoom",
      html.contains("loadStudioRoom")
    )

    // Visibility toggling in AR Desk Mode
    assertTrue(
      "index.html must handle AR Desk Mode transparency and room visibility",
      html.contains("currentEnvironmentPreset !== 'AR Desk Mode'") ||
        html.contains("studioRoomRoot.visible = false") ||
        html.contains("matched !== 'AR Desk Mode'")
    )
    assertTrue(
      "index.html must enable shadowCatcherPlane in AR Desk Mode",
      html.contains("shadowCatcherPlane.visible = true")
    )
  }

  @Test
  fun testMainScreen_uiTouchTargetsAndAccessibilitySemantics() {
    assertTrue("MainScreen.kt must exist", mainScreenFile.exists())
    val content = ViewerTestBundle.readCombinedMainUiText()

    // 5 Environment Presets present
    val expectedPresets = listOf(
      "Studio Dark",
      "Daylight Sun",
      "Sunset Warmth",
      "Midnight Neon",
      "AR Desk Mode"
    )
    for (p in expectedPresets) {
      assertTrue("MainScreen.kt must contain preset chip: $p", content.contains("\"$p\""))
    }

    // Touch targets >= 48dp on chips
    assertTrue(
      "Environment preset chips must have minHeight = 48.dp",
      content.contains("minHeight = 48.dp")
    )

    // Privacy Indicator Badge
    assertTrue(
      "MainScreen.kt must display visible AR Camera Active privacy badge",
      content.contains("AR Camera Active")
    )
    assertTrue(
      "Privacy badge must declare accessibility semantics",
      content.contains("AR Camera Active Privacy Indicator")
    )

    // VrmWebViewViewport integration
    assertTrue(
      "MainScreen.kt must instantiate ArCameraPreview",
      content.contains("ArCameraPreview")
    )
    assertTrue(
      "VrmWebViewViewport must receive isTransparent parameter",
      content.contains("isTransparent = isArDeskMode")
    )

    // Tab 0 Bundled Avatar pills, Work Period, Weather, Companion Activity controls
    assertTrue(content.contains("Character 1.0 (Classic)"))
    assertTrue(content.contains("Character 2.0 (Mobile <12MB)"))
    assertTrue(content.contains("shiba_miyuki_v2_mobile.vrm"))
    for (period in MiyukiBridgeScriptBuilder.VALID_WORK_PERIODS) {
      assertTrue("MainScreen.kt must include Work Period $period", content.contains("\"$period\""))
    }
    for (weather in MiyukiBridgeScriptBuilder.VALID_WEATHER_PRESETS) {
      assertTrue("MainScreen.kt must include Weather $weather", content.contains("\"$weather\""))
    }
    for (activity in MiyukiBridgeScriptBuilder.VALID_ACTIVITIES) {
      assertTrue("MainScreen.kt must include Activity $activity", content.contains("\"$activity\""))
    }
  }
}

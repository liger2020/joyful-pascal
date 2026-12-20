package com.joyfulpascal.companion

import android.content.res.Configuration
import com.joyfulpascal.companion.ui.components.MiyukiBridgeScriptBuilder
import com.joyfulpascal.companion.ui.components.MiyukiViewportBackend
import com.joyfulpascal.companion.ui.components.MiyukiViewportKind
import com.joyfulpascal.companion.ui.components.MiyukiViewportLifecycleBus
import com.joyfulpascal.companion.ui.components.UnityCommandEnvelopeBuilder
import com.joyfulpascal.companion.ui.components.UnityViewportBackendFactory
import com.joyfulpascal.companion.ui.components.VrmViewportController
import java.io.File
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.boolean
import kotlinx.serialization.json.float
import kotlinx.serialization.json.int
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class MiyukiViewportBackendAndGradleOptInTest {

  private class RecordingUnityFakeBackend : MiyukiViewportBackend {
    override val kind: MiyukiViewportKind = MiyukiViewportKind.UNITY_VULKAN
    override var isReady: Boolean = false
    val calls = mutableListOf<String>()
    var focusEvents = 0
    var lowMemoryEvents = 0

    override fun setExpression(emotion: String) { calls.add("expr:$emotion") }
    override fun setGesture(gesture: String, durationSec: Float) { calls.add("gest:$gesture:$durationSec") }
    override fun setViseme(vowel: String?, weight: Float) { calls.add("viseme:$vowel:$weight") }
    override fun setSpeaking(speaking: Boolean) { calls.add("speak:$speaking") }
    override fun setBodyProportions(bust: Float, waist: Float, hip: Float, thigh: Float) { calls.add("body:$bust,$waist,$hip,$thigh") }
    override fun setCameraPreset(preset: String) { calls.add("cam:$preset") }
    override fun setEnvironmentPreset(preset: String) { calls.add("env:$preset") }
    override fun setLookAtTarget(normX: Float, normY: Float, active: Boolean) { calls.add("look:$normX,$normY,$active") }
    override fun setArPassthrough(enabled: Boolean) { calls.add("ar:$enabled") }
    override fun setLiveliness(preset: String) { calls.add("live:$preset") }
    override fun setListening(listening: Boolean, intensity: Float) { calls.add("listen:$listening:$intensity") }
    override fun setThinking(thinking: Boolean) { calls.add("think:$thinking") }
    override fun setWorkPeriod(period: String) { calls.add("period:$period") }
    override fun setWeatherPreset(preset: String) { calls.add("weather:$preset") }
    override fun setActivity(activity: String) { calls.add("act:$activity") }
    override fun setRenderStyle(style: String) { calls.add("style:$style") }
    override fun setRoomStage(stage: String) { calls.add("stage:$stage") }
    override fun setRoomRealismBlend(blend01: Float) { calls.add("blend:$blend01") }
    override fun setBodyMorph(name: String, value: Float) { calls.add("morph:$name:$value") }
    override fun resetBodyMorphs() { calls.add("resetMorphs") }
    override fun setOutline(enabled: Boolean) { calls.add("outline:$enabled") }
    override fun setTheme(theme: String) { calls.add("theme:$theme") }
    override fun loadModelUrl(url: String, displayName: String) { calls.add("model:$url:$displayName") }
    override fun loadVrmaDance(url: String, displayName: String, loop: Boolean) { calls.add("vrma:$url:$displayName:$loop") }
    override fun stopVrmaDance() { calls.add("stopVrma") }
    override fun setVrmaDanceSpeed(speed: Float) { calls.add("vrmaSpeed:$speed") }
    override fun setGroupDanceSquad(squadJson: String) { calls.add("squad:$squadJson") }
    override fun setGroupFormation(formation: String) { calls.add("form:$formation") }
    override fun setGroupSyncPattern(pattern: String, canonBeatLag: Float) { calls.add("sync:$pattern:$canonBeatLag") }
    override fun stopGroupDance() { calls.add("stopGroup") }
    override fun setDanceMirror(enabled: Boolean) { calls.add("mirror:$enabled") }
    override fun setSoloPracticeDance(active: Boolean) { calls.add("solo:$active") }
    override fun setPoseFrozen(frozen: Boolean) { calls.add("freeze:$frozen") }
    override fun captureSnapshot(maxDim: Int, quality: Float) { calls.add("snap:$maxDim:$quality") }
    override fun loadGaussianSplat(url: String) { calls.add("splat:$url") }
    override fun clearGaussianSplat() { calls.add("clearSplat") }
    override fun setArLightEstimate(luxNormalized: Float, r: Float, g: Float, b: Float) { calls.add("arLight:$luxNormalized") }
    override fun setPerformanceTier(tier: String) { calls.add("perf:$tier") }
    override fun onHostWindowFocusChanged(hasFocus: Boolean) { focusEvents++ }
    override fun onHostLowMemory() { lowMemoryEvents++ }
  }

  private fun resolveAndroidRoot(): File {
    val candidates = listOf(File("."), File(".."), File("android-companion-app"))
    return candidates.first { File(it, "settings.gradle.kts").exists() }
  }

  @Test
  fun defaultController_usesThreeJsBackend_andDelegatesCleanlyWhenBackendSwapped() {
    val controller = VrmViewportController()
    assertEquals(MiyukiViewportKind.THREE_JS_WEBVIEW, controller.activeBackendKind)

    // Default WebGL2 path still queues into pendingScripts and drops transient AR light updates
    controller.setExpression("happy")
    controller.setArLightEstimate(0.75f, 1.0f, 1.0f, 1.0f)
    assertEquals(1, controller.pendingScripts.size)

    // Swap in custom UNITY_VULKAN backend
    val fake = RecordingUnityFakeBackend()
    controller.setBackend(fake)
    assertEquals(MiyukiViewportKind.UNITY_VULKAN, controller.activeBackendKind)

    controller.setExpression("relaxed")
    controller.setLookAtTarget(0.2f, -0.1f, true)
    controller.setRenderStyle("SemiRealisticPBR")
    controller.setPerformanceTier("moderate_30")
    // Invalid external URLs must still be rejected BEFORE reaching the backend
    controller.loadModelUrl("https://evil.example/a.vrm", "Evil")
    controller.loadVrmaDance("file:///sdcard/bad.vrma", "Bad")
    controller.loadGaussianSplat("https://evil.example/bad.splat")
    // Valid allowlisted URLs delegate cleanly
    val validModel = "${MiyukiBridgeScriptBuilder.BUNDLED_MODEL_URL_PREFIX}shiba_miyuki.vrm"
    controller.loadModelUrl(validModel, "Shiba Miyuki")

    assertEquals(1, controller.pendingScripts.size)
    assertTrue(fake.calls.contains("expr:relaxed"))
    assertTrue(fake.calls.contains("look:0.2,-0.1,true"))
    assertTrue(fake.calls.contains("style:SemiRealisticPBR"))
    assertTrue(fake.calls.contains("perf:moderate_30"))
    assertTrue(fake.calls.contains("model:$validModel:Shiba Miyuki"))
    assertFalse(fake.calls.any { it.contains("evil.example") || it.contains("sdcard") })

    // Restoring null returns cleanly to THREE_JS_WEBVIEW
    controller.setBackend(null)
    assertEquals(MiyukiViewportKind.THREE_JS_WEBVIEW, controller.activeBackendKind)
  }

  @Test
  fun unityCommandEnvelopeBuilder_producesValidSanitizedJson_andResolvesSafeAssetPaths() {
    val json = Json { ignoreUnknownKeys = true }

    val exprEnv = json.parseToJsonElement(UnityCommandEnvelopeBuilder.buildSetExpression("HAPPY")).jsonObject
    assertEquals("setExpression", exprEnv["cmd"]!!.jsonPrimitive.content)
    assertEquals("happy", exprEnv["strArg"]!!.jsonPrimitive.content)

    val badExpr = json.parseToJsonElement(UnityCommandEnvelopeBuilder.buildSetExpression("hacked\";drop")).jsonObject
    assertEquals("neutral", badExpr["strArg"]!!.jsonPrimitive.content)

    val lookEnv = json.parseToJsonElement(UnityCommandEnvelopeBuilder.buildSetLookAtTarget(Float.NaN, 9.5f, true)).jsonObject
    assertEquals(0f, lookEnv["f0"]!!.jsonPrimitive.float, 0.001f)
    assertEquals(1f, lookEnv["f1"]!!.jsonPrimitive.float, 0.001f)
    assertTrue(lookEnv["b0"]!!.jsonPrimitive.boolean)

    val snapEnv = json.parseToJsonElement(UnityCommandEnvelopeBuilder.buildCaptureSnapshot(9999, 2.5f)).jsonObject
    assertEquals(1920, snapEnv["i0"]!!.jsonPrimitive.int)
    assertEquals(0.98f, snapEnv["f0"]!!.jsonPrimitive.float, 0.001f)

    val perfEnv = json.parseToJsonElement(UnityCommandEnvelopeBuilder.buildSetPerformanceTier("CRITICAL")).jsonObject
    assertEquals("setPerformanceTier", perfEnv["cmd"]!!.jsonPrimitive.content)
    assertEquals("severe", perfEnv["strArg"]!!.jsonPrimitive.content)
    val badPerfEnv = json.parseToJsonElement(UnityCommandEnvelopeBuilder.buildSetPerformanceTier("<script>")).jsonObject
    assertEquals("nominal", badPerfEnv["strArg"]!!.jsonPrimitive.content)

    val fakeFilesDir = File("/tmp/miyuki_test_files")
    assertEquals(
      "streamingAssets://models/shiba_miyuki.vrm",
      UnityCommandEnvelopeBuilder.resolveUnityAssetPath(
        "${MiyukiBridgeScriptBuilder.BUNDLED_MODEL_URL_PREFIX}shiba_miyuki.vrm",
        fakeFilesDir
      )
    )
    val customModelPath = UnityCommandEnvelopeBuilder.resolveUnityAssetPath(
      "${MiyukiBridgeScriptBuilder.CUSTOM_MODEL_URL_PREFIX}pilot.vrm?t=12345",
      fakeFilesDir
    )
    assertNotNull(customModelPath)
    assertTrue(customModelPath!!.endsWith("pilot.vrm"))
    assertNull(UnityCommandEnvelopeBuilder.resolveUnityAssetPath("https://evil.example/a.vrm", fakeFilesDir))
    assertNull(
      UnityCommandEnvelopeBuilder.resolveUnityAssetPath(
        "${MiyukiBridgeScriptBuilder.CUSTOM_MODEL_URL_PREFIX}../secret.vrm",
        fakeFilesDir
      )
    )
  }

  @Test
  fun lifecycleBus_forwardsActivityEvents_andUnregistersCleanly() {
    val fake = RecordingUnityFakeBackend()
    MiyukiViewportLifecycleBus.register(fake)
    try {
      MiyukiViewportLifecycleBus.dispatchWindowFocusChanged(true)
      MiyukiViewportLifecycleBus.dispatchConfigurationChanged(Configuration())
      MiyukiViewportLifecycleBus.dispatchLowMemory()
      assertEquals(1, fake.focusEvents)
      assertEquals(1, fake.lowMemoryEvents)
    } finally {
      MiyukiViewportLifecycleBus.unregister(fake)
    }
    MiyukiViewportLifecycleBus.dispatchWindowFocusChanged(false)
    assertEquals(1, fake.focusEvents)
  }

  @Test
  fun optInGradleGating_proguard_gitignore_andUnityPlayerSafetyContractsHold() {
    val root = resolveAndroidRoot()
    val settingsText = File(root, "settings.gradle.kts").readText()
    assertTrue(settingsText.contains("miyukiEnableUnity"))
    assertTrue(settingsText.contains("include(\":unityLibrary\")"))
    assertTrue(settingsText.contains("File(unityLibraryDir, \"build.gradle\").isFile"))

    val appGradleText = File(root, "app/build.gradle.kts").readText()
    assertTrue(appGradleText.contains("src/unityEnabled/kotlin"))
    assertTrue(appGradleText.contains("src/unityDisabled/kotlin"))
    assertTrue(appGradleText.contains("implementation(project(\":unityLibrary\"))"))
    assertTrue(appGradleText.contains("arm64-v8a"))
    assertTrue(appGradleText.contains("\"vrma\""))

    val proguardText = File(root, "app/proguard-rules.pro").readText()
    assertTrue(proguardText.contains("MiyukiUnityReceiver"))
    assertTrue(proguardText.contains("com.unity3d.player.**"))

    val gitignoreText = File(root, ".gitignore").readText()
    assertTrue(gitignoreText.contains("/unityLibrary/"))

    val unityBackendCode = File(
      root,
      "app/src/unityEnabled/kotlin/com/joyfulpascal/companion/ui/components/UnityViewportBackend.kt"
    ).readLines()
      .filterNot { it.trimStart().startsWith("//") || it.trimStart().startsWith("*") }
      .joinToString("\n")
    assertTrue(unityBackendCode.contains("UnityPlayerForActivityOrService"))
    assertTrue(unityBackendCode.contains("frameLayout"))
    assertFalse("Must never call destroy() on UnityPlayer in UaaL", unityBackendCode.contains(".destroy("))
    assertFalse("Must never call quit() on UnityPlayer in UaaL", unityBackendCode.contains(".quit("))

    // Verify default build keeps unityDisabled compiled in unless -PmiyukiEnableUnity=true + exported module
    val unityLibDir = File(root, "unityLibrary")
    if (!unityLibDir.isDirectory) {
      assertFalse(UnityViewportBackendFactory.IS_UNITY_COMPILED_IN)
    }

    // Verify MainScreenViewModel stays strictly below 1,550 lines and assets/models keeps strictly 5 files
    val vmLines = File(root, "app/src/main/kotlin/com/joyfulpascal/companion/ui/main/MainScreenViewModel.kt").readLines().size
    assertTrue("MainScreenViewModel.kt ($vmLines lines) must stay < 1,550 lines", vmLines < 1550)
    val modelFiles = File(root, "app/src/main/assets/models").listFiles()?.filter { it.isFile }?.size ?: 0
    assertEquals("assets/models/ must stay locked at 5 files", 5, modelFiles)
  }

  @Test
  fun mobileBridgePayload_remountReadiness_andThreeJsDisposeGuardsHold() {
    val root = resolveAndroidRoot()
    val repoRoot = root.parentFile ?: root
    val mobileBridgeCs = File(repoRoot, "unity-miyuki-mobile/Assets/Scripts/MiyukiMobileBridge.cs")
    if (mobileBridgeCs.isFile) {
      val bridgeText = mobileBridgeCs.readText()
      for (field in listOf("fileName", "format", "triangles", "bones", "shapeKeys")) {
        assertTrue("MobileModelStatsPayload must expose '$field'", bridgeText.contains(" $field;"))
      }
      val json = Json { ignoreUnknownKeys = true }
      val decoded = json.decodeFromString<com.joyfulpascal.companion.data.ModelStats>(
        """{"fileName":"pilot.vrm","format":"VRM 1.0 (Unity Vulkan URP)","triangles":42000,"bones":55,"shapeKeys":52}"""
      )
      assertEquals("pilot.vrm", decoded.fileName)
      assertEquals("VRM 1.0 (Unity Vulkan URP)", decoded.format)
      assertEquals(42000, decoded.triangles)
      assertEquals(55, decoded.bones)
      assertEquals(52, decoded.shapeKeys)
    }

    val mobileBootstrapCs = File(repoRoot, "unity-miyuki-mobile/Assets/Scripts/MiyukiMobileBootstrap.cs")
    if (mobileBootstrapCs.isFile) {
      val bootText = mobileBootstrapCs.readText()
      assertTrue(bootText.contains("_restWorldRotations"))
      for (zone in listOf("\"headpat\"", "\"face_poke\"", "\"shoulder_tap\"", "\"outfit_tap\"")) {
        assertTrue("MiyukiMobileBootstrap must emit canonical tap zone $zone", bootText.contains(zone))
      }
    }

    val unityBackendCode = File(
      root,
      "app/src/unityEnabled/kotlin/com/joyfulpascal/companion/ui/components/UnityViewportBackend.kt"
    ).readText()
    assertTrue(unityBackendCode.contains("bridgeSignaledReady"))
    assertTrue(unityBackendCode.contains("ensureResumed"))

    for (jsRel in listOf("app/src/main/assets/viewer/src/loader.js", "app/src/main/assets/viewer/src/groupDance.js")) {
      val jsText = File(root, jsRel).readText()
      assertTrue("$jsRel must detach shared hair matcap before deepDispose", jsText.contains("isSharedAnimePolishTexture"))
      assertTrue("$jsRel must clear envMap before deepDispose", jsText.contains("m.envMap = null"))
    }
  }
}

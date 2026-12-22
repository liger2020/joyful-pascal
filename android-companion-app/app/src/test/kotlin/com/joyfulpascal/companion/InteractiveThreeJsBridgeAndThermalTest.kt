package com.joyfulpascal.companion

import com.joyfulpascal.companion.ui.components.MiyukiBridgeScriptBuilder
import com.joyfulpascal.companion.ui.components.MiyukiViewportBackend
import com.joyfulpascal.companion.ui.components.MiyukiViewportKind
import com.joyfulpascal.companion.ui.components.UnityCommandEnvelopeBuilder
import com.joyfulpascal.companion.ui.components.VrmViewportController
import java.io.File
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.float
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class InteractiveThreeJsBridgeAndThermalTest {

  private val json = Json { ignoreUnknownKeys = true }

  private class RecordingInteractiveBackend : MiyukiViewportBackend {
    override val kind: MiyukiViewportKind = MiyukiViewportKind.UNITY_VULKAN
    override val isReady: Boolean = true
    val calls = mutableListOf<String>()

    override fun setExpression(emotion: String) {}
    override fun setGesture(gesture: String, durationSec: Float) {}
    override fun setViseme(vowel: String?, weight: Float) {}
    override fun setSpeaking(speaking: Boolean) {}
    override fun setBodyProportions(bust: Float, waist: Float, hip: Float, thigh: Float) {}
    override fun setCameraPreset(preset: String) {}
    override fun setEnvironmentPreset(preset: String) {}
    override fun setLookAtTarget(normX: Float, normY: Float, active: Boolean) {}
    override fun setArPassthrough(enabled: Boolean) {}
    override fun setLiveliness(preset: String) {}
    override fun setListening(listening: Boolean, intensity: Float) {}
    override fun setThinking(thinking: Boolean) {}
    override fun setWorkPeriod(period: String) {}
    override fun setWeatherPreset(preset: String) {}
    override fun setActivity(activity: String) {}
    override fun setRenderStyle(style: String) {}
    override fun setRoomStage(stage: String) {}
    override fun setRoomRealismBlend(blend01: Float) {}
    override fun setBodyMorph(name: String, value: Float) {}
    override fun resetBodyMorphs() {}
    override fun setOutline(enabled: Boolean) {}
    override fun setTheme(theme: String) {}
    override fun loadModelUrl(url: String, displayName: String) {}
    override fun loadVrmaDance(url: String, displayName: String, loop: Boolean) {}
    override fun stopVrmaDance() {}
    override fun setVrmaDanceSpeed(speed: Float) {}
    override fun setGroupDanceSquad(squadJson: String) {}
    override fun setGroupFormation(formation: String) {}
    override fun setGroupSyncPattern(pattern: String, canonBeatLag: Float) {}
    override fun stopGroupDance() {}
    override fun setDanceMirror(enabled: Boolean) {}
    override fun setSoloPracticeDance(active: Boolean) {}
    override fun setPoseFrozen(frozen: Boolean) {}
    override fun captureSnapshot(maxDim: Int, quality: Float) {}
    override fun loadGaussianSplat(url: String) {}
    override fun clearGaussianSplat() {}
    override fun setArLightEstimate(luxNormalized: Float, r: Float, g: Float, b: Float) {}
    override fun setPerformanceTier(tier: String) {}

    override fun triggerTouchZone(zone: String) { calls.add("touch:$zone") }
    override fun setActiveToy(toyKind: String) { calls.add("toy:$toyKind") }
    override fun updateToyPointer(ndcX: Float, ndcY: Float) { calls.add("toyPtr:$ndcX,$ndcY") }
    override fun handProp(propKind: String) { calls.add("prop:$propKind") }
    override fun walkToArPoint(worldX: Float, worldZ: Float) { calls.add("walk:$worldX,$worldZ") }
    override fun cancelArWalk() { calls.add("cancelWalk") }
    override fun setDeviceTilt(tiltX: Float, tiltY: Float) { calls.add("tilt:$tiltX,$tiltY") }
    override fun triggerPhoneShake(intensity: Float) { calls.add("shake:$intensity") }
  }

  @Test
  fun scriptBuilder_sanitizesAndClampsAllInteractivePlayBridgeCommands() {
    // 1. triggerTouchZone (all 8 canonical zones + injection fallback)
    for (zone in MiyukiBridgeScriptBuilder.VALID_TOUCH_ZONES) {
      assertEquals(
        """window.CompanionBridge && window.CompanionBridge.triggerTouchZone("$zone");""",
        MiyukiBridgeScriptBuilder.buildTriggerTouchZone(zone)
      )
    }
    assertEquals(
      """window.CompanionBridge && window.CompanionBridge.triggerTouchZone("bodyTap");""",
      MiyukiBridgeScriptBuilder.buildTriggerTouchZone("""headpat"); alert(1); //""")
    )

    // 2. setActiveToy + updateToyPointer
    for (toy in MiyukiBridgeScriptBuilder.VALID_TOY_KINDS) {
      assertEquals(
        """window.CompanionBridge && window.CompanionBridge.setActiveToy("$toy");""",
        MiyukiBridgeScriptBuilder.buildSetActiveToy(toy)
      )
    }
    assertEquals(
      """window.CompanionBridge && window.CompanionBridge.setActiveToy("paperPlane");""",
      MiyukiBridgeScriptBuilder.buildSetActiveToy("paper_plane")
    )
    assertEquals(
      """window.CompanionBridge && window.CompanionBridge.setActiveToy("none");""",
      MiyukiBridgeScriptBuilder.buildSetActiveToy("""<script>alert(1)</script>""")
    )
    val ptrNan = MiyukiBridgeScriptBuilder.buildUpdateToyPointer(Float.NaN, 5.0f)
    assertFalse(ptrNan.contains("NaN"))
    assertEquals(
      "window.CompanionBridge && window.CompanionBridge.updateToyPointer(0.0, 1.0);",
      ptrNan
    )

    // 3. handProp
    for (prop in MiyukiBridgeScriptBuilder.VALID_PROP_KINDS) {
      assertEquals(
        """window.CompanionBridge && window.CompanionBridge.handProp("$prop");""",
        MiyukiBridgeScriptBuilder.buildHandProp(prop)
      )
    }
    assertEquals(
      """window.CompanionBridge && window.CompanionBridge.handProp("none");""",
      MiyukiBridgeScriptBuilder.buildHandProp("""teacup'); eval('x'); //""")
    )

    // 4. walkToArPoint & cancelArWalk
    val walkClamped = MiyukiBridgeScriptBuilder.buildWalkToArPoint(9.0f, -4.5f)
    assertEquals(
      "window.CompanionBridge && window.CompanionBridge.walkToArPoint(1.2, -0.8);",
      walkClamped
    )
    val walkNan = MiyukiBridgeScriptBuilder.buildWalkToArPoint(Float.NEGATIVE_INFINITY, Float.NaN)
    assertEquals(
      "window.CompanionBridge && window.CompanionBridge.walkToArPoint(0.0, 0.0);",
      walkNan
    )
    assertEquals(
      "window.CompanionBridge && window.CompanionBridge.cancelArWalk();",
      MiyukiBridgeScriptBuilder.buildCancelArWalk()
    )

    // 5. setDeviceTilt & triggerPhoneShake
    assertEquals(
      "window.CompanionBridge && window.CompanionBridge.setDeviceTilt(1.0, -1.0);",
      MiyukiBridgeScriptBuilder.buildSetDeviceTilt(3.5f, -2.5f)
    )
    assertEquals(
      "window.CompanionBridge && window.CompanionBridge.setDeviceTilt(0.0, 0.0);",
      MiyukiBridgeScriptBuilder.buildSetDeviceTilt(Float.NaN, Float.POSITIVE_INFINITY)
    )
    assertEquals(
      "window.CompanionBridge && window.CompanionBridge.triggerPhoneShake(1.0);",
      MiyukiBridgeScriptBuilder.buildTriggerPhoneShake(4.0f)
    )
    assertEquals(
      "window.CompanionBridge && window.CompanionBridge.triggerPhoneShake(0.7);",
      MiyukiBridgeScriptBuilder.buildTriggerPhoneShake(Float.NaN)
    )

    // 6. Inbound touchZone JSON & raw payload extraction + sanitization
    assertEquals("cheekLeft", MiyukiBridgeScriptBuilder.extractTouchZoneFromPayload("""{"zone":"cheekLeft"}"""))
    assertEquals("handRight", MiyukiBridgeScriptBuilder.extractTouchZoneFromPayload("""{"zone":"hand_right"}"""))
    assertEquals("noseBoop", MiyukiBridgeScriptBuilder.extractTouchZoneFromPayload("noseBoop"))
    assertEquals("bodyTap", MiyukiBridgeScriptBuilder.extractTouchZoneFromPayload("""{"zone":"<script>evil()</script>"}"""))
    assertEquals("bodyTap", MiyukiBridgeScriptBuilder.extractTouchZoneFromPayload(""))
    assertEquals("bodyTap", MiyukiBridgeScriptBuilder.extractTouchZoneFromPayload("A".repeat(MiyukiBridgeScriptBuilder.MAX_BRIDGE_CALLBACK_CHARS + 10)))

    // 7. Inbound AR walk callback clamping
    val walkController = VrmViewportController()
    var lastWalkEvent: Triple<String, Float, Float>? = null
    walkController.onArWalkStateChangedListener = { st, x, z -> lastWalkEvent = Triple(st, x, z) }
    walkController.notifyArWalkStateChanged("""{"state":"walking","x":9.5,"z":-5.0}""")
    assertEquals(Triple("walking", 1.2f, -0.8f), lastWalkEvent)
  }

  @Test
  fun unityCommandEnvelopeBuilder_andViewportController_supportBothWebViewAndUnityFlavors() {
    val walkEnv = json.parseToJsonElement(UnityCommandEnvelopeBuilder.buildWalkToArPoint(5f, -5f)).jsonObject
    assertEquals("walkToArPoint", walkEnv["cmd"]!!.jsonPrimitive.content)
    assertEquals(1.2f, walkEnv["f0"]!!.jsonPrimitive.float, 1e-4f)
    assertEquals(-0.8f, walkEnv["f1"]!!.jsonPrimitive.float, 1e-4f)

    val toyEnv = json.parseToJsonElement(UnityCommandEnvelopeBuilder.buildSetActiveToy("floating-pen")).jsonObject
    assertEquals("setActiveToy", toyEnv["cmd"]!!.jsonPrimitive.content)
    assertEquals("floatingPen", toyEnv["strArg"]!!.jsonPrimitive.content)

    val propEnv = json.parseToJsonElement(UnityCommandEnvelopeBuilder.buildHandProp("';drop")).jsonObject
    assertEquals("none", propEnv["strArg"]!!.jsonPrimitive.content)

    val shakeEnv = json.parseToJsonElement(UnityCommandEnvelopeBuilder.buildTriggerPhoneShake(0.01f)).jsonObject
    assertEquals(0.1f, shakeEnv["f0"]!!.jsonPrimitive.float, 1e-4f)

    // Default WebView controller drops high-frequency transient tilt/toyPointer while unloaded, queues stateful calls
    val controller = VrmViewportController()
    controller.setActiveToy("firefly")
    controller.setDeviceTilt(0.4f, -0.2f)
    controller.updateToyPointer(0.5f, 0.5f)
    controller.handProp("teacup")
    assertEquals(2, controller.pendingScripts.size)

    // Swapped Unity backend receives all 8 interactive calls cleanly
    val fakeUnity = RecordingInteractiveBackend()
    controller.setBackend(fakeUnity)
    controller.triggerTouchZone("noseBoop")
    controller.setActiveToy("paperPlane")
    controller.updateToyPointer(0.2f, -0.3f)
    controller.handProp("plushie")
    controller.walkToArPoint(0.5f, -0.4f)
    controller.cancelArWalk()
    controller.setDeviceTilt(0.1f, 0.2f)
    controller.triggerPhoneShake(0.8f)

    assertEquals(
      listOf(
        "touch:noseBoop",
        "toy:paperPlane",
        "toyPtr:0.2,-0.3",
        "prop:plushie",
        "walk:0.5,-0.4",
        "cancelWalk",
        "tilt:0.1,0.2",
        "shake:0.8"
      ),
      fakeUnity.calls
    )
  }

  @Test
  fun viewerModulesAndUnityMobileStubs_preserveThermalProfilesAndAllInteractiveContracts() {
    val bridgeJs = ViewerTestBundle.readModule("bridge.js")
    val interactiveJs = ViewerTestBundle.readModule("interactivePlay.js")
    val arWalkJs = ViewerTestBundle.readModule("arWalk.js")

    // Thermal degradation contract in PERFORMANCE_TIER_PROFILES
    for (token in listOf("interactiveIkEnabled", "toyTrailScale", "propShadows", "gestureMirrorAllowed")) {
      assertTrue("bridge.js PERFORMANCE_TIER_PROFILES must define $token", bridgeJs.contains(token))
    }
    assertTrue("severe tier must disable interactiveIkEnabled", bridgeJs.contains("interactiveIkEnabled: false"))
    assertTrue("severe tier must disable propShadows", bridgeJs.contains("propShadows: false"))
    assertTrue("severe tier must disable gestureMirrorAllowed", bridgeJs.contains("gestureMirrorAllowed: false"))

    // Interactive Play module contracts
    assertTrue("interactivePlay.js must implement 2-bone IK solver", interactiveJs.contains("solveTwoBoneArmIkAngles"))
    assertTrue("interactivePlay.js must emit notifyAndroid('touchZone', ...)", interactiveJs.contains("notifyAndroid('touchZone'"))
    for (zone in MiyukiBridgeScriptBuilder.VALID_TOUCH_ZONES) {
      assertTrue("interactivePlay.js must support touch zone $zone", interactiveJs.contains("'$zone'"))
    }
    for (toy in listOf("firefly", "paperPlane", "floatingPen")) {
      assertTrue("interactivePlay.js must build toy $toy", interactiveJs.contains("'$toy'"))
    }
    for (prop in listOf("teacup", "snack", "plushie", "notebook", "umbrella")) {
      assertTrue("interactivePlay.js must build prop $prop", interactiveJs.contains("'$prop'"))
    }

    // AR Walk module contracts
    assertTrue("arWalk.js must clamp X to 1.2", arWalkJs.contains("AR_WALK_MAX_X = 1.2"))
    assertTrue("arWalk.js must clamp Z to 0.8", arWalkJs.contains("AR_WALK_MAX_Z = 0.8"))
    assertTrue("arWalk.js must disambiguate tap < 12px", arWalkJs.contains("AR_TAP_MAX_DIST_PX = 12"))
    assertTrue("arWalk.js must disambiguate tap < 220ms", arWalkJs.contains("AR_TAP_MAX_DURATION_MS = 220"))

    // Opt-in Unity flavor stubs parity check (src/unityEnabled + unity-miyuki-mobile)
    val androidRoot = listOf(File("."), File(".."), File("android-companion-app")).first { File(it, "settings.gradle.kts").exists() }
    val unityBackendText = File(
      androidRoot,
      "app/src/unityEnabled/kotlin/com/joyfulpascal/companion/ui/components/UnityViewportBackend.kt"
    ).readText()
    val mobileBridgeCs = File(androidRoot.parentFile ?: androidRoot, "unity-miyuki-mobile/Assets/Scripts/MiyukiMobileBridge.cs")
    val mobileBridgeText = if (mobileBridgeCs.isFile) mobileBridgeCs.readText() else ""

    for (cmd in listOf("triggerTouchZone", "setActiveToy", "updateToyPointer", "handProp", "walkToArPoint", "cancelArWalk", "setDeviceTilt", "triggerPhoneShake")) {
      assertTrue("UnityViewportBackend.kt must implement $cmd", unityBackendText.contains("override fun $cmd("))
      if (mobileBridgeCs.isFile) {
        assertTrue("MiyukiMobileBridge.cs must handle case \"$cmd\"", mobileBridgeText.contains("case \"$cmd\":"))
      }
    }
  }
}

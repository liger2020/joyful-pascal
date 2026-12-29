package com.joyfulpascal.companion

import com.joyfulpascal.companion.ar.ArDepthFrameSnapshot
import com.joyfulpascal.companion.ar.ArDepthMath
import com.joyfulpascal.companion.ar.ArDepthSessionProvider
import com.joyfulpascal.companion.data.CompanionSettings
import com.joyfulpascal.companion.ui.components.MiyukiBridgeScriptBuilder
import com.joyfulpascal.companion.ui.components.UnityCommandEnvelopeBuilder
import com.joyfulpascal.companion.ui.components.VrmViewportController
import com.joyfulpascal.companion.ui.main.ArDepthContactDelegate
import java.io.File
import java.security.MessageDigest
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.float
import kotlinx.serialization.json.int
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class U7MotionMatchingAndArDepthAndroidTest {

  private fun locateRepoRoot(): File {
    var cur: File? = File(".").absoluteFile
    while (cur != null) {
      if (File(cur, "tests/golden/u7_motion_matching_depth_ik_vectors.json").isFile) return cur
      cur = cur.parentFile
    }
    error("Could not locate repo root from ${File(".").absolutePath}")
  }

  @Test
  fun goldenVectors_depthQuantization_surfaceContactClamp_andThermalRates_matchExactly() {
    val root = locateRepoRoot()
    val doc = Json.parseToJsonElement(
      File(root, "tests/golden/u7_motion_matching_depth_ik_vectors.json").readText(Charsets.UTF_8)
    ).jsonObject

    val thermal = doc["thermal_depth_hz"]!!.jsonObject
    assertEquals(thermal["nominal"]!!.jsonPrimitive.float, ArDepthMath.resolveTargetDepthHz("nominal"), 1e-4f)
    assertEquals(thermal["moderate"]!!.jsonPrimitive.float, ArDepthMath.resolveTargetDepthHz("moderate"), 1e-4f)
    assertEquals(thermal["moderate_30"]!!.jsonPrimitive.float, ArDepthMath.resolveTargetDepthHz("moderate_30"), 1e-4f)
    assertEquals(thermal["severe"]!!.jsonPrimitive.float, ArDepthMath.resolveTargetDepthHz("severe"), 1e-4f)

    for (elem in doc["depth_quantization_cases"]!!.jsonArray) {
      val obj = elem.jsonObject
      val name = obj["name"]!!.jsonPrimitive.content
      val mm = obj["depth_mm"]!!.jsonPrimitive.int
      val exp = obj["expected_norm"]!!.jsonPrimitive.float
      assertEquals(name, exp, ArDepthMath.quantizeDepthMm(mm), 1e-4f)
    }

    for (elem in doc["surface_contact_ik_cases"]!!.jsonArray) {
      val obj = elem.jsonObject
      val name = obj["name"]!!.jsonPrimitive.content
      val nArr = obj["normal"]!!.jsonArray
      val (drop, pitch, roll) = ArDepthMath.computeSurfaceContactMetrics(
        rootY = obj["root_y"]!!.jsonPrimitive.float,
        leftSurfaceY = obj["left_surface_y"]!!.jsonPrimitive.float,
        rightSurfaceY = obj["right_surface_y"]!!.jsonPrimitive.float,
        nx = nArr[0].jsonPrimitive.float,
        ny = nArr[1].jsonPrimitive.float,
        nz = nArr[2].jsonPrimitive.float,
        weight = obj["weight"]!!.jsonPrimitive.float
      )
      assertEquals(name, obj["expected_pelvis_drop_m"]!!.jsonPrimitive.float, drop, 1e-4f)
      assertEquals(name, obj["expected_pitch_deg"]!!.jsonPrimitive.float, pitch, 0.05f)
      assertEquals(name, obj["expected_roll_deg"]!!.jsonPrimitive.float, roll, 0.05f)
    }
  }

  @Test
  fun depth16BitDownsample_delegateThrottling_optionalManifest_andGuardrailsIntact() {
    // 1. Ephemeral RAM 16-bit depth downsampling builds compact 64x48 Base64 grid & valid tabletop plane
    val srcW = 160
    val srcH = 120
    val rawMm = IntArray(srcW * srcH) { idx ->
      val x = idx % srcW
      val y = idx / srcW
      // Gentle tilted tabletop around 1.25m - 1.55m
      1250 + ((x * 220) / srcW) + (((srcH - y) * 180) / srcH)
    }
    val snap = ArDepthMath.downsampleDepth16BitsToSnapshot(rawMm, srcW, srcH, 64, 48)
    assertTrue(snap.isDepthApiActive)
    assertTrue(snap.confidence01 > 0.80f)
    assertTrue(snap.depthGridBase64.length > 3000)
    assertTrue(snap.normalY > 0.85f)
    assertTrue(snap.surfaceSlopeDeg < 22.0f)

    // 2. ArDepthContactDelegate enforces AR Desk gating, thermal Hz rate limiting, severe=0Hz cutoff, and pause cleanup
    var nowMs = 1_000L
    val viewport = VrmViewportController()
    val provider = ArDepthSessionProvider(context = null)
    assertFalse(provider.probeSupport())
    assertFalse(provider.startIfSupported())

    val delegate = ArDepthContactDelegate(
      viewportController = viewport,
      sessionProvider = provider,
      clockMs = { nowMs }
    )
    // Ignored outside AR Desk Mode
    assertFalse(delegate.submitDepthSnapshot(snap))

    // Active in AR Desk Mode at nominal 15Hz (~66ms min interval)
    delegate.onArDeskModeChanged(true)
    assertTrue(delegate.submitDepthSnapshot(snap))
    assertTrue(delegate.state.value.isDepthApiActive)
    nowMs += 20L
    assertFalse("Rate limiter must throttle bursts faster than 15Hz", delegate.submitDepthSnapshot(snap))
    nowMs += 80L
    assertTrue(delegate.submitDepthSnapshot(snap))

    // Severe thermal disables depth occlusion immediately (0 Hz)
    delegate.onThermalTierChanged("severe")
    assertEquals(0f, delegate.state.value.thermalDepthHz, 1e-4f)
    assertFalse(delegate.state.value.isDepthApiActive)
    nowMs += 500L
    assertFalse(delegate.submitDepthSnapshot(snap))

    // Restore nominal & verify ON_PAUSE lifecycle teardown clears isDepthApiActive cleanly
    delegate.onThermalTierChanged("nominal")
    nowMs += 200L
    assertTrue(delegate.submitDepthSnapshot(snap))
    assertTrue(delegate.state.value.isDepthApiActive)
    delegate.onLifecyclePaused()
    assertFalse(delegate.state.value.isDepthApiActive)

    // Verify display-rotation downsampling & gravity contact helper + strict Base64 alphabet sanitization
    val rotatedSnap = ArDepthMath.downsampleDepth16BitsToSnapshot(rawMm, srcW, srcH, 64, 48, displayRotationDeg = 90)
    assertTrue(rotatedSnap.isDepthApiActive)
    val gravSnap = ArDepthMath.createSurfaceSnapshotFromGravity(0.8f, 9.75f, 1.2f)
    assertTrue(gravSnap.isDepthApiActive && gravSnap.surfaceSlopeDeg < 15.0f)
    val injectedSnap = snap.copy(depthGridBase64 = "ABCD\\\"<script>")
    val cleanBridgeJson = injectedSnap.toBridgeJson()
    assertFalse(cleanBridgeJson.contains("<script>"))
    assertFalse(cleanBridgeJson.contains("\\"))

    // Exit AR Desk Mode clears cleanly
    delegate.onArDeskModeChanged(false)
    assertFalse(delegate.state.value.isArDeskActive)
    delegate.dispose()

    // 3. Bridge scripts target sibling window.MiyukiMotionDepthBridge (never CompanionBridge) + sanitize XSS
    val json = snap.toBridgeJson()
    val js = MiyukiBridgeScriptBuilder.buildSetArDepthSurface(json)
    assertTrue(js.contains("window.MiyukiMotionDepthBridge"))
    assertFalse(js.contains("window.CompanionBridge"))
    val xssJs = MiyukiBridgeScriptBuilder.buildSetArDepthSurface("""{"active":true,"depthGridBase64":"<script>x</script>"}""")
    assertFalse(xssJs.contains("<script>"))

    val env = UnityCommandEnvelopeBuilder.buildSetArDepthSurface(json)
    assertTrue(env.contains("\"cmd\":\"setArDepthSurface\""))
    assertTrue(ViewerTestBundle.MODULE_ORDER.contains("motionMatching.js"))
    assertTrue(ViewerTestBundle.MODULE_ORDER.contains("arDepthOcclusion.js"))

    // 4. Optional ARCore manifest entry & core repo guardrails intact
    val root = locateRepoRoot()
    val manifest = File(root, "android-companion-app/app/src/main/AndroidManifest.xml").readText(Charsets.UTF_8)
    assertTrue(manifest.contains("com.google.ar.core"))
    assertTrue(manifest.contains("""android:value="optional""""))

    val vrmBytes = File(root, "android-companion-app/app/src/main/assets/models/shiba_miyuki.vrm").readBytes()
    val sha = MessageDigest.getInstance("SHA-256").digest(vrmBytes).joinToString("") { "%02X".format(it) }
    assertEquals("2E8F9167B3EE90798D320153CFCF7FF5BE99801754484D160BB50B8273D031FF", sha)

    val vmLines = File(root, "android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/main/MainScreenViewModel.kt")
      .readLines(Charsets.UTF_8).size
    assertTrue("MainScreenViewModel.kt lines=$vmLines must stay < 1350", vmLines < 1350)
    assertEquals(24, CompanionSettings.serializer().descriptor.elementsCount)
  }
}

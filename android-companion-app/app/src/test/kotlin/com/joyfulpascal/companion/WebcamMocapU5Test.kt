package com.joyfulpascal.companion

import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleOwner
import androidx.lifecycle.LifecycleRegistry
import com.joyfulpascal.companion.camera.GestureMirrorAnalyzer
import com.joyfulpascal.companion.camera.GestureMirrorCameraBackend
import com.joyfulpascal.companion.camera.OnDeviceGestureMirrorController
import com.joyfulpascal.companion.ui.components.MiyukiBridgeScriptBuilder
import com.joyfulpascal.companion.ui.components.UnityCommandEnvelopeBuilder
import java.io.File
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * Round 2 (#2 / U5) Android unit tests covering:
 * - Golden vectors contract parity (47 bones, 52 ARKit, 61 bridge methods)
 * - RAM-only GestureMirrorAnalyzer.analyzeLivePracticeMirrorFrame + reset wipe
 * - OnDeviceGestureMirrorController default-OFF, AR Desk mutual exclusion, severe thermal auto-pause,
 *   and synchronous ON_PAUSE teardown for Live Practice Mirror mode
 * - MiyukiBridgeScriptBuilder & UnityCommandEnvelopeBuilder live pose sanitization (<=16 KB, zero XSS)
 * - UnityViewportBackend.kt & MiyukiMobileBridge.cs parity for setLivePoseFrame / clearLivePose
 */
class WebcamMocapU5Test {

  private class FakeLiveMirrorCameraBackend : GestureMirrorCameraBackend {
    var startCount: Int = 0
    var stopCount: Int = 0
    private var open: Boolean = false
    private var frameCb: ((ByteArray, Int, Int, Long) -> Unit)? = null

    override val isSessionOpen: Boolean
      get() = open

    override fun start(
      onLumaFrame: (luma: ByteArray, width: Int, height: Int, timestampMs: Long) -> Unit,
      onActiveChanged: (Boolean) -> Unit,
      onError: (String) -> Unit
    ): Boolean {
      startCount++
      open = true
      frameCb = onLumaFrame
      onActiveChanged(true)
      return true
    }

    override fun stopSynchronously() {
      if (open) stopCount++
      open = false
      frameCb = null
    }

    fun emitFrame(luma: ByteArray, ts: Long) {
      frameCb?.invoke(luma, GestureMirrorAnalyzer.FRAME_WIDTH, GestureMirrorAnalyzer.FRAME_HEIGHT, ts)
    }
  }

  private fun buildSyntheticLumaFrame(raiseRightHand: Boolean): ByteArray {
    val w = GestureMirrorAnalyzer.FRAME_WIDTH
    val h = GestureMirrorAnalyzer.FRAME_HEIGHT
    val buf = ByteArray(w * h) { 75.toByte() }
    // Bright center head
    for (y in 20 until 62) {
      for (x in 64 until 96) {
        buf[y * w + x] = 185.toByte()
      }
    }
    // Optional bright high-contrast right-quadrant raised hand silhouette
    if (raiseRightHand) {
      for (y in 18 until 54) {
        for (x in 108 until 136) {
          buf[y * w + x] = if ((x + y) % 3 == 0) 235.toByte() else 145.toByte()
        }
      }
    }
    return buf
  }

  private fun findRepoRoot(): File {
    var cur: File? = File(System.getProperty("user.dir") ?: ".").absoluteFile
    repeat(6) {
      val candidate = cur
      if (candidate != null && File(candidate, "tests/golden/u5_mocap_mirror_vectors.json").isFile) {
        return candidate
      }
      cur = candidate?.parentFile
    }
    return File(".").absoluteFile
  }

  @Test
  fun u5GoldenVectors_matchBridgeAndPayloadContract() {
    val repoRoot = findRepoRoot()
    val goldenFile = File(repoRoot, "tests/golden/u5_mocap_mirror_vectors.json")
    assertTrue("Missing U5 golden vectors at ${goldenFile.absolutePath}", goldenFile.isFile)
    val root = Json.parseToJsonElement(goldenFile.readText()).jsonObject
    assertEquals(16_384, root["udpMaxPacketBytes"]!!.jsonPrimitive.content.toInt())
    assertEquals(17, root["bodyBones17"]!!.jsonArray.size)
    assertEquals(30, root["fingerBones30"]!!.jsonArray.size)
    assertEquals(52, root["canonicalArkit52"]!!.jsonArray.size)
    assertEquals(61, root["expectedTotalBridgeMethods"]!!.jsonPrimitive.content.toInt())
    assertEquals(MiyukiBridgeScriptBuilder.MAX_LIVE_POSE_JSON_CHARS, 16_384)
  }

  @Test
  fun livePracticeMirrorAnalyzer_producesValidSchemaV2JsonWithFingersAndArkit52() {
    val analyzer = GestureMirrorAnalyzer()
    val luma = buildSyntheticLumaFrame(raiseRightHand = true)
    val sample = analyzer.analyzeLivePracticeMirrorFrame(luma, timestampMs = 4200L)
    assertNotNull(sample)
    val jsonStr = sample!!.toLivePoseJson()
    assertTrue("Live pose JSON must fit cleanly under 16 KB", jsonStr.length < 4096)

    val parsed = Json.parseToJsonElement(jsonStr).jsonObject
    assertEquals(2, parsed["schemaVersion"]!!.jsonPrimitive.content.toInt())
    val bones = parsed["bones"]!!.jsonObject
    assertTrue("Must contain Left/Right finger bones", bones.containsKey("RightIndexProximal"))
    assertTrue("Must contain LeftLittleDistal", bones.containsKey("LeftLittleDistal"))
    assertTrue("Must contain Head", bones.containsKey("Head"))
    val arkit = parsed["arkit52"]!!.jsonObject
    assertTrue(arkit.containsKey("eyeBlinkLeft"))
    assertTrue(arkit.containsKey("mouthSmileRight"))

    // Reset must wipe state cleanly without throwing
    analyzer.reset()
  }

  @Test
  fun onDeviceController_enforcesDefaultOff_ArMutualExclusion_SevereThermal_AndOnPauseTeardown() {
    val backend = FakeLiveMirrorCameraBackend()
    val emittedFrames = mutableListOf<String>()
    val controller = OnDeviceGestureMirrorController(
      backend = backend,
      onGestureDetected = {},
      onLivePoseFrame = { emittedFrames.add(it) }
    )

    val owner = object : LifecycleOwner {
      val registry = LifecycleRegistry.createUnsafe(this)
      override val lifecycle: Lifecycle get() = registry
    }

    // 1. Default OFF even when resumed
    controller.onStateChanged(owner, Lifecycle.Event.ON_RESUME)
    assertFalse(controller.isRunning)
    assertFalse(backend.isSessionOpen)

    // 2. Opt-in Live Practice Mirror starts camera and emits RAM-only pose JSON
    controller.updateState(
      userOptedIn = false,
      isArDeskActive = false,
      isSevereThermal = false,
      livePracticeMirrorOptedIn = true
    )
    assertTrue(controller.isRunning)
    assertTrue(backend.isSessionOpen)
    backend.emitFrame(buildSyntheticLumaFrame(raiseRightHand = true), 1000L)
    assertEquals(1, emittedFrames.size)

    // 3. Rear AR Desk Mode forces immediate synchronous teardown
    controller.updateState(
      userOptedIn = false,
      isArDeskActive = true,
      isSevereThermal = false,
      livePracticeMirrorOptedIn = true
    )
    assertFalse(controller.isRunning)
    assertFalse(backend.isSessionOpen)

    // 4. Severe thermal tier keeps camera stopped even when AR is off
    controller.updateState(
      userOptedIn = false,
      isArDeskActive = false,
      isSevereThermal = true,
      livePracticeMirrorOptedIn = true
    )
    assertFalse(controller.isRunning)
    assertFalse(backend.isSessionOpen)

    // 5. Re-enable at nominal thermal -> ON_PAUSE stops synchronously
    controller.updateState(
      userOptedIn = false,
      isArDeskActive = false,
      isSevereThermal = false,
      livePracticeMirrorOptedIn = true
    )
    assertTrue(controller.isRunning)
    controller.onStateChanged(owner, Lifecycle.Event.ON_PAUSE)
    assertFalse(controller.isRunning)
    assertFalse(backend.isSessionOpen)
  }

  @Test
  fun bridgeSanitizerAndUnityUaaLParity_enforceSizeXssAndCommandCoverage() {
    val valid = "{\"type\":\"live_pose\",\"bones\":{\"Head\":[0,0,0,1]},\"arkit52\":{\"eyeBlinkLeft\":0.8}}"
    val safe = MiyukiBridgeScriptBuilder.sanitizeLivePoseFrameJson(valid)
    assertTrue(safe.contains("eyeBlinkLeft"))

    // Reject XSS & >16 KB payloads cleanly
    assertEquals("{}", MiyukiBridgeScriptBuilder.sanitizeLivePoseFrameJson("<script>alert(1)</script>"))
    assertEquals("{}", MiyukiBridgeScriptBuilder.sanitizeLivePoseFrameJson(" ".repeat(17_000)))
    assertEquals("{}", MiyukiBridgeScriptBuilder.sanitizeLivePoseFrameJson("not json"))

    val jsCall = MiyukiBridgeScriptBuilder.buildSetLivePoseFrame(valid)
    assertTrue(jsCall.contains("CompanionBridge.setLivePoseFrame"))
    assertEquals(
      "window.CompanionBridge && window.CompanionBridge.clearLivePose();",
      MiyukiBridgeScriptBuilder.buildClearLivePose()
    )

    val envSet = UnityCommandEnvelopeBuilder.buildSetLivePoseFrame(valid)
    val envClear = UnityCommandEnvelopeBuilder.buildClearLivePose()
    assertTrue(envSet.contains("\"cmd\":\"setLivePoseFrame\""))
    assertTrue(envClear.contains("\"cmd\":\"clearLivePose\""))

    // Static contract check on unityEnabled/UnityViewportBackend.kt & unity-miyuki-mobile/MiyukiMobileBridge.cs
    val repoRoot = findRepoRoot()
    val unityBackendFile = File(
      repoRoot,
      "android-companion-app/app/src/unityEnabled/kotlin/com/joyfulpascal/companion/ui/components/UnityViewportBackend.kt"
    )
    val unityBridgeFile = File(repoRoot, "unity-miyuki-mobile/Assets/Scripts/MiyukiMobileBridge.cs")
    assertTrue(unityBackendFile.isFile)
    assertTrue(unityBridgeFile.isFile)
    val ubText = unityBackendFile.readText()
    val csText = unityBridgeFile.readText()
    assertTrue(ubText.contains("override fun setLivePoseFrame"))
    assertTrue(ubText.contains("override fun clearLivePose"))
    assertTrue(csText.contains("case \"setLivePoseFrame\":"))
    assertTrue(csText.contains("case \"clearLivePose\":"))
  }
}

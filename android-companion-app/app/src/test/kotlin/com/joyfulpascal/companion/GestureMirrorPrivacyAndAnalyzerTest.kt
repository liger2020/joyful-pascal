package com.joyfulpascal.companion

import android.app.Application
import android.content.Context
import android.content.SharedPreferences
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleOwner
import androidx.lifecycle.LifecycleRegistry
import com.joyfulpascal.companion.camera.GestureMirrorAnalyzer
import com.joyfulpascal.companion.camera.GestureMirrorCameraBackend
import com.joyfulpascal.companion.camera.GestureMirrorDetection
import com.joyfulpascal.companion.camera.GestureMirrorKind
import com.joyfulpascal.companion.camera.GestureMirrorLumaExtractor
import com.joyfulpascal.companion.camera.OnDeviceGestureMirrorController
import java.nio.ByteBuffer
import com.joyfulpascal.companion.data.CompanionSettings
import com.joyfulpascal.companion.data.CryptoManager
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.ui.main.MainScreenViewModel
import java.io.File
import java.nio.file.Files
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlinx.coroutines.test.advanceUntilIdle
import kotlinx.coroutines.test.resetMain
import kotlinx.coroutines.test.runTest
import kotlinx.coroutines.test.setMain
import kotlinx.serialization.json.Json
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test

@OptIn(ExperimentalCoroutinesApi::class)
class GestureMirrorPrivacyAndAnalyzerTest {

  private val testDispatcher = UnconfinedTestDispatcher()
  private lateinit var tempDir: File

  @Before
  fun setUp() {
    Dispatchers.setMain(testDispatcher)
    tempDir = Files.createTempDirectory("miyuki_gesture_privacy_test_").toFile()
  }

  @After
  fun tearDown() {
    Dispatchers.resetMain()
    tempDir.deleteRecursively()
  }

  private fun createTestApp(): Application {
    val prefs = InMemoryPrefs()
    return object : Application() {
      override fun getApplicationContext(): Context = this
      override fun getFilesDir(): File = tempDir
      override fun getSharedPreferences(name: String?, mode: Int): SharedPreferences = prefs
    }
  }

  private class FakeCameraBackend : GestureMirrorCameraBackend {
    var startCount = 0
    var stopCount = 0
    override var isSessionOpen: Boolean = false
    private var frameCb: ((ByteArray, Int, Int, Long) -> Unit)? = null
    private var activeCb: ((Boolean) -> Unit)? = null

    override fun start(
      onLumaFrame: (ByteArray, Int, Int, Long) -> Unit,
      onActiveChanged: (Boolean) -> Unit,
      onError: (String) -> Unit
    ): Boolean {
      startCount++
      isSessionOpen = true
      frameCb = onLumaFrame
      activeCb = onActiveChanged
      onActiveChanged(true)
      return true
    }

    override fun stopSynchronously() {
      stopCount++
      isSessionOpen = false
      frameCb = null
      activeCb = null
    }

    fun pushFrame(luma: ByteArray, ts: Long) {
      frameCb?.invoke(luma, GestureMirrorAnalyzer.FRAME_WIDTH, GestureMirrorAnalyzer.FRAME_HEIGHT, ts)
    }
  }

  private class DummyLifecycleOwner : LifecycleOwner {
    override val lifecycle: Lifecycle = LifecycleRegistry(this)
  }

  private fun makeBlankFrame(bgLuma: Int = 40): ByteArray =
    ByteArray(GestureMirrorAnalyzer.FRAME_PIXELS) { bgLuma.toByte() }

  private fun drawRect(
    frame: ByteArray,
    cx: Int,
    cy: Int,
    halfW: Int,
    halfH: Int,
    lumaVal: Int
  ) {
    val w = GestureMirrorAnalyzer.FRAME_WIDTH
    val h = GestureMirrorAnalyzer.FRAME_HEIGHT
    val x0 = (cx - halfW).coerceIn(0, w - 1)
    val x1 = (cx + halfW).coerceIn(0, w - 1)
    val y0 = (cy - halfH).coerceIn(0, h - 1)
    val y1 = (cy + halfH).coerceIn(0, h - 1)
    for (y in y0..y1) {
      val row = y * w
      for (x in x0..x1) {
        frame[row + x] = lumaVal.toByte()
      }
    }
  }

  private fun makePeaceHandFrame(bgLuma: Int = 40): ByteArray {
    val f = makeBlankFrame(bgLuma)
    // Raised bright palm + V-shaped two fingers in upper-right quadrant (x in 94..154, y in 6..68)
    drawRect(f, cx = 124, cy = 48, halfW = 12, halfH = 12, lumaVal = 195) // palm
    drawRect(f, cx = 114, cy = 26, halfW = 4, halfH = 14, lumaVal = 215)  // left V finger
    drawRect(f, cx = 134, cy = 26, halfW = 4, halfH = 14, lumaVal = 215)  // right V finger
    return f
  }

  @Test
  fun privacyInvariant_defaultOffInCompanionSettingsAndNeverAutoEnabledFromJson() {
    val defaults = CompanionSettings()
    assertFalse(
      "CompanionSettings.frontCameraGestureMirrorEnabled MUST be false by default",
      defaults.frontCameraGestureMirrorEnabled
    )

    // Even a crafted JSON payload attempting to force frontCameraGestureMirrorEnabled=true must decode OFF
    val json = Json { ignoreUnknownKeys = true }
    val crafted = """{"characterName":"Miyuki","frontCameraGestureMirrorEnabled":true}"""
    val decoded = json.decodeFromString<CompanionSettings>(crafted)
    assertFalse(
      "Front camera gesture mirror must NEVER be silently restored as enabled from persisted JSON",
      decoded.frontCameraGestureMirrorEnabled
    )
  }

  @Test
  fun privacyAudit_cameraPackageContainsZeroDiskNetworkOrBitmapPersistenceApis() {
    val cameraDir = listOf(
      File("src/main/kotlin/com/joyfulpascal/companion/camera"),
      File("app/src/main/kotlin/com/joyfulpascal/companion/camera")
    ).firstOrNull { it.isDirectory }
    assertNotNull("camera/ package directory must exist", cameraDir)

    val ktFiles = cameraDir!!.listFiles { f -> f.isFile && f.extension == "kt" }?.sortedBy { it.name }.orEmpty()
    assertTrue("camera/ must contain gesture mirror controller & analyzer", ktFiles.size >= 2)

    val forbiddenTokens = listOf(
      "java.io.File",
      "FileOutputStream",
      "FileWriter",
      "OutputStream",
      "RandomAccessFile",
      "android.graphics.Bitmap",
      ".compress(",
      "MediaStore",
      "ContentResolver",
      "java.net.",
      "HttpURLConnection",
      "java.nio.channels.Socket",
      "okhttp",
      "retrofit"
    )

    val combined = StringBuilder()
    for (file in ktFiles) {
      val text = file.readText(Charsets.UTF_8)
      combined.append(text).append('\n')
      val codeLines = text.lines()
        .filterNot { it.trimStart().startsWith("//") || it.trimStart().startsWith("*") }
        .joinToString("\n")
      for (token in forbiddenTokens) {
        assertFalse(
          "PRIVACY VIOLATION: '${file.name}' must NEVER reference forbidden API '$token'",
          codeLines.contains(token)
        )
      }
    }

    val allText = combined.toString()
    assertTrue("Must use LENS_FACING_FRONT", allText.contains("LENS_FACING_FRONT"))
    assertTrue("Must use ImageFormat.YUV_420_888", allText.contains("YUV_420_888"))
    assertTrue("Must use 160x120 low-res luma capture", allText.contains("160") && allText.contains("120"))
    assertTrue("Must close acquired image immediately via .use", allText.contains(".use {"))

    // Verify UI explicitly informs user of RAM-only zero-save guarantee
    val uiText = ViewerTestBundle.readCombinedMainUiText()
    assertTrue(
      "UI must display explicit 'On-device RAM-only • Never saved' caption",
      uiText.contains("On-device RAM-only • Never saved")
    )
  }

  @Test
  fun analyzer_rejectsStaticFramesAndGlobalBrightnessFlicker() {
    val analyzer = GestureMirrorAnalyzer()
    var ts = 100L

    // Static dark frames -> zero detections
    val staticFrame = makeBlankFrame(45)
    repeat(20) {
      assertNull(analyzer.analyzeLumaFrame(staticFrame, timestampMs = ts))
      ts += 80L
    }

    // Sudden uniform brightness jumps (auto-exposure / flickering room lights) -> zero detections
    val levels = listOf(40, 120, 45, 130, 50, 140, 40, 125, 42, 135)
    for (lvl in levels) {
      assertNull(
        "Uniform global illumination shift must not trigger false gesture",
        analyzer.analyzeLumaFrame(makeBlankFrame(lvl), timestampMs = ts)
      )
      ts += 80L
    }

    // Empty / undersized / mismatched-dimension luma buffers must fail safely with null
    assertNull(analyzer.analyzeLumaFrame(ByteArray(0), timestampMs = ts))
    assertNull(analyzer.analyzeLumaFrame(ByteArray(100), timestampMs = ts + 80L))
    assertNull(analyzer.analyzeLumaFrame(staticFrame, width = 80, height = 60, timestampMs = ts + 160L))

    // Reset must cleanly zero internal state and accept fresh frames
    analyzer.reset()
    assertNull(analyzer.analyzeLumaFrame(staticFrame, timestampMs = 0L))

    // Static bright window/lamp touching outer quadrant border must NOT false-trigger Peace
    val windowFrame = makeBlankFrame(35)
    drawRect(windowFrame, cx = 135, cy = 22, halfW = 24, halfH = 18, lumaVal = 220)
    ts = 1_000L
    repeat(20) {
      assertNull(
        "Static outer-border bright window/lamp must not false-trigger Peace",
        analyzer.analyzeLumaFrame(windowFrame, timestampMs = ts)
      )
      ts += 90L
    }
  }

  @Test
  fun analyzer_peaceLatchPreventsStaticBackgroundSpamAndRearmsAfterLowering() {
    val analyzer = GestureMirrorAnalyzer()
    val peaceFrame = makePeaceHandFrame(35)
    val blankFrame = makeBlankFrame(35)
    var ts = 1_000L
    val detections = mutableListOf<GestureMirrorDetection>()

    // Hold Peace continuously for 4.5s (well past 2.0s cooldown): must fire ONLY ONCE
    repeat(50) {
      analyzer.analyzeLumaFrame(peaceFrame, timestampMs = ts)?.let { detections.add(it) }
      ts += 90L
    }
    assertEquals("Unchanged static silhouette must not spam Peace every 2s", 1, detections.size)
    assertEquals(GestureMirrorKind.PEACE, detections[0].gesture)

    // Lower hand for 4 frames, then re-raise Peace -> must re-arm and detect second Peace cleanly
    repeat(4) {
      analyzer.analyzeLumaFrame(blankFrame, timestampMs = ts)
      ts += 90L
    }
    repeat(12) {
      analyzer.analyzeLumaFrame(peaceFrame, timestampMs = ts)?.let { detections.add(it) }
      ts += 90L
    }
    assertEquals("Re-raising hand after lowering must detect a second Peace", 2, detections.size)
  }

  @Test
  fun lumaExtractor_selectsHalSupportedSizeHandlesRowStrideAndRotates270SensorOrientation() {
    // 1. Optimal Camera2 YUV_420_888 size selection (when 160x120 is missing from HAL)
    assertEquals(160 to 120, GestureMirrorLumaExtractor.chooseOptimalLumaSize(listOf(640 to 480, 160 to 120, 320 to 240)))
    assertEquals(320 to 240, GestureMirrorLumaExtractor.chooseOptimalLumaSize(listOf(640 to 480, 320 to 240, 1280 to 720)))
    assertEquals(128 to 96, GestureMirrorLumaExtractor.chooseOptimalLumaSize(listOf(128 to 96, 64 to 48)))

    // 2. Front camera SENSOR_ORIENTATION = 270 with padded rowStride (192 for 160 width):
    // In a 270-deg mounted sensor, upright portrait horizontal Wave (x varies at upper y=30)
    // arrives as vertical sensor motion along srcY at high srcX. Rotating by 270 deg must recover WAVE!
    val srcW = 160
    val srcH = 120
    val paddedStride = 192
    val dest = ByteArray(GestureMirrorAnalyzer.FRAME_PIXELS)
    val analyzer = GestureMirrorAnalyzer()
    val waveXs = listOf(28, 56, 86, 118, 92, 62, 32, 64, 98, 124)
    var detected: GestureMirrorDetection? = null
    var ts = 1_000L
    for (uprightX in waveXs) {
      // Build raw 270-deg sensor frame whose rotated upright image has bright block at (uprightX, uprightY=30)
      val rawBytes = ByteArray(paddedStride * srcH) { 35.toByte() }
      for (uy in 16..44) {
        for (ux in (uprightX - 14).coerceIn(0, 159)..(uprightX + 14).coerceIn(0, 159)) {
          val sx = ((119 - uy) * srcW / 120).coerceIn(0, srcW - 1)
          val sy = (ux * srcH / 160).coerceIn(0, srcH - 1)
          rawBytes[sy * paddedStride + sx] = 205.toByte()
        }
      }
      val ok = GestureMirrorLumaExtractor.extractRotatedYPlane(
        buf = ByteBuffer.wrap(rawBytes),
        srcW = srcW,
        srcH = srcH,
        rowStride = paddedStride,
        pixelStride = 1,
        sensorOrientationDeg = 270,
        dest = dest
      )
      assertTrue(ok)
      val det = analyzer.analyzeLumaFrame(dest, timestampMs = ts)
      if (det != null && detected == null) detected = det
      ts += 90L
    }
    assertNotNull("270-deg rotated Pixel front camera Wave must be detected after upright extraction", detected)
    assertEquals(GestureMirrorKind.WAVE, detected!!.gesture)
  }

  @Test
  fun analyzer_detectsWaveNodAndPeaceWithHysteresisAnd2SecondCooldown() {
    // 1. WAVE: lateral oscillation in upper frame (y = 32, x sweeps left-right-left-right)
    val waveAnalyzer = GestureMirrorAnalyzer()
    val waveXs = listOf(28, 56, 86, 118, 92, 62, 32, 64, 98, 124)
    var waveResult: GestureMirrorDetection? = null
    var ts = 1_000L
    for (x in waveXs) {
      val f = makeBlankFrame(35)
      drawRect(f, cx = x, cy = 32, halfW = 14, halfH = 16, lumaVal = 205)
      val det = waveAnalyzer.analyzeLumaFrame(f, timestampMs = ts)
      if (det != null && waveResult == null) waveResult = det
      ts += 90L
    }
    assertNotNull("Lateral upper-frame hand oscillation must detect WAVE", waveResult)
    assertEquals(GestureMirrorKind.WAVE, waveResult!!.gesture)

    // Immediate repeat inside 2.0s cooldown must be suppressed
    val cooldownUntil = waveResult.timestampMs + 1_900L
    var cooldownDet: GestureMirrorDetection? = null
    var cTs = waveResult.timestampMs + 100L
    var idx = 0
    while (cTs < cooldownUntil) {
      val f = makeBlankFrame(35)
      drawRect(f, cx = waveXs[idx % waveXs.size], cy = 32, halfW = 14, halfH = 16, lumaVal = 205)
      val det = waveAnalyzer.analyzeLumaFrame(f, timestampMs = cTs)
      if (det != null) cooldownDet = det
      cTs += 90L
      idx++
    }
    assertNull("Detections within 2.0s cooldown must be suppressed", cooldownDet)

    // 2. NOD: vertical center-head oscillation (x = 80, y oscillates up-down-up-down)
    val nodAnalyzer = GestureMirrorAnalyzer()
    val nodYs = listOf(30, 46, 64, 48, 30, 48, 66, 46, 28)
    var nodResult: GestureMirrorDetection? = null
    ts = 1_000L
    for (y in nodYs) {
      val f = makeBlankFrame(35)
      drawRect(f, cx = 80, cy = y, halfW = 14, halfH = 12, lumaVal = 200)
      val det = nodAnalyzer.analyzeLumaFrame(f, timestampMs = ts)
      if (det != null && nodResult == null) nodResult = det
      ts += 90L
    }
    assertNotNull("Vertical center-head oscillation must detect NOD", nodResult)
    assertEquals(GestureMirrorKind.NOD, nodResult!!.gesture)

    // 3. PEACE: sustained bright high-contrast upper-quadrant hand hold (>= 6 frames & >= 400ms)
    val peaceAnalyzer = GestureMirrorAnalyzer()
    val peaceFrame = makePeaceHandFrame(35)
    ts = 1_000L
    // Prime + 3 short frames (< 400ms) -> must NOT trigger prematurely (hysteresis check)
    repeat(4) {
      assertNull("Transient < 400ms hand flash must not trigger Peace", peaceAnalyzer.analyzeLumaFrame(peaceFrame, timestampMs = ts))
      ts += 80L
    }
    var peaceResult: GestureMirrorDetection? = null
    repeat(8) {
      val det = peaceAnalyzer.analyzeLumaFrame(peaceFrame, timestampMs = ts)
      if (det != null && peaceResult == null) peaceResult = det
      ts += 85L
    }
    assertNotNull("Sustained steady upper-quadrant hand hold must detect PEACE", peaceResult)
    assertEquals(GestureMirrorKind.PEACE, peaceResult!!.gesture)
  }

  @Test
  fun gestureMirrorController_enforcesOnPauseTeardownRearArMutualExclusionAndSevereThermalPause() {
    val backend = FakeCameraBackend()
    val detections = mutableListOf<GestureMirrorDetection>()
    val activeHistory = mutableListOf<Boolean>()
    val controller = OnDeviceGestureMirrorController(
      backend = backend,
      onGestureDetected = { detections.add(it) },
      onActiveChanged = { activeHistory.add(it) }
    )
    val owner = DummyLifecycleOwner()

    // Resumed without explicit opt-in -> MUST stay closed
    controller.onStateChanged(owner, Lifecycle.Event.ON_RESUME)
    assertFalse(controller.isRunning)
    assertEquals(0, backend.startCount)

    // Explicit opt-in -> opens front camera
    controller.updateState(userOptedIn = true, isArDeskActive = false, isSevereThermal = false)
    assertTrue(controller.isRunning)
    assertTrue(backend.isSessionOpen)
    assertEquals(1, backend.startCount)

    // Rear AR Desk active -> immediately closes front camera (mutual exclusion)
    controller.updateState(userOptedIn = true, isArDeskActive = true, isSevereThermal = false)
    assertFalse(controller.isRunning)
    assertFalse(backend.isSessionOpen)
    assertTrue(backend.stopCount >= 1)

    // Leaving AR Desk re-opens while opted in, then severe thermal auto-pauses immediately
    controller.updateState(userOptedIn = true, isArDeskActive = false, isSevereThermal = false)
    assertTrue(controller.isRunning)
    controller.updateState(userOptedIn = true, isArDeskActive = false, isSevereThermal = true)
    assertFalse("Severe thermal must immediately stop front camera", controller.isRunning)
    assertFalse(backend.isSessionOpen)

    // Resume normal thermal & verify immediate synchronous ON_PAUSE teardown
    controller.updateState(userOptedIn = true, isArDeskActive = false, isSevereThermal = false)
    assertTrue(controller.isRunning)
    controller.onStateChanged(owner, Lifecycle.Event.ON_PAUSE)
    assertFalse("ON_PAUSE must synchronously stop front camera", controller.isRunning)
    assertFalse(backend.isSessionOpen)
  }

  @Test
  fun viewModel_enforcesDefaultOffArMutualExclusionThermalAutoPauseAndGestureReactions() = runTest(testDispatcher) {
    val app = createTestApp()
    val repo = DataRepository(app, CryptoManager(context = null), ioDispatcher = testDispatcher)
    val vm = MainScreenViewModel(app, repository = repo, ioDispatcher = testDispatcher)
    advanceUntilIdle()

    // 1. Strictly OFF by default
    assertFalse(vm.interactivePlay.state.value.frontCameraGestureMirrorEnabled)

    // 2. Enabling Gesture Mirror while in AR Desk Mode exits AR Desk automatically (mutual exclusion)
    vm.setEnvironmentPreset("AR Desk Mode")
    assertEquals("AR Desk Mode", vm.uiState.value.settings.environmentPreset)
    assertTrue(vm.interactivePlay.setFrontCameraGestureMirrorEnabled(true))
    assertTrue(vm.interactivePlay.state.value.frontCameraGestureMirrorEnabled)
    assertEquals("Studio Dark", vm.uiState.value.settings.environmentPreset)

    // 3. Turning ON AR Desk Mode automatically disables front-camera gesture mirror
    vm.setEnvironmentPreset("AR Desk Mode")
    assertFalse(vm.interactivePlay.state.value.frontCameraGestureMirrorEnabled)

    // 4. Severe thermal auto-pauses gesture mirror and blocks re-enabling until cooled
    vm.setEnvironmentPreset("Studio Dark")
    assertTrue(vm.interactivePlay.setFrontCameraGestureMirrorEnabled(true))
    vm.interactivePlay.onThermalTierChanged("severe")
    assertFalse(vm.interactivePlay.state.value.frontCameraGestureMirrorEnabled)
    assertTrue(vm.interactivePlay.state.value.isGestureMirrorPausedByThermal)
    assertFalse("Must refuse enabling gesture mirror during severe thermal", vm.interactivePlay.setFrontCameraGestureMirrorEnabled(true))

    // Cooling back to nominal clears thermal flag WITHOUT silently re-enabling camera
    vm.interactivePlay.onThermalTierChanged("nominal")
    assertFalse("Cooling down must NOT silently auto-restart front camera", vm.interactivePlay.state.value.frontCameraGestureMirrorEnabled)

    // 5. Detected gesture updates Miyuki gesture/emotion & awards Bond XP
    val xpBefore = vm.uiState.value.bondState.trustXp
    vm.interactivePlay.onGestureMirrorDetected(GestureMirrorDetection(GestureMirrorKind.PEACE, 0.92f, 5_000L))
    assertEquals("Peace", vm.uiState.value.activeGesture)
    assertEquals("happy", vm.uiState.value.activeEmotion)
    assertEquals(xpBefore + GestureMirrorKind.PEACE.bondXp, vm.uiState.value.bondState.trustXp)

    // 6. Backgrounding app stops gesture mirror & cancels AR walk
    assertTrue(vm.interactivePlay.setFrontCameraGestureMirrorEnabled(true))
    vm.onAppBackgrounded()
    assertFalse(vm.interactivePlay.state.value.frontCameraGestureMirrorEnabled)

    // 7. updateSettings switching into AR Desk Mode also enforces front-camera mutual exclusion
    assertTrue(vm.interactivePlay.setFrontCameraGestureMirrorEnabled(true))
    vm.updateSettings(vm.uiState.value.settings.copy(environmentPreset = "AR Desk Mode"))
    assertFalse(
      "updateSettings(AR Desk Mode) must disable front-camera gesture mirror",
      vm.interactivePlay.state.value.frontCameraGestureMirrorEnabled
    )

    // 8. Phase 3A handRight touch preserves interactive 2-bone IK without clobbering activeGesture to Wave
    vm.setGesture("Idle", 0f)
    vm.onAvatarTouched("handRight")
    assertEquals("handRight", vm.interactivePlay.state.value.lastTouchZone)
    assertEquals("happy", vm.uiState.value.activeEmotion)
    assertEquals("Idle", vm.uiState.value.activeGesture)
  }

  private class InMemoryPrefs : SharedPreferences {
    private val map = mutableMapOf<String, Any?>()
    override fun getAll(): MutableMap<String, *> = map.toMutableMap()
    override fun getString(key: String?, defValue: String?): String? = map[key] as? String ?: defValue
    @Suppress("UNCHECKED_CAST")
    override fun getStringSet(key: String?, defValues: MutableSet<String>?): MutableSet<String>? = map[key] as? MutableSet<String> ?: defValues
    override fun getInt(key: String?, defValue: Int): Int = map[key] as? Int ?: defValue
    override fun getLong(key: String?, defValue: Long): Long = map[key] as? Long ?: defValue
    override fun getFloat(key: String?, defValue: Float): Float = map[key] as? Float ?: defValue
    override fun getBoolean(key: String?, defValue: Boolean): Boolean = map[key] as? Boolean ?: defValue
    override fun contains(key: String?): Boolean = map.containsKey(key)
    override fun registerOnSharedPreferenceChangeListener(listener: SharedPreferences.OnSharedPreferenceChangeListener?) = Unit
    override fun unregisterOnSharedPreferenceChangeListener(listener: SharedPreferences.OnSharedPreferenceChangeListener?) = Unit
    override fun edit(): SharedPreferences.Editor = object : SharedPreferences.Editor {
      private val staged = mutableMapOf<String, Any?>()
      private val removed = mutableSetOf<String>()
      private var clear = false
      override fun putString(key: String?, value: String?) = apply { if (key != null) staged[key] = value }
      override fun putStringSet(key: String?, values: MutableSet<String>?) = apply { if (key != null) staged[key] = values }
      override fun putInt(key: String?, value: Int) = apply { if (key != null) staged[key] = value }
      override fun putLong(key: String?, value: Long) = apply { if (key != null) staged[key] = value }
      override fun putFloat(key: String?, value: Float) = apply { if (key != null) staged[key] = value }
      override fun putBoolean(key: String?, value: Boolean) = apply { if (key != null) staged[key] = value }
      override fun remove(key: String?) = apply { if (key != null) removed.add(key) }
      override fun clear() = apply { clear = true }
      override fun commit(): Boolean { apply(); return true }
      override fun apply() {
        if (clear) map.clear()
        removed.forEach { map.remove(it) }
        map.putAll(staged)
      }
    }
  }
}

package com.joyfulpascal.companion

import android.app.Application
import android.content.Context
import android.content.SharedPreferences
import com.joyfulpascal.companion.cinema.AndroidMediaCodecMvExporter
import com.joyfulpascal.companion.cinema.AndroidMvExportConfig
import com.joyfulpascal.companion.cinema.HdrPhotoBurstBlender
import com.joyfulpascal.companion.cinema.MediaCodecCapabilityProbe
import com.joyfulpascal.companion.cinema.ProbedCodecMatch
import com.joyfulpascal.companion.data.CinemaCameraKeyframe
import com.joyfulpascal.companion.data.CinemaCueEvent
import com.joyfulpascal.companion.data.CinemaStudioPrefsState
import com.joyfulpascal.companion.data.CinemaStudioStoreManager
import com.joyfulpascal.companion.data.CinemaTimelineEvaluator
import com.joyfulpascal.companion.data.CompanionSettings
import com.joyfulpascal.companion.data.CryptoManager
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.data.PhotoDiaryEntrySummary
import com.joyfulpascal.companion.ui.components.MiyukiBridgeScriptBuilder
import com.joyfulpascal.companion.ui.components.SnapshotCapturedPayload
import com.joyfulpascal.companion.ui.components.UnityCommandEnvelopeBuilder
import com.joyfulpascal.companion.ui.components.VrmViewportController
import com.joyfulpascal.companion.ui.main.CinemaStudioDelegate
import java.io.File
import java.security.MessageDigest
import java.util.concurrent.ConcurrentHashMap
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.boolean
import kotlinx.serialization.json.float
import kotlinx.serialization.json.int
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class U16CinemaMvPhoto2AndroidTest {

  private class InMemorySharedPreferences : SharedPreferences {
    private val map = ConcurrentHashMap<String, Any>()
    override fun getAll(): MutableMap<String, *> = HashMap(map)
    override fun getString(key: String?, defValue: String?): String? = (key?.let { map[it] } as? String) ?: defValue
    @Suppress("UNCHECKED_CAST")
    override fun getStringSet(key: String?, defValues: MutableSet<String>?): MutableSet<String>? =
      (key?.let { map[it] } as? MutableSet<String>) ?: defValues
    override fun getInt(key: String?, defValue: Int): Int = (key?.let { map[it] } as? Int) ?: defValue
    override fun getLong(key: String?, defValue: Long): Long = (key?.let { map[it] } as? Long) ?: defValue
    override fun getFloat(key: String?, defValue: Float): Float = (key?.let { map[it] } as? Float) ?: defValue
    override fun getBoolean(key: String?, defValue: Boolean): Boolean = (key?.let { map[it] } as? Boolean) ?: defValue
    override fun contains(key: String?): Boolean = key != null && map.containsKey(key)
    override fun registerOnSharedPreferenceChangeListener(listener: SharedPreferences.OnSharedPreferenceChangeListener?) = Unit
    override fun unregisterOnSharedPreferenceChangeListener(listener: SharedPreferences.OnSharedPreferenceChangeListener?) = Unit
    override fun edit(): SharedPreferences.Editor = object : SharedPreferences.Editor {
      private val pending = LinkedHashMap<String, Any?>()
      private var clearAll = false
      override fun putString(key: String?, value: String?) = apply { if (key != null) pending[key] = value }
      override fun putStringSet(key: String?, values: MutableSet<String>?) = apply { if (key != null) pending[key] = values }
      override fun putInt(key: String?, value: Int) = apply { if (key != null) pending[key] = value }
      override fun putLong(key: String?, value: Long) = apply { if (key != null) pending[key] = value }
      override fun putFloat(key: String?, value: Float) = apply { if (key != null) pending[key] = value }
      override fun putBoolean(key: String?, value: Boolean) = apply { if (key != null) pending[key] = value }
      override fun remove(key: String?) = apply { if (key != null) pending[key] = null }
      override fun clear() = apply { clearAll = true }
      override fun commit(): Boolean { apply(); return true }
      override fun apply() {
        if (clearAll) map.clear()
        for ((k, v) in pending) {
          if (v == null) map.remove(k) else map[k] = v
        }
      }
    }
  }

  private fun locateRepoRoot(): File {
    var cur: File? = File(".").absoluteFile
    while (cur != null) {
      if (File(cur, "tests/golden/u16_cinema_mv_photo2_vectors.json").isFile) return cur
      cur = cur.parentFile
    }
    error("Could not locate repo root from ${File(".").absolutePath}")
  }

  @Test
  fun goldenVectors_timelineSpline_activeCues_mertensFusion_andAspectCrop_matchExactly() {
    val root = locateRepoRoot()
    val doc = Json.parseToJsonElement(
      File(root, "tests/golden/u16_cinema_mv_photo2_vectors.json").readText(Charsets.UTF_8)
    ).jsonObject

    val tlObj = doc["timeline"]!!.jsonObject
    val kfs = tlObj["keyframes"]!!.jsonArray.map { elem ->
      val o = elem.jsonObject
      CinemaCameraKeyframe(
        keyframeId = o["keyframeId"]!!.jsonPrimitive.content,
        beat = o["beat"]!!.jsonPrimitive.float,
        position = o["position"]!!.jsonArray.map { it.jsonPrimitive.float },
        target = o["target"]!!.jsonArray.map { it.jsonPrimitive.float },
        fov = o["fov"]!!.jsonPrimitive.float,
        rollDeg = o["rollDeg"]!!.jsonPrimitive.float,
        bokehEnabled = o["bokehEnabled"]!!.jsonPrimitive.boolean,
        autoFocusEye = o["autoFocusEye"]!!.jsonPrimitive.boolean,
        focusDistance = o["focusDistance"]!!.jsonPrimitive.float,
        aperture = o["aperture"]!!.jsonPrimitive.float,
        focalLength = o["focalLength"]!!.jsonPrimitive.float,
        hardCut = o["hardCut"]!!.jsonPrimitive.boolean
      )
    }

    for (qElem in tlObj["queries"]!!.jsonArray) {
      val q = qElem.jsonObject
      val beat = q["beat"]!!.jsonPrimitive.float
      val exp = q["expected"]!!.jsonObject
      val sample = CinemaTimelineEvaluator.evaluateCamera(kfs, beat)
      assertEquals("chain@$beat", exp["shotChainIndex"]!!.jsonPrimitive.int, sample.shotChainIndex)
      assertEquals("hardCut@$beat", exp["isHardCutEntry"]!!.jsonPrimitive.boolean, sample.isHardCutEntry)
      val expPos = exp["position"]!!.jsonArray.map { it.jsonPrimitive.float }
      val expTgt = exp["target"]!!.jsonArray.map { it.jsonPrimitive.float }
      for (i in 0..2) {
        assertEquals("pos[$i]@$beat", expPos[i], sample.position[i], 1e-4f)
        assertEquals("tgt[$i]@$beat", expTgt[i], sample.target[i], 1e-4f)
      }
      assertEquals("fov@$beat", exp["fov"]!!.jsonPrimitive.float, sample.fov, 1e-4f)
      assertEquals("roll@$beat", exp["rollDeg"]!!.jsonPrimitive.float, sample.rollDeg, 1e-4f)
    }

    val cuesObj = doc["cues"]!!.jsonObject
    val cues = cuesObj["events"]!!.jsonArray.map { elem ->
      val o = elem.jsonObject
      CinemaCueEvent(
        cueId = o["cueId"]!!.jsonPrimitive.content,
        beat = o["beat"]!!.jsonPrimitive.float,
        durationBeats = o["durationBeats"]!!.jsonPrimitive.float,
        kind = o["kind"]!!.jsonPrimitive.content,
        payload = o["payload"]!!.jsonPrimitive.content,
        floatValue = o["floatValue"]!!.jsonPrimitive.float
      )
    }
    for (qElem in cuesObj["queries"]!!.jsonArray) {
      val q = qElem.jsonObject
      val beat = q["beat"]!!.jsonPrimitive.float
      val expKinds = q["expectedKinds"]!!.jsonObject.mapValues { it.value.jsonPrimitive.content }
      val actual = CinemaTimelineEvaluator.evaluateActiveCues(cues, beat).mapValues { it.value.payload }
      assertEquals("cues@$beat", expKinds, actual)
    }

    // Mertens HDR bracket fusion
    val mf = doc["mertensFusion"]!!.jsonObject
    val mw = mf["width"]!!.jsonPrimitive.int
    val mh = mf["height"]!!.jsonPrimitive.int
    val brackets = mf["brackets"]!!.jsonArray.map { frElem ->
      val pixels = frElem.jsonArray
      FloatArray(pixels.size * 3).also { arr ->
        for (i in pixels.indices) {
          val p = pixels[i].jsonArray
          arr[i * 3] = p[0].jsonPrimitive.float
          arr[i * 3 + 1] = p[1].jsonPrimitive.float
          arr[i * 3 + 2] = p[2].jsonPrimitive.float
        }
      }
    }
    val fused = HdrPhotoBurstBlender.fuseExposureBracketsFloatRgb(brackets, mw, mh)
    val expFused = mf["expectedFused"]!!.jsonArray
    for (i in expFused.indices) {
      val p = expFused[i].jsonArray
      for (c in 0..2) {
        assertEquals("mertens[$i][$c]", p[c].jsonPrimitive.float, fused[i * 3 + c], 1e-4f)
      }
    }

    // Aspect ratio center crop rects
    for (aElem in doc["aspectCropVectors"]!!.jsonArray) {
      val a = aElem.jsonObject
      val rect = HdrPhotoBurstBlender.computeAspectCropRect(
        a["srcWidth"]!!.jsonPrimitive.int,
        a["srcHeight"]!!.jsonPrimitive.int,
        a["preset"]!!.jsonPrimitive.content
      )
      val expR = a["expectedRect"]!!.jsonArray.map { it.jsonPrimitive.int }
      assertEquals(expR[0], rect.x)
      assertEquals(expR[1], rect.y)
      assertEquals(expR[2], rect.width)
      assertEquals(expR[3], rect.height)
    }
  }

  @Test
  fun mediaCodecFallbackChain_bridgeIsolation_andRepoGuardrails_intact() {
    // 1. Hardware AV1 10-bit HDR10 preferred when available
    val av1HdrProbe = object : MediaCodecCapabilityProbe {
      override fun findEncoder(mimeType: String, requireHdr10: Boolean): String? =
        if (mimeType == AndroidMediaCodecMvExporter.MIME_AV1) "c2.google.av1.encoder" else null
    }
    val exp1 = AndroidMediaCodecMvExporter(av1HdrProbe)
    val planAv1 = exp1.resolveEncoderPlan(AndroidMvExportConfig(3840, 2160, 60, "auto", hdr10Pq = true))
    assertEquals(AndroidMediaCodecMvExporter.MIME_AV1, planAv1.mimeType)
    assertTrue(planAv1.hdr10Enabled)
    assertEquals(AndroidMediaCodecMvExporter.COLOR_STANDARD_BT2020, planAv1.colorStandard)
    assertEquals(AndroidMediaCodecMvExporter.COLOR_TRANSFER_ST2084, planAv1.colorTransfer)

    // 2. Fallback to HEVC Main10 (preserving exact matched profile!) when AV1 unavailable, and H.264+HDR10 upgrades to HEVC 10-bit
    val hevcOnlyProbe = object : MediaCodecCapabilityProbe {
      override fun findEncoder(mimeType: String, requireHdr10: Boolean): String? =
        if (mimeType == AndroidMediaCodecMvExporter.MIME_HEVC) "c2.exynos.hevc.encoder" else null
      override fun findEncoderDetailed(mimeType: String, requireHdr10: Boolean): ProbedCodecMatch? =
        if (mimeType == AndroidMediaCodecMvExporter.MIME_HEVC) ProbedCodecMatch("c2.exynos.hevc.encoder", AndroidMediaCodecMvExporter.HEVC_MAIN10) else null
    }
    val exp2 = AndroidMediaCodecMvExporter(hevcOnlyProbe)
    val planHevc = exp2.resolveEncoderPlan(AndroidMvExportConfig(1920, 1080, 60, "h264", hdr10Pq = true))
    assertEquals(AndroidMediaCodecMvExporter.MIME_HEVC, planHevc.mimeType)
    assertTrue(planHevc.hdr10Enabled)
    assertEquals(AndroidMediaCodecMvExporter.HEVC_MAIN10, planHevc.profile)
    assertEquals(AndroidMediaCodecMvExporter.COLOR_FORMAT_YUV_P010, planHevc.colorFormat)

    // 3. Graceful SDR AVC fallback when no HDR10 encoder exists
    val sdrAvcProbe = object : MediaCodecCapabilityProbe {
      override fun findEncoder(mimeType: String, requireHdr10: Boolean): String? =
        if (!requireHdr10 && mimeType == AndroidMediaCodecMvExporter.MIME_AVC) "c2.android.avc.encoder" else null
    }
    val exp3 = AndroidMediaCodecMvExporter(sdrAvcProbe)
    val planFallback = exp3.resolveEncoderPlan(AndroidMvExportConfig(1920, 1080, 60, "auto", hdr10Pq = true))
    assertEquals(AndroidMediaCodecMvExporter.MIME_AVC, planFallback.mimeType)
    assertFalse(planFallback.hdr10Enabled)

    // 4. Bridge scripts target sibling window.MiyukiCinemaBridge (never CompanionBridge) + sanitize XSS
    val js = MiyukiBridgeScriptBuilder.buildEvaluateCinemaCamera("""{"beat":4,"fov":28}""")
    assertTrue(js.contains("window.MiyukiCinemaBridge"))
    assertFalse(js.contains("window.CompanionBridge"))
    val xss = MiyukiBridgeScriptBuilder.buildEvaluateCinemaCamera("""{"beat":4,"x":"<script>evil</script>"}""")
    assertFalse(xss.contains("<script>"))
    val env = UnityCommandEnvelopeBuilder.buildSetCinemaExposureBias(1.5f)
    assertTrue(env.contains("\"cmd\":\"setCinemaExposureBias\""))
    assertTrue(ViewerTestBundle.MODULE_ORDER.contains("cinemaStudio.js"))

    // 5. Protected DTO, ViewModel ceiling (< 1,350), and Android shiba_miyuki.vrm SHA-256 lock
    assertEquals(24, CompanionSettings::class.java.declaredFields.count { !it.isSynthetic && !java.lang.reflect.Modifier.isStatic(it.modifiers) })
    assertEquals(10, PhotoDiaryEntrySummary::class.java.declaredFields.count { !it.isSynthetic && !java.lang.reflect.Modifier.isStatic(it.modifiers) })
    val root = locateRepoRoot()
    val vmLines = File(root, "android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/main/MainScreenViewModel.kt").readLines().size
    assertTrue("MainScreenViewModel.kt ($vmLines lines) must stay < 1350", vmLines < 1350)

    val vrmFile = File(root, "android-companion-app/app/src/main/assets/models/shiba_miyuki.vrm")
    val sha = MessageDigest.getInstance("SHA-256").digest(vrmFile.readBytes()).joinToString("") { "%02X".format(it) }
    assertEquals("2E8F9167B3EE90798D320153CFCF7FF5BE99801754484D160BB50B8273D031FF", sha)

    // 6. Fail-closed CinemaStudioStoreManager refuses plaintext write when encryption fails
    val store = CinemaStudioStoreManager(
      prefs = InMemorySharedPreferences(),
      json = Json { encodeDefaults = true; ignoreUnknownKeys = true },
      cryptoManager = CryptoManager(null),
      repoLock = Any(),
      encryptFn = { null }
    )
    var threw = false
    try {
      store.saveState(CinemaStudioPrefsState(exportResolution = "4K60"))
    } catch (_: IllegalStateException) {
      threw = true
    }
    assertTrue("CinemaStudioStoreManager MUST fail-closed when encryption fails.", threw)

    // 7. CinemaStudioDelegate lifecycle: scrub, keyframe/cue edit, ASMR block, and pause cleanup
    val tempDir = File(System.getProperty("java.io.tmpdir"), "miyuki_u16_test_${System.nanoTime()}").apply { mkdirs() }
    val scope = CoroutineScope(SupervisorJob() + Dispatchers.Unconfined)
    try {
      val prefs = InMemorySharedPreferences()
      val ctx: Context = object : Application() {
        override fun getApplicationContext(): Context = this
        override fun getFilesDir(): File = tempDir
        override fun getSharedPreferences(name: String?, mode: Int): SharedPreferences = prefs
      }
      val repo = DataRepository(ctx, CryptoManager(context = null), ioDispatcher = Dispatchers.Unconfined)
      var asmrOn = false
      var refreshedEntries = 0
      var fusedEncodedCalls = 0
      val syntheticBrackets = listOf(
        Triple(IntArray(4) { 0xFF101010.toInt() }, 2, 2),
        Triple(IntArray(4) { 0xFF808080.toInt() }, 2, 2),
        Triple(IntArray(4) { 0xFFE8E8E8.toInt() }, 2, 2)
      )
      var decodeIdx = 0
      val delegate = CinemaStudioDelegate(
        scope = scope,
        ioDispatcher = Dispatchers.Unconfined,
        repository = repo,
        viewportController = VrmViewportController(),
        isBlockedByAsmr = { asmrOn },
        onPhotoDiaryRefreshed = { entries, _, _ -> refreshedEntries = entries.size },
        exporter = exp1,
        decodeImageToArgb = { syntheticBrackets[(decodeIdx++) % syntheticBrackets.size] },
        encodeArgbToJpeg = { _, _, _ -> fusedEncodedCalls++; byteArrayOf(0xFF.toByte(), 0xD8.toByte(), 0xFF.toByte(), 0xD9.toByte()) }
      )
      val initKf = delegate.state.value.prefs.activeTimeline.keyframes.size
      delegate.scrubBeat(4.0f)
      assertTrue(delegate.state.value.isPreviewActive)
      delegate.addKeyframeAtPlayhead(hardCut = true)
      assertEquals(initKf + 1, delegate.state.value.prefs.activeTimeline.keyframes.size)
      delegate.addQuickCueAtPlayhead("Wardrobe")
      assertEquals(1, delegate.state.value.prefs.activeTimeline.cues.size)
      delegate.toggleHdr10()
      assertTrue(delegate.state.value.prefs.exportHdr10)
      delegate.onHostPaused()
      assertFalse(delegate.state.value.isPreviewActive)

      // ASMR blocks HDR burst start
      asmrOn = true
      assertFalse(delegate.startHdrBurstCapture())

      // Real 3-EV bracket capture -> Mertens fusion -> encrypted Photo Diary save
      asmrOn = false
      assertTrue(delegate.startHdrBurstCapture())
      assertTrue(delegate.state.value.isCapturingHdrBurst)
      val fakePayload = SnapshotCapturedPayload(dataUrl = "data:image/jpeg;base64,AAAA", width = 2, height = 2, stage = "Studio Stage", emotion = "happy")
      assertTrue(delegate.consumeHdrBurstFrameIfActive(fakePayload))
      assertTrue(delegate.consumeHdrBurstFrameIfActive(fakePayload))
      assertTrue(delegate.consumeHdrBurstFrameIfActive(fakePayload))
      assertFalse(delegate.state.value.isCapturingHdrBurst)
      assertEquals(1, fusedEncodedCalls)
      assertEquals(1, refreshedEntries)
    } finally {
      scope.cancel()
      tempDir.deleteRecursively()
    }
  }
}

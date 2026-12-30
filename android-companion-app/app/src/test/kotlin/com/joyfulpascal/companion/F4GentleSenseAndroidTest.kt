package com.joyfulpascal.companion

import android.app.Application
import android.content.Context
import android.content.SharedPreferences
import com.joyfulpascal.companion.ai.GentleSensePreferences
import com.joyfulpascal.companion.ai.GentleSenseSensitivityProfile
import com.joyfulpascal.companion.ai.GentleSenseSolver
import com.joyfulpascal.companion.ai.GentleSenseTier
import com.joyfulpascal.companion.ai.GentleSenseVocalFeatureSample
import com.joyfulpascal.companion.data.CompanionSettings
import com.joyfulpascal.companion.data.CryptoManager
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.data.GentleSenseStoreManager
import com.joyfulpascal.companion.ui.components.StudioWorkspaceMode
import com.joyfulpascal.companion.ui.components.VrmViewportController
import com.joyfulpascal.companion.ui.main.MoodWeatherDelegate
import com.joyfulpascal.companion.ui.main.WellnessAndSafetyCoordinatorDelegate
import com.joyfulpascal.companion.voice.MiyukiSoundscapeEngine
import java.io.File
import java.util.concurrent.ConcurrentHashMap
import kotlin.math.PI
import kotlin.math.sin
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
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Test

class F4GentleSenseAndroidTest {
  private val json = Json { ignoreUnknownKeys = true; encodeDefaults = true }

  private class InMemoryPrefs : SharedPreferences {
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
      if (File(cur, "tests/golden/f4_gentle_sense_vectors.json").isFile) return cur
      cur = cur.parentFile
    }
    error("Could not locate repo root from ${File(".").absolutePath}")
  }

  private fun generateSine(sampleRate: Int, freqHz: Float, amplitude: Float, length: Int): FloatArray {
    return FloatArray(length) { i ->
      (amplitude * sin(2.0 * PI * freqHz * i / sampleRate)).toFloat()
    }
  }

  private fun generateSinePcm16Le(sampleRate: Int, freqHz: Float, amplitude: Float, length: Int): ByteArray {
    val bytes = ByteArray(length * 2)
    for (i in 0 until length) {
      val s = (amplitude * sin(2.0 * PI * freqHz * i / sampleRate) * 32767.0).toInt().coerceIn(-32768, 32767)
      bytes[i * 2] = (s and 0xFF).toByte()
      bytes[i * 2 + 1] = ((s shr 8) and 0xFF).toByte()
    }
    return bytes
  }

  @Test
  fun goldenVectors_pitchEstimation_andEvaluations_match1to1() {
    val root = locateRepoRoot()
    val doc = json.parseToJsonElement(
      File(root, "tests/golden/f4_gentle_sense_vectors.json").readText(Charsets.UTF_8)
    ).jsonObject

    // 1. Pitch estimation vectors
    for (v in doc["pitchEstimationVectors"]!!.jsonArray) {
      val obj = v.jsonObject
      val id = obj["id"]!!.jsonPrimitive.content
      val sr = obj["sampleRate"]!!.jsonPrimitive.int
      val freq = obj["frequencyHz"]!!.jsonPrimitive.float
      val amp = obj["amplitude"]!!.jsonPrimitive.float
      val len = obj["length"]!!.jsonPrimitive.int
      val pcm = generateSine(sr, freq, amp, len)
      val sample = GentleSenseSolver.analyzeVocalPcmFrame(pcm, 0, len, sr, 1000.0)
      val expVoiced = obj["expectedVoiced"]!!.jsonPrimitive.boolean
      assertEquals("voiced for $id", expVoiced, sample.isVoiced)
      if (expVoiced) {
        val lo = obj["expectedF0HzMin"]!!.jsonPrimitive.float
        val hi = obj["expectedF0HzMax"]!!.jsonPrimitive.float
        assertTrue("f0=${sample.f0Hz} out of [$lo,$hi] for $id", sample.f0Hz in lo..hi)
      }
    }

    // 2. Evaluation vectors
    for (v in doc["evaluationVectors"]!!.jsonArray) {
      val obj = v.jsonObject
      val id = obj["id"]!!.jsonPrimitive.content
      val pObj = obj["preferences"]!!.jsonObject
      val prefs = GentleSensePreferences(
        masterOptIn = pObj["masterOptIn"]!!.jsonPrimitive.boolean,
        vocalProsodyEnabled = pObj["vocalProsodyEnabled"]!!.jsonPrimitive.boolean,
        cadenceTimestampsEnabled = pObj["cadenceTimestampsEnabled"]!!.jsonPrimitive.boolean,
        feedMoodWeatherEnabled = pObj["feedMoodWeatherEnabled"]!!.jsonPrimitive.boolean,
        gentleBreakNudgesEnabled = pObj["gentleBreakNudgesEnabled"]!!.jsonPrimitive.boolean,
        sensitivityProfile = pObj["sensitivityProfile"]!!.jsonPrimitive.content,
        nudgeCooldownMinutes = pObj["nudgeCooldownMinutes"]!!.jsonPrimitive.int
      )

      val f0s = obj["vocalF0Hz"]!!.jsonArray
      val rmss = obj["vocalRms01"]!!.jsonArray
      val vocal = List(f0s.size) { i ->
        GentleSenseVocalFeatureSample(1000.0 + i * 0.5, f0s[i].jsonPrimitive.float, rmss[i].jsonPrimitive.float, true)
      }
      val cad = obj["cadenceIntervalsSec"]!!.jsonArray.map { it.jsonPrimitive.float }

      val eval = GentleSenseSolver.evaluate(
        prefs = prefs,
        activeVocal = vocal,
        activeCadenceIntervalsSec = cad,
        continuousSessionMinutes = obj["continuousSessionMinutes"]!!.jsonPrimitive.float,
        localHour = obj["localHour"]!!.jsonPrimitive.int,
        nowEpochSec = 1020.0,
        lastNudgeEpochSec = 0.0,
        isAsmrActive = obj["isAsmrActive"]!!.jsonPrimitive.boolean,
        isFullscreenDndActive = obj["isFullscreenDndActive"]!!.jsonPrimitive.boolean
      )

      assertEquals("tier for $id", obj["expectedTier"]!!.jsonPrimitive.content, eval.tier.wire)
      assertEquals("suggestBreak for $id", obj["expectedSuggestBreak"]!!.jsonPrimitive.boolean, eval.shouldSuggestGentleBreak)
      assertTrue(eval.warmthTintR in 0.82f..1.18f)
      assertTrue(eval.warmthTintG in 0.82f..1.18f)
      assertTrue(eval.warmthTintB in 0.82f..1.18f)
      obj["expectedRelaxationIndex01"]?.jsonPrimitive?.float?.let { expRel ->
        assertEquals("relaxation for $id", expRel, eval.relaxationIndex01, 1e-4f)
      }
      obj["expectedFatigueMin"]?.jsonPrimitive?.float?.let { minF ->
        assertTrue("fatigue=${eval.fatigueScore01} < $minF for $id", eval.fatigueScore01 >= minF)
      }
      obj["expectedFatigueMax"]?.jsonPrimitive?.float?.let { maxF ->
        assertTrue("fatigue=${eval.fatigueScore01} > $maxF for $id", eval.fatigueScore01 <= maxF)
      }
    }
  }

  @Test
  fun storeManager_isFailClosed_andDelegateWiresIntoMoodWeatherAndPurgesRam() {
    val prefs = InMemoryPrefs()
    val crypto = CryptoManager(context = null)
    val mgr = GentleSenseStoreManager(prefs, json, crypto, Any())

    val saved = mgr.savePreferences(GentleSensePreferences(masterOptIn = true, sensitivityProfile = GentleSenseSensitivityProfile.WideCadence.wire))
    assertTrue(saved.masterOptIn)
    val raw = prefs.getString(GentleSenseStoreManager.KEY_GENTLE_SENSE_PREFS, null)
    assertNotNull(raw)
    assertTrue(crypto.isEncrypted(raw!!))
    val reloaded = mgr.loadPreferences()
    assertTrue(reloaded.masterOptIn)
    assertEquals(GentleSenseSensitivityProfile.WideCadence.wire, reloaded.sensitivityProfile)

    // Fail-closed encryption failure refuses plaintext write
    val failMgr = GentleSenseStoreManager(prefs, json, crypto, Any(), encryptFn = { null })
    try {
      failMgr.savePreferences(saved)
      fail("Expected IllegalStateException on fail-closed encrypt failure")
    } catch (expected: IllegalStateException) {
      assertTrue(expected.message!!.contains("Fail-closed"))
    }

    // Coordinator + GentleSenseDelegate wired into MoodWeatherDelegate
    val tempDir = File(System.getProperty("java.io.tmpdir"), "miyuki_f4_coord_${System.nanoTime()}").apply { mkdirs() }
    val scope = CoroutineScope(SupervisorJob() + Dispatchers.Unconfined)
    try {
      val repoPrefs = InMemoryPrefs()
      val ctx: Context = object : Application() {
        override fun getApplicationContext(): Context = this
        override fun getFilesDir(): File = tempDir
        override fun getSharedPreferences(name: String?, mode: Int): SharedPreferences = repoPrefs
      }
      val repo = DataRepository(ctx, CryptoManager(context = null), ioDispatcher = Dispatchers.Unconfined)
      val viewport = VrmViewportController()
      val soundscape = MiyukiSoundscapeEngine(scope = scope, onSettingsPersist = {})
      val moodWeather = MoodWeatherDelegate(scope, Dispatchers.Unconfined, repo, viewport, soundscape, onStatusBanner = {})
      val banners = mutableListOf<String>()
      var asmrActive = false
      val coordinator = WellnessAndSafetyCoordinatorDelegate(
        scope = scope,
        ioDispatcher = Dispatchers.Unconfined,
        repository = repo,
        onStatusBanner = { banners.add(it) },
        moodWeather = moodWeather,
        isAsmrActiveProvider = { asmrActive }
      )

      // Defaults OFF -> -1f sentinel
      assertFalse(coordinator.gentleSense.isAvailable)
      assertEquals(-1f, coordinator.gentleSense.tryGetRelaxationIndex01(), 1e-4f)

      // High sample-rate (48 kHz) PCM16 with leading silence still detects voiced F0 cleanly
      val leadingSilence = ByteArray(1920 * 2) // 40 ms silence at 48 kHz
      val tone48k = generateSinePcm16Le(48000, 260f, 0.25f, 1920)
      val combined48k = leadingSilence + tone48k
      val hiResSample = GentleSenseSolver.analyzePcm16LeBytes(combined48k, 48000, 1000.0)
      assertTrue("Expected voiced 48 kHz sample", hiResSample.isVoiced)
      assertTrue("Expected ~260 Hz at 48 kHz, got ${hiResSample.f0Hz}", hiResSample.f0Hz in 248f..272f)

      // Enable opt-in & feed monotone PCM16 bytes + erratic timestamps
      coordinator.gentleSense.setMasterOptIn(true)
      val pcm16 = generateSinePcm16Le(16000, 180f, 0.04f, 640)
      for (i in 0 until 6) {
        coordinator.gentleSense.recordVocalPcm16Buffer(pcm16, 16000, epochSecOverride = 1000.0 + i * 0.5)
      }
      // 10-30 Hz RMS fallback ticks must NOT flood or evict recent PCM16 F0 frames
      val vocalCountBeforeRms = coordinator.gentleSense.state.value.ramVocalCount
      for (i in 0 until 20) {
        coordinator.gentleSense.recordVocalRmsSample(0.35f, isListening = true, epochSecOverride = 1003.0 + i * 0.05)
      }
      assertEquals(vocalCountBeforeRms, coordinator.gentleSense.state.value.ramVocalCount)

      val erratic = doubleArrayOf(1000.0, 1000.14, 1003.1, 1003.24, 1006.8, 1006.95, 1010.2, 1010.35)
      for (ts in erratic) coordinator.gentleSense.recordInteractionTimestamp(ts)

      val eval = coordinator.gentleSense.evaluateNow(
        localHourOverride = 1,
        continuousSessionMinutesOverride = 95f,
        nowEpochSecOverride = 1011.0
      )
      assertEquals(GentleSenseTier.RestRecommended, eval.tier)
      assertTrue(coordinator.gentleSense.isAvailable)
      assertTrue(coordinator.gentleSense.tryGetRelaxationIndex01() in 0f..0.35f)

      // Calibration REFUSES fatigued RestRecommended state so baseline is never poisoned
      assertFalse(coordinator.gentleSense.calibrateBaselineFromCurrentRam(nowEpochSecOverride = 1011.0))

      // ASMR active gates vocal taps cleanly
      asmrActive = true
      val beforeAsmrVocal = coordinator.gentleSense.state.value.ramVocalCount
      coordinator.gentleSense.recordVocalPcm16Buffer(pcm16, 16000, epochSecOverride = 1012.0)
      assertEquals(beforeAsmrVocal, coordinator.gentleSense.state.value.ramVocalCount)
      asmrActive = false

      // Per-signal kill switches immediately purge ONLY their own RAM ring buffer
      coordinator.gentleSense.setVocalProsodyEnabled(false)
      assertEquals(0, coordinator.gentleSense.state.value.ramVocalCount)
      assertTrue(coordinator.gentleSense.state.value.ramCadenceCount > 0)
      coordinator.gentleSense.setCadenceTimestampsEnabled(false)
      assertEquals(0, coordinator.gentleSense.state.value.ramCadenceCount)
      coordinator.gentleSense.setVocalProsodyEnabled(true)
      coordinator.gentleSense.setCadenceTimestampsEnabled(true)

      // Fresh expressive voice + steady cadence calibrates baseline cleanly
      val expressiveFreqs = floatArrayOf(165f, 235f, 190f, 260f, 175f, 245f)
      for (i in expressiveFreqs.indices) {
        val tone = generateSinePcm16Le(16000, expressiveFreqs[i], 0.22f, 640)
        coordinator.gentleSense.recordVocalPcm16Buffer(tone, 16000, epochSecOverride = 2000.0 + i * 0.5)
      }
      for (i in 0 until 8) {
        coordinator.gentleSense.recordInteractionTimestamp(2000.0 + i * 0.25)
      }
      assertTrue(coordinator.gentleSense.calibrateBaselineFromCurrentRam(nowEpochSecOverride = 2004.0))

      // Backgrounding unconditionally purges opted-in RAM buffers
      coordinator.onHostPaused()
      assertEquals(0, coordinator.gentleSense.state.value.ramVocalCount)
      assertEquals(0, coordinator.gentleSense.state.value.ramCadenceCount)
      assertEquals(-1f, coordinator.gentleSense.tryGetRelaxationIndex01(), 1e-4f)
      coordinator.cancelJobs()
    } finally {
      scope.cancel()
      tempDir.deleteRecursively()
    }
  }

  @Test
  fun androidArchitectureContracts_remainIntact() {
    val root = locateRepoRoot()
    assertEquals(24, CompanionSettings.serializer().descriptor.elementsCount)
    assertEquals(9, StudioWorkspaceMode.entries.sumOf { it.tabs.size })
    val vmFile = File(root, "android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/main/MainScreenViewModel.kt")
    val lineCount = vmFile.readLines(Charsets.UTF_8).size
    assertTrue("MainScreenViewModel.kt must stay < 1350 lines (was $lineCount)", lineCount < 1350)
  }
}

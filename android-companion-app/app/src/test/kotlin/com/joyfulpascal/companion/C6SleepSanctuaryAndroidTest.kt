package com.joyfulpascal.companion

import android.app.Application
import android.content.Context
import android.content.SharedPreferences
import com.joyfulpascal.companion.ai.LanternGuardrailsPreferences
import com.joyfulpascal.companion.ai.LanternGuardrailsSolver
import com.joyfulpascal.companion.ai.SleepBioSignalSample
import com.joyfulpascal.companion.ai.SleepBioSourceKind
import com.joyfulpascal.companion.ai.SleepBreathPreset
import com.joyfulpascal.companion.ai.SleepSanctuaryPreferences
import com.joyfulpascal.companion.ai.SleepSanctuarySolver
import com.joyfulpascal.companion.ai.SleepSanctuaryStage
import com.joyfulpascal.companion.data.CompanionSettings
import com.joyfulpascal.companion.data.CryptoManager
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.data.SleepSanctuaryStoreManager
import com.joyfulpascal.companion.data.SoundscapeSettings
import com.joyfulpascal.companion.ui.components.MiyukiBridgeScriptBuilder
import com.joyfulpascal.companion.ui.components.StudioWorkspaceMode
import com.joyfulpascal.companion.ui.components.UnityCommandEnvelopeBuilder
import com.joyfulpascal.companion.ui.main.WellnessAndSafetyCoordinatorDelegate
import com.joyfulpascal.companion.voice.MiyukiSoundscapeEngine
import com.joyfulpascal.companion.voice.SleepBiometricProvider
import com.joyfulpascal.companion.voice.SleepSanctuaryAudioProfile
import com.joyfulpascal.companion.voice.SoundscapePcmSynthesizer
import java.io.File
import java.util.concurrent.ConcurrentHashMap
import kotlin.math.PI
import kotlin.math.abs
import kotlin.math.sin
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.boolean
import kotlinx.serialization.json.float
import kotlinx.serialization.json.int
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.long
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Test

class C6SleepSanctuaryAndroidTest {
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
      if (File(cur, "tests/golden/c6_sleep_sanctuary_vectors.json").isFile) return cur
      cur = cur.parentFile
    }
    error("Could not locate repo root from ${File(".").absolutePath}")
  }

  @Test
  fun goldenVectors_presetsAdaptiveFadeTimelineAndRateLimits_match1to1() {
    val root = locateRepoRoot()
    val doc = json.parseToJsonElement(
      File(root, "tests/golden/c6_sleep_sanctuary_vectors.json").readText(Charsets.UTF_8)
    ).jsonObject

    doc["presetHzCases"]!!.jsonArray.forEach { el ->
      val c = el.jsonObject
      val preset = SleepBreathPreset.valueOf(c["preset"]!!.jsonPrimitive.content)
      val expected = c["expectedHz"]!!.jsonPrimitive.float
      val tol = c["tolerance"]!!.jsonPrimitive.float
      assertEquals(expected, SleepSanctuarySolver.resolvePresetBaseHz(preset), tol)
    }

    doc["adaptiveBioSyncCases"]!!.jsonArray.forEach { el ->
      val c = el.jsonObject
      val relax = c["relaxationIndex01"]!!.jsonPrimitive.float
      val measured = c["measuredBreathHz"]!!.jsonPrimitive.float
      val expected = c["expectedHz"]!!.jsonPrimitive.float
      val tol = c["tolerance"]!!.jsonPrimitive.float
      val got = SleepSanctuarySolver.computeAdaptiveBreathRateHz(relax, measured)
      assertEquals("Case ${c["id"]}", expected, got, tol)
    }

    doc["exponentialFadeCases"]!!.jsonArray.forEach { el ->
      val c = el.jsonObject
      val progress = c["progress01"]!!.jsonPrimitive.float
      val expected = c["expectedGain"]!!.jsonPrimitive.float
      val tol = c["tolerance"]!!.jsonPrimitive.float
      assertEquals(expected, SleepSanctuarySolver.computeExponentialFadeGain(progress), tol)
    }

    doc["stageTimelineCases"]!!.jsonArray.forEach { el ->
      val c = el.jsonObject
      val prefs = SleepSanctuaryPreferences(
        timerMinutes = c["timerMinutes"]!!.jsonPrimitive.int,
        fadeOutMinutes = c["fadeOutMinutes"]!!.jsonPrimitive.int,
        softenNightLamp = true
      )
      val eval = SleepSanctuarySolver.evaluate(
        prefs = prefs,
        isActive = c["isActive"]!!.jsonPrimitive.boolean,
        elapsedSeconds = c["elapsedSeconds"]!!.jsonPrimitive.float,
        forceFadeNow = c["forceFadeNow"]!!.jsonPrimitive.boolean,
        fadeStartElapsedSec = 0f,
        bioSample = SleepBioSignalSample.UNAVAILABLE,
        nowEpochSec = 1_767_100_000.0,
        breathCyclePhase01 = 0.2f
      )
      assertEquals(SleepSanctuaryStage.valueOf(c["expectedStage"]!!.jsonPrimitive.content), eval.stage)
      val minG = c["expectedAudioGainMin"]!!.jsonPrimitive.float
      val maxG = c["expectedAudioGainMax"]!!.jsonPrimitive.float
      assertTrue(eval.audioFadeGain01 in minG..maxG)
      assertEquals(c["expectedAsmrLock"]!!.jsonPrimitive.boolean, eval.shouldLockAsmrPose)
      assertTrue(eval.shouldMuteEndChime)
      assertTrue(eval.warmthTintR in 0.82f..1.18f)
      assertTrue(eval.warmthTintG in 0.82f..1.18f)
      assertTrue(eval.warmthTintB in 0.82f..1.18f)
    }

    doc["ambientHearthRateLimitCases"]!!.jsonArray.forEach { el ->
      val c = el.jsonObject
      val allowed = SleepSanctuarySolver.shouldAllowAmbientHearthUpdate(
        c["lastUpdateMs"]!!.jsonPrimitive.long,
        c["nowMs"]!!.jsonPrimitive.long
      )
      assertEquals(c["expectedAllowed"]!!.jsonPrimitive.boolean, allowed)
    }

    doc["hrvNormalizationCases"]!!.jsonArray.forEach { el ->
      val c = el.jsonObject
      val got = SleepSanctuarySolver.normalizeHrvAndHrToRelaxationScalar(
        c["rmssdMs"]!!.jsonPrimitive.float,
        c["heartRateBpm"]!!.jsonPrimitive.float
      )
      assertTrue(got in c["expectedMin"]!!.jsonPrimitive.float..c["expectedMax"]!!.jsonPrimitive.float)
    }
  }

  @Test
  fun nonMedicalNotice_passesLanternF5Audit_andStoreIsFailClosedPreferencesOnly() {
    val audit = LanternGuardrailsSolver.auditCompanionReply(
      SleepSanctuarySolver.NON_MEDICAL_WELLNESS_NOTICE,
      LanternGuardrailsPreferences().sanitized()
    )
    assertFalse(audit.wasModified)
    assertTrue(SleepSanctuarySolver.NON_MEDICAL_WELLNESS_NOTICE.contains("not a medical device"))

    val prefs = InMemoryPrefs()
    val crypto = CryptoManager()
    val mgr = SleepSanctuaryStoreManager(
      prefs = prefs,
      json = json,
      cryptoManager = crypto,
      repoLock = Any(),
      encryptFn = { "ENC:$it" },
      decryptFn = { raw -> if (raw.startsWith("ENC:")) raw.removePrefix("ENC:") else null }
    )
    val saved = mgr.savePreferences(SleepSanctuaryPreferences(preset = SleepBreathPreset.Relaxed478, timerMinutes = 45))
    assertEquals(SleepBreathPreset.Relaxed478, saved.preset)
    assertEquals(45, saved.timerMinutes)

    val rawStored = prefs.getString(SleepSanctuaryStoreManager.KEY_SLEEP_SANCTUARY_PREFS, null)
    assertNotNull(rawStored)
    assertFalse(rawStored!!.contains("rmssd"))
    assertFalse(rawStored.contains("heartRate"))
    assertFalse(rawStored.contains("relaxation"))

    // Fail-closed: refusing plaintext write if encryption fails
    val failingMgr = SleepSanctuaryStoreManager(
      prefs = InMemoryPrefs(),
      json = json,
      cryptoManager = crypto,
      repoLock = Any(),
      encryptFn = { null },
      decryptFn = { null }
    )
    try {
      failingMgr.savePreferences(SleepSanctuaryPreferences())
      fail("Expected fail-closed IllegalStateException on null encryptFn.")
    } catch (_: IllegalStateException) {
      // expected
    }
  }

  @Test
  fun soundscapeSynthesizer_sleepPinkBed_andZeroSilenceFade_workNonDestructively() {
    val settings = SoundscapeSettings(isPlaying = true, masterVolume = 0.55f, rainVolume = 0.25f)
    val activeBuf = ShortArray(1024)
    SoundscapePcmSynthesizer.synthesizeFrame(
      outSamples = activeBuf,
      settings = settings,
      targetDucking = false,
      state = SoundscapePcmSynthesizer.SynthState(),
      immediateDuck = true,
      sleepProfile = SleepSanctuaryAudioProfile(isActive = true, lullabyWarmth01 = 0.7f, pinkSleepBed01 = 0.4f, sleepFadeGain01 = 1.0f)
    )
    val activePeak = activeBuf.maxOf { abs(it.toInt()) }
    assertTrue("Expected audible sleep mix at fade=1.0, got peak=$activePeak", activePeak > 200)

    val silentBuf = ShortArray(1024)
    SoundscapePcmSynthesizer.synthesizeFrame(
      outSamples = silentBuf,
      settings = settings,
      targetDucking = false,
      state = SoundscapePcmSynthesizer.SynthState(),
      immediateDuck = true,
      sleepProfile = SleepSanctuaryAudioProfile(isActive = true, lullabyWarmth01 = 0.7f, pinkSleepBed01 = 0.4f, sleepFadeGain01 = 0.0f)
    )
    val silentPeak = silentBuf.maxOf { abs(it.toInt()) }
    assertEquals("SilentSleep (fade=0.0) must output true 0 silence with zero chimes", 0, silentPeak)
  }

  @Test
  fun rmsBreathEstimator_andCoordinatorLifecycle_andBridges_respectInvariants() {
    // Verify pure RMS envelope estimator detects 0.125 Hz (8 s period) breath cadence
    val rms = FloatArray(64) { i ->
      val t = i * 0.25f
      (0.08f + 0.07f * sin(2.0 * PI * 0.125 * t).toFloat()).coerceAtLeast(0.01f)
    }
    val est = SleepSanctuarySolver.estimateBreathCadenceFromRmsEnvelope(rms, rms.size, 0.25f)
    assertNotNull(est)
    assertEquals(0.125f, est!!.breathRateHz, 0.025f)

    // Verify WebGL2 sibling bridge + Unity Mobile UaaL envelope scripts
    val webJs = MiyukiBridgeScriptBuilder.buildSetSleepSanctuaryState(
      """{"active":true,"breathRateHz":0.0917,"tintR":0.98,"tintG":0.90,"tintB":0.84,"warmthActive":true,"stage":"BreathEntrainment"}"""
    )
    assertTrue(webJs.contains("window.MiyukiSleepSanctuaryBridge"))
    assertFalse(webJs.contains("window.CompanionBridge"))

    val xssAttempt = MiyukiBridgeScriptBuilder.sanitizeSleepSanctuaryStateJson("""{"active":true,"stage":"<script>"}""")
    assertFalse(xssAttempt.contains("<script>"))

    val uaalEnv = UnityCommandEnvelopeBuilder.buildSetSleepSanctuaryState(
      """{"active":true,"breathRateHz":0.0917,"stage":"Settling"}"""
    )
    assertTrue(uaalEnv.contains("\"cmd\":\"setSleepSanctuaryState\""))

    // Verify locked contracts unchanged
    val settingsJson = json.parseToJsonElement(json.encodeToString(CompanionSettings())).jsonObject
    assertEquals(24, settingsJson.size)
    assertEquals(9, StudioWorkspaceMode.entries.sumOf { it.tabs.size })

    // Verify SleepSanctuaryDelegate lifecycle & RAM purge inside coordinator
    val tempDir = File(System.getProperty("java.io.tmpdir"), "miyuki_c6_coord_${System.nanoTime()}").apply { mkdirs() }
    val scope = CoroutineScope(SupervisorJob() + Dispatchers.Unconfined)
    try {
      val repoPrefs = InMemoryPrefs()
      val ctx: Context = object : Application() {
        override fun getApplicationContext(): Context = this
        override fun getFilesDir(): File = tempDir
        override fun getSharedPreferences(name: String?, mode: Int): SharedPreferences = repoPrefs
      }
      val repo = DataRepository(ctx, CryptoManager(context = null), ioDispatcher = Dispatchers.Unconfined)
      val soundscape = MiyukiSoundscapeEngine(scope = scope, onSettingsPersist = {})
      val requestedActivities = mutableListOf<String>()
      val viewportPayloads = mutableListOf<String>()
      var bioProviderClosed = false
      val fakeBio = object : SleepBiometricProvider {
        override val isPlatformHealthConnectSupported: Boolean = true
        override fun hasHealthConnectPermissions(): Boolean = true
        override suspend fun readLatestEphemeralRelaxationSample(): SleepBioSignalSample =
          SleepBioSignalSample(SleepBioSourceKind.HealthConnectHrv, 0.85f, 0f, System.currentTimeMillis() / 1000.0)
        override fun close() { bioProviderClosed = true }
      }
      // Verify fail-closed freshness & non-finite sanitization on SleepBioSignalSample and RMS estimator
      assertFalse(SleepBioSignalSample(SleepBioSourceKind.LanHrvScalar, 0.8f, 0f, 0.0).isFresh(1_767_100_000.0))
      assertEquals(1.0f, SleepBioSignalSample(SleepBioSourceKind.LanHrvScalar, 5.0f, Float.POSITIVE_INFINITY, 100.0).sanitizedRelaxation01, 1e-5f)
      assertEquals(0f, SleepBioSignalSample(SleepBioSourceKind.LanHrvScalar, 5.0f, Float.POSITIVE_INFINITY, 100.0).sanitizedMeasuredBreathHz, 1e-5f)
      val nanInfRms = FloatArray(32) { i -> if (i % 7 == 0) Float.POSITIVE_INFINITY else 0.01f }
      assertEquals(null, SleepSanctuarySolver.estimateBreathCadenceFromRmsEnvelope(nanInfRms, nanInfRms.size, 0.25f))

      val coord = WellnessAndSafetyCoordinatorDelegate(
        scope = scope,
        ioDispatcher = Dispatchers.Unconfined,
        repository = repo,
        onStatusBanner = {},
        soundscapeEngine = soundscape,
        onRequestActivity = { requestedActivities.add(it) },
        onSleepSanctuaryViewportJson = { viewportPayloads.add(it) },
        sleepBiometricProvider = fakeBio
      )

      coord.sleepSanctuary.setAllowMicPacedBreathing(true)
      coord.sleepSanctuary.startSanctuary(SleepBreathPreset.Coherent55, 15)
      assertTrue(coord.sleepSanctuary.state.value.isActive)
      assertEquals("AsmrHeadRest", requestedActivities.last())
      assertTrue(viewportPayloads.last().contains("\"active\":true"))

      // Trigger Fade Now and step into SilentSleep
      coord.sleepSanctuary.triggerFadeNow()
      coord.sleepSanctuary.stepForTest(400f)
      assertEquals(SleepSanctuaryStage.SilentSleep, coord.sleepSanctuary.state.value.evaluation.stage)
      assertEquals(0f, coord.sleepSanctuary.state.value.evaluation.audioFadeGain01, 1e-5f)

      // Host pause purges RAM buffers unconditionally
      coord.onHostPaused()
      assertEquals(0, coord.sleepSanctuary.state.value.bufferedRmsSamples)

      // Stop restores activity and clears viewport state
      coord.sleepSanctuary.stopSanctuary(restorePreviousActivity = true)
      assertFalse(coord.sleepSanctuary.state.value.isActive)
      assertTrue(viewportPayloads.last().contains("\"active\":false"))
      coord.cancelJobs()
      assertTrue("SleepBiometricProvider.close() must be invoked on cancelJobs()", bioProviderClosed)
      soundscape.shutdown()
    } finally {
      scope.cancel()
      tempDir.deleteRecursively()
    }
  }
}

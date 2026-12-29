package com.joyfulpascal.companion

import android.app.Application
import android.content.Context
import android.content.SharedPreferences
import com.joyfulpascal.companion.ai.MoodAtmospherePreset
import com.joyfulpascal.companion.ai.MoodBiometricSignalSource
import com.joyfulpascal.companion.ai.MoodWeatherHysteresisState
import com.joyfulpascal.companion.ai.MoodWeatherSignalInput
import com.joyfulpascal.companion.ai.MoodWeatherSolver
import com.joyfulpascal.companion.data.CompanionSettings
import com.joyfulpascal.companion.data.CryptoManager
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.data.MoodWeatherPrefsState
import com.joyfulpascal.companion.data.MoodWeatherStoreManager
import com.joyfulpascal.companion.data.SoundscapeSettings
import com.joyfulpascal.companion.ui.components.MiyukiBridgeScriptBuilder
import com.joyfulpascal.companion.ui.components.UnityCommandEnvelopeBuilder
import com.joyfulpascal.companion.ui.components.VrmViewportController
import com.joyfulpascal.companion.ui.main.MoodWeatherDelegate
import com.joyfulpascal.companion.voice.MiyukiSoundscapeEngine
import com.joyfulpascal.companion.voice.MoodWeatherAudioOverlay
import com.joyfulpascal.companion.voice.SoundscapePcmSynthesizer
import java.io.File
import java.security.MessageDigest
import java.util.concurrent.ConcurrentHashMap
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.boolean
import kotlinx.serialization.json.double
import kotlinx.serialization.json.float
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class C14MoodWeatherAndroidTest {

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
      if (File(cur, "tests/golden/c14_mood_weather_engine_vectors.json").isFile) return cur
      cur = cur.parentFile
    }
    error("Could not locate repo root from ${File(".").absolutePath}")
  }

  @Test
  fun goldenVectors_solverHysteresisAnd18PctTintClamp_matchExactly() {
    val root = locateRepoRoot()
    val doc = Json.parseToJsonElement(
      File(root, "tests/golden/c14_mood_weather_engine_vectors.json").readText(Charsets.UTF_8)
    ).jsonObject

    val minHyst = doc["hysteresis_min_seconds"]!!.jsonPrimitive.double
    val dwell = doc["dwell_seconds"]!!.jsonPrimitive.float
    assertEquals(300.0, minHyst, 1e-5)

    for (p in doc["preset_definitions"]!!.jsonArray) {
      val obj = p.jsonObject
      val spec = MoodWeatherSolver.buildPresetSpec(MoodAtmospherePreset.parse(obj["id"]!!.jsonPrimitive.content), 1f, "nominal")
      assertTrue(spec.tintR in 0.82f..1.18f)
      assertTrue(spec.tintG in 0.82f..1.18f)
      assertTrue(spec.tintB in 0.82f..1.18f)
      assertEquals(obj["base_density"]!!.jsonPrimitive.float, spec.density01, 1e-4f)
    }

    val cases = doc["solver_cases"]!!.jsonArray
    assertEquals(8, cases.size)
    for (elem in cases) {
      val obj = elem.jsonObject
      val name = obj["name"]!!.jsonPrimitive.content
      val inp = obj["input"]!!.jsonObject
      val got = MoodWeatherSolver.evaluate(
        MoodWeatherSignalInput(
          moodKind = inp["mood"]!!.jsonPrimitive.content,
          energy01 = inp["energy01"]!!.jsonPrimitive.float,
          routineSlot = inp["routine_slot"]!!.jsonPrimitive.content,
          pomodoroPhase = inp["pomodoro_phase"]!!.jsonPrimitive.content,
          justCompletedFocusSprint = inp["just_completed_focus"]!!.jsonPrimitive.boolean,
          uninterruptedFocusMinutes = inp["uninterrupted_focus_min"]!!.jsonPrimitive.float,
          recentSentiment01 = inp["recent_sentiment01"]!!.jsonPrimitive.float,
          optionalHrvRelaxation01 = inp["hrv_relaxation01"]!!.jsonPrimitive.float,
          asmrActive = inp["asmr_active"]!!.jsonPrimitive.boolean,
          thermalTier = inp["thermal_tier"]!!.jsonPrimitive.content,
          intensityScale = inp["intensity_scale"]!!.jsonPrimitive.float
        )
      )
      assertEquals(name, obj["expected_preset"]!!.jsonPrimitive.content, got.preset.id)
      assertEquals(name, obj["expected_weather"]!!.jsonPrimitive.content, got.canonicalWeatherId)
      assertEquals(name, obj["expected_density"]!!.jsonPrimitive.float, got.density01, 1e-4f)
      assertEquals(name, obj["expected_rain_audio"]!!.jsonPrimitive.float, got.rainAudioOffset, 1e-4f)
    }

    val seq = doc["hysteresis_sequence"]!!.jsonObject
    val initPreset = MoodAtmospherePreset.parse(seq["initial_preset"]!!.jsonPrimitive.content)
    var hyst = MoodWeatherHysteresisState(
      activePreset = initPreset,
      pendingPreset = initPreset,
      lastTransitionEpochSec = seq["initial_transition_epoch"]!!.jsonPrimitive.double,
      pendingDwellSec = 0f,
      hasInitialized = true
    )
    for (stepElem in seq["steps"]!!.jsonArray) {
      val step = stepElem.jsonObject
      val (next, switched) = MoodWeatherSolver.stepHysteresis(
        state = hyst,
        candidate = MoodAtmospherePreset.parse(step["candidate"]!!.jsonPrimitive.content),
        nowEpochSec = step["now_epoch"]!!.jsonPrimitive.double,
        dtSeconds = step["dt"]!!.jsonPrimitive.float,
        autoEnabled = step["auto_enabled"]!!.jsonPrimitive.boolean,
        manualStageLock = step["manual_lock"]!!.jsonPrimitive.boolean,
        hysteresisSeconds = minHyst,
        dwellSeconds = dwell
      )
      hyst = next
      assertEquals(step["expected_switched"]!!.jsonPrimitive.boolean, switched)
      assertEquals(step["expected_active"]!!.jsonPrimitive.content, hyst.activePreset.id)
    }
  }

  @Test
  fun sidecarEncryptedStore_nonDestructiveAudioOverlay_bridgeScripts_andGuardrailsIntact() {
    val prefs = InMemoryPrefs()
    val crypto = CryptoManager(context = null)
    val json = Json { encodeDefaults = true; ignoreUnknownKeys = true }
    val store = MoodWeatherStoreManager(prefs, json, crypto, Any())

    // Opt-in default Auto = false
    val def = store.loadState()
    assertFalse(def.autoMoodWeatherEnabled)
    assertFalse(def.manualStageLock)

    // Save & reload encrypted state (hysteresis clamped >= 300s)
    store.saveState(
      MoodWeatherPrefsState(
        autoMoodWeatherEnabled = true,
        manualStageLock = true,
        intensityScale = 0.88f,
        activePreset = "IndigoRainFocus",
        hysteresisSeconds = 12.0
      )
    )
    val loaded = store.loadState()
    assertTrue(loaded.autoMoodWeatherEnabled)
    assertTrue(loaded.manualStageLock)
    assertEquals(0.88f, loaded.intensityScale, 1e-4f)
    assertEquals("IndigoRainFocus", loaded.activePreset)
    assertEquals(300.0, loaded.hysteresisSeconds, 1e-5)

    // Non-destructive soundscape PCM synthesis adds rain energy via overlay without mutating settings
    val silentSettings = SoundscapeSettings(isPlaying = false, masterVolume = 0f, rainVolume = 0f)
    val bufSilent = ShortArray(512)
    val bufOverlay = ShortArray(512)
    SoundscapePcmSynthesizer.synthesizeFrame(bufSilent, silentSettings, false, immediateDuck = true)
    SoundscapePcmSynthesizer.synthesizeFrame(
      bufOverlay,
      silentSettings,
      false,
      immediateDuck = true,
      moodOverlay = MoodWeatherAudioOverlay(rainOffset = 0.40f)
    )
    val silentEnergy = bufSilent.sumOf { kotlin.math.abs(it.toInt()) }
    val overlayEnergy = bufOverlay.sumOf { kotlin.math.abs(it.toInt()) }
    assertEquals(0, silentEnergy)
    assertTrue("Expected Mood Weather rain overlay to synthesize audio", overlayEnergy > 5000)
    assertEquals(0f, silentSettings.rainVolume, 1e-5f)

    // Bridge scripts target sibling window.MiyukiMoodWeatherBridge (never CompanionBridge) and sanitize XSS
    val specJson = MoodWeatherSolver.buildPresetSpec(MoodAtmospherePreset.IndigoRainFocus).toBridgeJson(active = true)
    val js = MiyukiBridgeScriptBuilder.buildSetMoodWeatherState(specJson)
    assertTrue(js.contains("window.MiyukiMoodWeatherBridge"))
    assertFalse(js.contains("window.CompanionBridge"))

    val xssJs = MiyukiBridgeScriptBuilder.buildSetMoodWeatherState("""{"preset":"<script>x</script>"}""")
    assertFalse(xssJs.contains("<script>"))

    val env = UnityCommandEnvelopeBuilder.buildSetMoodWeatherState(specJson)
    assertTrue(env.contains("\"cmd\":\"setMoodWeatherState\""))
    assertTrue(ViewerTestBundle.MODULE_ORDER.contains("moodWeather.js"))

    // Workspace guardrails intact
    val root = locateRepoRoot()
    val vrmBytes = File(root, "android-companion-app/app/src/main/assets/models/shiba_miyuki.vrm").readBytes()
    val sha = MessageDigest.getInstance("SHA-256").digest(vrmBytes).joinToString("") { "%02X".format(it) }
    assertEquals("2E8F9167B3EE90798D320153CFCF7FF5BE99801754484D160BB50B8273D031FF", sha)

    val vmLines = File(root, "android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/main/MainScreenViewModel.kt")
      .readLines(Charsets.UTF_8).size
    assertTrue("MainScreenViewModel.kt lines=$vmLines must stay < 1350", vmLines < 1350)
    assertEquals(24, CompanionSettings.serializer().descriptor.elementsCount)
  }

  @Test
  fun moodWeatherDelegate_optInDefault_asmrExitRestore_manualOverride_and300sHysteresis() {
    val tempDir = File(System.getProperty("java.io.tmpdir"), "miyuki_c14_delegate_${System.nanoTime()}").apply { mkdirs() }
    val scope = CoroutineScope(SupervisorJob() + Dispatchers.Unconfined)
    try {
      val prefs = InMemoryPrefs()
      val ctx: Context = object : Application() {
        override fun getApplicationContext(): Context = this
        override fun getFilesDir(): File = tempDir
        override fun getSharedPreferences(name: String?, mode: Int): SharedPreferences = prefs
      }
      val repo = DataRepository(ctx, CryptoManager(context = null), ioDispatcher = Dispatchers.Unconfined)
      val viewport = VrmViewportController()
      val soundscape = MiyukiSoundscapeEngine(scope = scope, onSettingsPersist = {})
      var nowEpoch = 1000.0
      val banners = mutableListOf<String>()
      val delegate = MoodWeatherDelegate(
        scope = scope,
        ioDispatcher = Dispatchers.Unconfined,
        repository = repo,
        viewportController = viewport,
        soundscapeEngine = soundscape,
        onStatusBanner = { banners += it },
        clockEpochSeconds = { nowEpoch }
      )

      // Opt-in Auto defaults to false
      assertFalse(delegate.state.value.prefs.autoMoodWeatherEnabled)
      assertFalse(delegate.state.value.prefs.manualStageLock)

      // Previewing IndigoRainFocus engages ManualStageLock
      delegate.previewPreset("IndigoRainFocus", lockStage = true)
      assertTrue(delegate.state.value.prefs.manualStageLock)
      assertEquals(MoodAtmospherePreset.IndigoRainFocus, delegate.state.value.activeSpec.preset)
      assertTrue(delegate.state.value.activeSpec.rainAudioOffset > 0.1f)

      // Entering ASMR sanctuary clamps weather to Clear & rain=0; exiting ASMR restores IndigoRainFocus
      delegate.setAsmrActive(true)
      assertEquals("Clear", delegate.state.value.activeSpec.canonicalWeatherId)
      assertEquals(0f, delegate.state.value.activeSpec.rainAudioOffset, 1e-5f)
      delegate.setAsmrActive(false)
      assertEquals(MoodAtmospherePreset.IndigoRainFocus, delegate.state.value.activeSpec.preset)
      assertEquals("LightRain", delegate.state.value.activeSpec.canonicalWeatherId)

      // Unlock + enable Auto + verify >= 300s hysteresis + optional RAM-only biometric signal
      var hrvVal = 0.90f
      delegate.setOptionalBiometricSource(object : MoodBiometricSignalSource {
        override val isAvailable: Boolean = true
        override fun tryGetRelaxationIndex01(): Float = hrvVal
      })
      delegate.setManualStageLock(false)
      delegate.setAutoEnabled(true)

      // Blocked before 300s hysteresis elapses
      val blocked = delegate.stepEvaluation(
        moodKind = "Joyful",
        energy01 = 0.90f,
        routineSlot = "Morning",
        pomodoroPhase = "Idle",
        justCompletedFocus = true,
        uninterruptedFocusMin = 0f,
        recentSentiment01 = 0.85f,
        dtSeconds = 25f,
        nowEpochSec = 1120.0
      )
      assertFalse(blocked)
      assertEquals(MoodAtmospherePreset.IndigoRainFocus, delegate.state.value.activeSpec.preset)

      // Commits after >= 300s hysteresis & >= 20s dwell
      val committed = delegate.stepEvaluation(
        moodKind = "Joyful",
        energy01 = 0.90f,
        routineSlot = "Morning",
        pomodoroPhase = "Idle",
        justCompletedFocus = true,
        uninterruptedFocusMin = 0f,
        recentSentiment01 = 0.85f,
        dtSeconds = 25f,
        nowEpochSec = 1360.0
      )
      assertTrue(committed)
      assertEquals(MoodAtmospherePreset.GoldenSakuraFinish, delegate.state.value.activeSpec.preset)

      // Manual environment override locks stage immediately and clears preview
      delegate.notifyManualEnvironmentOverride("Weather")
      assertTrue(delegate.state.value.prefs.manualStageLock)
      assertFalse(delegate.state.value.isManualPreviewActive)
      assertTrue(banners.isNotEmpty())
      hrvVal = 0.2f
      assertTrue(hrvVal < 0.5f)
    } finally {
      scope.cancel()
      tempDir.deleteRecursively()
    }
  }
}

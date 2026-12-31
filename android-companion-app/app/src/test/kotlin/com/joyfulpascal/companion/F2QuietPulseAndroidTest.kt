package com.joyfulpascal.companion

import android.content.SharedPreferences
import com.joyfulpascal.companion.ai.ManagedStubEmgGestureProvider
import com.joyfulpascal.companion.ai.QuietPulseActionKind
import com.joyfulpascal.companion.ai.QuietPulseEngine
import com.joyfulpascal.companion.ai.QuietPulseGestureKind
import com.joyfulpascal.companion.ai.QuietPulseGestureStateMachine
import com.joyfulpascal.companion.ai.QuietPulsePatternKind
import com.joyfulpascal.companion.ai.QuietPulsePreferences
import com.joyfulpascal.companion.ai.QuietPulseSignalPayload
import com.joyfulpascal.companion.ai.VolumeDoubleTapDetector
import com.joyfulpascal.companion.data.CryptoManager
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.data.QuietPulseStoreManager
import com.joyfulpascal.companion.sensors.HapticPulseKind
import com.joyfulpascal.companion.sensors.PixelHapticsFeedback
import com.joyfulpascal.companion.sensors.QuietPulseHapticCode
import com.joyfulpascal.companion.ui.main.QuietPulseDelegate
import java.io.File
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.test.StandardTestDispatcher
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.advanceUntilIdle
import kotlinx.coroutines.test.runTest
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.float
import kotlinx.serialization.json.int
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.long
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Test

@OptIn(ExperimentalCoroutinesApi::class)
class F2QuietPulseAndroidTest {

  private val json = Json {
    ignoreUnknownKeys = true
    encodeDefaults = true
  }

  private fun locateGoldenFile(): File {
    val candidates = listOf(
      File("tests/golden/f2_quiet_pulse_vectors.json"),
      File("../tests/golden/f2_quiet_pulse_vectors.json"),
      File("../../tests/golden/f2_quiet_pulse_vectors.json")
    )
    return candidates.firstOrNull { it.exists() }
      ?: error("Missing tests/golden/f2_quiet_pulse_vectors.json from ${File(".").absolutePath}")
  }

  @Test
  fun goldenVectors_stateMachineAndStrictWireAllowlist_matchExact() {
    val root = json.parseToJsonElement(locateGoldenFile().readText()).jsonObject

    // 1. State machine sequences
    val sequences = root["stateMachineSequences"]!!.jsonArray
    assertEquals(3, sequences.size)
    for (seqEl in sequences) {
      val seq = seqEl.jsonObject
      val seqName = seq["name"]!!.jsonPrimitive.content
      val sm = QuietPulseGestureStateMachine()
      for (stepEl in seq["steps"]!!.jsonArray) {
        val st = stepEl.jsonObject
        val actual = sm.step(
          airPinchScore01 = st["pinch"]!!.jsonPrimitive.float,
          peaceSignScore01 = st["peace"]!!.jsonPrimitive.float,
          openPalmScore01 = st["palm"]!!.jsonPrimitive.float,
          nowMs = st["nowMs"]!!.jsonPrimitive.long
        )
        assertEquals(
          "Mismatch in sequence $seqName at nowMs=${st["nowMs"]}",
          st["expectedGesture"]!!.jsonPrimitive.int,
          actual.code
        )
      }
    }

    // 2. Valid wire vectors
    val wire = root["wireVectors"]!!.jsonObject
    for (vEl in wire["valid"]!!.jsonArray) {
      val v = vEl.jsonObject
      val parsed = QuietPulseEngine.parseSignalWireJson(v["json"]!!.jsonPrimitive.content)
      assertNotNull("Expected valid wire parse for ${v["name"]}", parsed)
      assertEquals(v["expectedDirection"]!!.jsonPrimitive.content, parsed!!.direction)
      assertEquals(v["expectedPattern"]!!.jsonPrimitive.int, parsed.pattern.code)
      assertEquals(v["expectedGesture"]!!.jsonPrimitive.int, parsed.gesture.code)
      assertEquals(v["expectedAction"]!!.jsonPrimitive.int, parsed.action.code)
      assertEquals(v["expectedIntensity"]!!.jsonPrimitive.float, parsed.intensity01, 1e-3f)
      assertEquals(v["expectedBreathHz"]!!.jsonPrimitive.float, parsed.breathHz, 1e-3f)
      assertEquals(v["expectedTsMs"]!!.jsonPrimitive.long, parsed.timestampMs)

      val reEncoded = QuietPulseEngine.serializeSignalWireJson(parsed)
      assertNotNull(QuietPulseEngine.parseSignalWireJson(reEncoded))
    }

    // 3. Invalid wire vectors strictly rejected (zero-PII, \uXXXX smuggling, nested JSON)
    for (invEl in wire["invalid"]!!.jsonArray) {
      val inv = invEl.jsonObject
      val parsed = QuietPulseEngine.parseSignalWireJson(inv["json"]!!.jsonPrimitive.content)
      assertNull("Expected rejection for ${inv["name"]}", parsed)
    }

    // 4. Outbound queue parser caps at 16, requires accepted=true, rejects extra keys & non-desktop_to_phone
    val manyPulses = (1..20).joinToString(",") { i ->
      QuietPulseEngine.serializeSignalWireJson(
        QuietPulseSignalPayload(
          direction = QuietPulseEngine.DIRECTION_DESKTOP_TO_PHONE,
          pattern = QuietPulsePatternKind.SOFT_HEARTBEAT,
          intensity01 = 0.7f,
          timestampMs = 1000L + i
        )
      )
    }
    val parsedList = QuietPulseEngine.parseOutboundPulsesResponseJson(
      "{\"accepted\":true,\"status\":\"ok\",\"pulses\":[$manyPulses]}"
    )
    assertEquals(QuietPulseEngine.MAX_PENDING_OUTBOUND_PULSES, parsedList.size)

    // H2 regressions: reject accepted=false, unknown top-level keys, and non-desktop_to_phone pulses
    val singlePulse = QuietPulseEngine.serializeSignalWireJson(
      QuietPulseSignalPayload(
        direction = QuietPulseEngine.DIRECTION_DESKTOP_TO_PHONE,
        pattern = QuietPulsePatternKind.SOFT_HEARTBEAT,
        intensity01 = 0.7f,
        timestampMs = 1000L
      )
    )
    assertTrue(QuietPulseEngine.parseOutboundPulsesResponseJson("{\"accepted\":false,\"status\":\"disabled\",\"pulses\":[$singlePulse]}").isEmpty())
    assertTrue(QuietPulseEngine.parseOutboundPulsesResponseJson("{\"accepted\":true,\"status\":\"ok\",\"pulses\":[],\"extra\":[$singlePulse]}").isEmpty())
    val wrongDirPulse = QuietPulseEngine.serializeSignalWireJson(
      QuietPulseSignalPayload(
        direction = QuietPulseEngine.DIRECTION_PHONE_TO_DESKTOP,
        pattern = QuietPulsePatternKind.SOFT_HEARTBEAT,
        intensity01 = 0.7f,
        timestampMs = 1000L
      )
    )
    assertTrue(QuietPulseEngine.parseOutboundPulsesResponseJson("{\"accepted\":true,\"status\":\"ok\",\"pulses\":[$wrongDirPulse]}").isEmpty())
  }

  @Test
  fun storeManager_failClosedEncryption_refusesPlaintextAndClobber() {
    val map = HashMap<String, String>()
    val fakePrefs = InMemorySharedPrefs(map)
    val crypto = CryptoManager()
    var encryptWorks = true
    var decryptWorks = true
    val store = QuietPulseStoreManager(
      prefs = fakePrefs,
      json = json,
      cryptoManager = crypto,
      repoLock = Any(),
      encryptFn = { plain -> if (encryptWorks) "${CryptoManager.ENCRYPTION_PREFIX}$plain" else null },
      decryptFn = { raw ->
        if (decryptWorks && raw.startsWith(CryptoManager.ENCRYPTION_PREFIX)) {
          raw.removePrefix(CryptoManager.ENCRYPTION_PREFIX)
        } else {
          null
        }
      }
    )

    val saved = store.savePreferences(
      QuietPulsePreferences(
        enabled = true,
        volumeShortcutEnabled = true,
        hapticIntensity01 = 0.82f,
        volumeDoubleTapAction = QuietPulseActionKind.SILENT_CHECK_IN
      )
    )
    assertTrue(saved.enabled)
    val storedRaw = map[QuietPulseStoreManager.KEY_QUIET_PULSE_PREFS]!!
    assertTrue(storedRaw.startsWith(CryptoManager.ENCRYPTION_PREFIX))

    // Reload cleanly
    val reloaded = store.loadPreferences()
    assertTrue(reloaded.enabled)
    assertTrue(reloaded.volumeShortcutEnabled)
    assertEquals(QuietPulseActionKind.SILENT_CHECK_IN, reloaded.volumeDoubleTapAction)

    // Refuses plaintext fallback when encrypt returns null
    encryptWorks = false
    try {
      store.savePreferences(saved.copy(hapticIntensity01 = 0.5f))
      fail("Expected IllegalStateException when keystore encryption unavailable")
    } catch (_: IllegalStateException) {
      // expected
    }
    encryptWorks = true

    // Refuses overwriting unreadable ciphertext when keystore decrypt returns raw ciphertext or null
    decryptWorks = false
    val blockedStore = QuietPulseStoreManager(
      prefs = fakePrefs,
      json = json,
      cryptoManager = crypto,
      repoLock = Any(),
      encryptFn = { plain -> "${CryptoManager.ENCRYPTION_PREFIX}$plain" },
      decryptFn = { raw -> raw }
    )
    blockedStore.loadPreferences()
    try {
      blockedStore.savePreferences(QuietPulsePreferences(enabled = false))
      fail("Expected fail-closed refusal on unreadable encrypted payload")
    } catch (_: IllegalStateException) {
      // expected
    }
  }

  @Test
  fun pixelHapticsFeedback_preservesLegacyKinds_andPlaysQuietPulsePrimitives() {
    val legacyCalls = mutableListOf<HapticPulseKind>()
    val quietCalls = mutableListOf<Triple<QuietPulseHapticCode, Float, Float>>()
    val haptics = PixelHapticsFeedback(
      context = null,
      dispatcher = { legacyCalls.add(it) },
      quietPulseDispatcher = { code, intensity, hz -> quietCalls.add(Triple(code, intensity, hz)) }
    )

    assertTrue(haptics.play(HapticPulseKind.TICK, hapticsEnabled = true))
    assertTrue(haptics.play(HapticPulseKind.DOUBLE_CLICK, hapticsEnabled = true))
    assertFalse(haptics.play(HapticPulseKind.TICK, hapticsEnabled = false))
    assertEquals(listOf(HapticPulseKind.TICK, HapticPulseKind.DOUBLE_CLICK), legacyCalls)

    assertFalse(haptics.playQuietPulse(QuietPulseHapticCode.SOFT_HEARTBEAT, 0.8f, hapticsEnabled = false))
    assertFalse(haptics.playQuietPulse(QuietPulseHapticCode.NONE, 0.8f, hapticsEnabled = true))
    assertTrue(haptics.playQuietPulse(QuietPulseHapticCode.ASMR_BREATH_PULSE, 2.5f, hapticsEnabled = true, breathHz = 0.14f))
    assertEquals(1, quietCalls.size)
    assertEquals(QuietPulseHapticCode.ASMR_BREATH_PULSE, quietCalls[0].first)
    assertEquals(1.0f, quietCalls[0].second, 1e-4f)
    assertEquals(0.14f, quietCalls[0].third, 1e-4f)
  }

  @Test
  fun volumeDoubleTapDetector_enforcesWindowAndCooldown() {
    val det = VolumeDoubleTapDetector()
    assertFalse(det.onVolumeTap(1_000L))
    assertTrue(det.onVolumeTap(1_320L)) // 320 ms <= 420 ms -> fires
    // Cooldown >= 800 ms (until 2120 ms)
    assertFalse(det.onVolumeTap(1_500L))
    assertFalse(det.onVolumeTap(1_700L))
    // Outside 420 ms window does not fire
    assertFalse(det.onVolumeTap(2_200L))
    assertFalse(det.onVolumeTap(2_750L)) // 550 ms > 420 ms -> becomes new first tap
    assertTrue(det.onVolumeTap(3_050L)) // 300 ms <= 420 ms -> fires
  }

  @Test
  fun quietPulseDelegate_lifecycleRamPurgeVolumeGuardAndDesktopPulsePlayback() = runTest {
    val dispatcher = StandardTestDispatcher(testScheduler)
    val scope = TestScope(dispatcher)
    var nowMs = 10_000L
    val playedHaptics = mutableListOf<Triple<QuietPulseHapticCode, Float, Float>>()
    val sentSignals = mutableListOf<String>()
    val banners = mutableListOf<String>()
    var asmrActive = false
    val stubBle = ManagedStubEmgGestureProvider()

    val fakeRepo = createTestRepository(dispatcher)
    val delegate = QuietPulseDelegate(
      scope = scope,
      ioDispatcher = dispatcher,
      repository = fakeRepo,
      haptics = PixelHapticsFeedback(
        context = null,
        quietPulseDispatcher = { c, i, hz -> playedHaptics.add(Triple(c, i, hz)) }
      ),
      hapticsEnabledProvider = { true },
      isAsmrActiveProvider = { asmrActive },
      onExchangeQuietPulseSignal = { wire, _, cb ->
        sentSignals.add(wire)
        val desktopRes = "{\"accepted\":true,\"status\":\"ok\",\"pulses\":[" +
          QuietPulseEngine.serializeSignalWireJson(
            QuietPulseSignalPayload(
              direction = QuietPulseEngine.DIRECTION_DESKTOP_TO_PHONE,
              pattern = QuietPulsePatternKind.POMODORO_BREAK_WAVE,
              intensity01 = 0.90f,
              timestampMs = nowMs
            )
          ) + "," +
          QuietPulseEngine.serializeSignalWireJson(
            QuietPulseSignalPayload(
              direction = QuietPulseEngine.DIRECTION_DESKTOP_TO_PHONE,
              pattern = QuietPulsePatternKind.ASMR_BREATH_PULSE,
              intensity01 = 0.95f,
              breathHz = 0.14f,
              timestampMs = nowMs
            )
          ) + "]}"
        cb(desktopRes)
      },
      onStatusBanner = { banners.add(it) },
      bleProvider = stubBle,
      clockMs = { nowMs },
      enableBackgroundPollLoop = false
    )
    advanceUntilIdle()

    // Opt-in default OFF: volume tap ignored
    assertFalse(delegate.state.value.preferences.enabled)
    assertFalse(delegate.onVolumeDownKeyPressed(isChatOrVoiceBusy = false))

    // Enable Quiet Pulse + Volume Shortcut
    delegate.setEnabled(true)
    delegate.setVolumeShortcutEnabled(true)
    delegate.setHapticIntensity(0.80f)
    advanceUntilIdle()

    // Busy voice/chat blocks volume shortcut
    assertFalse(delegate.onVolumeDownKeyPressed(isChatOrVoiceBusy = true))
    nowMs += 150L
    assertFalse(delegate.onVolumeDownKeyPressed(isChatOrVoiceBusy = true))

    // Idle foreground double-tap fires SAVE_QUIET_BOOKMARK -> plays ack + desktop pulses (ASMR capped <= 0.55f)
    nowMs += 1000L
    assertFalse(delegate.onVolumeDownKeyPressed(isChatOrVoiceBusy = false))
    nowMs += 250L
    assertTrue(delegate.onVolumeDownKeyPressed(isChatOrVoiceBusy = false))
    assertEquals(1, sentSignals.size)
    val sentParsed = QuietPulseEngine.parseSignalWireJson(sentSignals[0])!!
    assertEquals(QuietPulseActionKind.SAVE_QUIET_BOOKMARK, sentParsed.action)
    assertEquals(QuietPulseGestureKind.VOLUME_DOUBLE_TAP, sentParsed.gesture)
    // Played: local QUIET_BOOKMARK_ACK + Desktop POMODORO_BREAK_WAVE + Desktop ASMR_BREATH_PULSE
    assertEquals(3, playedHaptics.size)
    assertEquals(QuietPulseHapticCode.ASMR_BREATH_PULSE, playedHaptics[2].first)
    assertTrue("ASMR pulse must be softly capped <= 0.55f", playedHaptics[2].second <= 0.55f + 1e-4f)

    // Option 1 ASMR suppresses intrusive status banner AND caps all haptics <= 0.55f
    val prevBannerCount = banners.size
    val prevHapticCount = playedHaptics.size
    asmrActive = true
    assertTrue(delegate.sendPhoneAction(QuietPulseActionKind.SILENT_CHECK_IN))
    assertEquals(prevBannerCount, banners.size)
    for (idx in prevHapticCount until playedHaptics.size) {
      assertTrue("All haptics during ASMR must be softly capped <= 0.55f", playedHaptics[idx].second <= 0.55f + 1e-4f)
    }

    // Optional BLE pinch triggers action when enabled
    delegate.setBleWearableEnabled(true)
    assertTrue(stubBle.isConnected)
    assertTrue(stubBle.simulateBlePinch(0.95f))
    assertTrue(sentSignals.size >= 3)

    // Bounded RAM ring <= 64
    repeat(80) {
      delegate.playTestPulse(QuietPulsePatternKind.GENTLE_CHECK_IN)
    }
    assertEquals(QuietPulseEngine.MAX_RING_BUFFER_INDICATORS, delegate.state.value.indicators.size)

    // Host pause synchronously purges RAM ring and disarms BLE
    delegate.onHostPaused()
    assertEquals(0, delegate.state.value.indicators.size)
    assertFalse(stubBle.isConnected)
    assertFalse(delegate.onVolumeDownKeyPressed(isChatOrVoiceBusy = false))

    delegate.onHostResumed()
    delegate.onThermalTierChanged("severe")
    assertTrue(delegate.state.value.isThermalPaused)
    assertEquals(0, delegate.handleDesktopResponseJson(
      "{\"accepted\":true,\"status\":\"ok\",\"pulses\":[{\"schemaVersion\":1,\"direction\":\"desktop_to_phone\",\"pattern\":1,\"gesture\":0,\"action\":0,\"intensity\":0.700,\"breathHz\":0.000,\"tsMs\":100}]}"
    ))

    delegate.cancelJobs()
  }

  private fun createTestRepository(dispatcher: kotlinx.coroutines.CoroutineDispatcher): DataRepository {
    val fakePrefs = InMemorySharedPrefs(HashMap())
    val fakeCtx = object : android.content.ContextWrapper(null) {
      override fun getSharedPreferences(name: String?, mode: Int): SharedPreferences = fakePrefs
      override fun getFilesDir(): File = File(System.getProperty("java.io.tmpdir"), "miyuki_f2_test_${System.nanoTime()}").apply { mkdirs() }
    }
    val passthroughCrypto = CryptoManager()
    return DataRepository(fakeCtx, passthroughCrypto, dispatcher)
  }

  private class InMemorySharedPrefs(private val store: MutableMap<String, String>) : SharedPreferences {
    override fun getAll(): MutableMap<String, *> = HashMap(store)
    override fun getString(key: String?, defValue: String?): String? = store[key] ?: defValue
    override fun getStringSet(key: String?, defValues: MutableSet<String>?): MutableSet<String>? = defValues
    override fun getInt(key: String?, defValue: Int): Int = defValue
    override fun getLong(key: String?, defValue: Long): Long = defValue
    override fun getFloat(key: String?, defValue: Float): Float = defValue
    override fun getBoolean(key: String?, defValue: Boolean): Boolean = defValue
    override fun contains(key: String?): Boolean = store.containsKey(key)
    override fun registerOnSharedPreferenceChangeListener(listener: SharedPreferences.OnSharedPreferenceChangeListener?) = Unit
    override fun unregisterOnSharedPreferenceChangeListener(listener: SharedPreferences.OnSharedPreferenceChangeListener?) = Unit
    override fun edit(): SharedPreferences.Editor = object : SharedPreferences.Editor {
      private val pending = HashMap<String, String?>()
      override fun putString(key: String?, value: String?): SharedPreferences.Editor { if (key != null) pending[key] = value; return this }
      override fun putStringSet(key: String?, values: MutableSet<String>?): SharedPreferences.Editor = this
      override fun putInt(key: String?, value: Int): SharedPreferences.Editor = this
      override fun putLong(key: String?, value: Long): SharedPreferences.Editor = this
      override fun putFloat(key: String?, value: Float): SharedPreferences.Editor = this
      override fun putBoolean(key: String?, value: Boolean): SharedPreferences.Editor = this
      override fun remove(key: String?): SharedPreferences.Editor { if (key != null) pending[key] = null; return this }
      override fun clear(): SharedPreferences.Editor { store.clear(); return this }
      override fun commit(): Boolean {
        for ((k, v) in pending) {
          if (v == null) store.remove(k) else store[k] = v
        }
        return true
      }
      override fun apply() { commit() }
    }
  }
}

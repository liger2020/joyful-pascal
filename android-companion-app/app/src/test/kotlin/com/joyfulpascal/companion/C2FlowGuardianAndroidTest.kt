package com.joyfulpascal.companion

import android.app.Application
import android.content.Context
import android.content.SharedPreferences
import com.joyfulpascal.companion.ai.FlowAppAllowlistFilter
import com.joyfulpascal.companion.ai.FlowGuardianHysteresisState
import com.joyfulpascal.companion.ai.FlowGuardianPreferences
import com.joyfulpascal.companion.ai.FlowGuardianSignalInput
import com.joyfulpascal.companion.ai.FlowGuardianSolver
import com.joyfulpascal.companion.ai.FlowGuardianState
import com.joyfulpascal.companion.ai.FlowManualOverride
import com.joyfulpascal.companion.ai.FlowShieldWidgetSnapshot
import com.joyfulpascal.companion.data.CompanionSettings
import com.joyfulpascal.companion.data.CryptoManager
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.data.FlowGuardianStoreManager
import com.joyfulpascal.companion.data.SoundscapeSettings
import com.joyfulpascal.companion.ui.components.StudioWorkspaceMode
import com.joyfulpascal.companion.ui.components.VrmViewportController
import com.joyfulpascal.companion.ui.main.MoodWeatherDelegate
import com.joyfulpascal.companion.ui.main.WellnessAndSafetyCoordinatorDelegate
import com.joyfulpascal.companion.voice.FlowGuardianAudioProfile
import com.joyfulpascal.companion.voice.MiyukiSoundscapeEngine
import com.joyfulpascal.companion.voice.SoundscapePcmSynthesizer
import com.joyfulpascal.companion.widget.WidgetSummaryCache
import java.io.File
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
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Test

class C2FlowGuardianAndroidTest {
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
      if (File(cur, "tests/golden/c2_flow_guardian_vectors.json").isFile) return cur
      cur = cur.parentFile
    }
    error("Could not locate repo root from ${File(".").absolutePath}")
  }

  @Test
  fun goldenVectors_allowlistAndOverloadHysteresis_match1to1() {
    val root = locateRepoRoot()
    val doc = json.parseToJsonElement(
      File(root, "tests/golden/c2_flow_guardian_vectors.json").readText(Charsets.UTF_8)
    ).jsonObject

    // 1. Fail-closed allowlist vectors
    for (v in doc["allowlistVectors"]!!.jsonArray) {
      val obj = v.jsonObject
      val id = obj["id"]!!.jsonPrimitive.content
      val allow = obj["allowedProcesses"]!!.jsonArray.map { it.jsonPrimitive.content }
      val res = FlowAppAllowlistFilter.evaluate(
        obj["windowTitle"]!!.jsonPrimitive.content,
        obj["processName"]!!.jsonPrimitive.content,
        obj["isProtectedProcess"]!!.jsonPrimitive.boolean,
        allow
      )
      assertEquals("allowed for $id", obj["expectedAllowed"]!!.jsonPrimitive.boolean, res.isAllowed)
      assertEquals("blockedSensitive for $id", obj["expectedBlockedSensitive"]!!.jsonPrimitive.boolean, res.isBlockedSensitive)
      assertEquals("category for $id", obj["expectedCategory"]!!.jsonPrimitive.content, res.category.name)
    }

    // 2. Overload hysteresis vectors
    for (v in doc["evaluationVectors"]!!.jsonArray) {
      val obj = v.jsonObject
      val id = obj["id"]!!.jsonPrimitive.content
      val pObj = obj["preferences"]!!.jsonObject
      val prefs = FlowGuardianPreferences(
        useGitBuildLogsConsent = pObj["useGitBuildLogsConsent"]!!.jsonPrimitive.boolean,
        useCalendarConsent = pObj["useCalendarConsent"]!!.jsonPrimitive.boolean,
        useGentleSenseFatigue = pObj["useGentleSenseFatigue"]!!.jsonPrimitive.boolean,
        autoSipTeaOnRecovery = pObj["autoSipTeaOnRecovery"]!!.jsonPrimitive.boolean,
        autoSoftenSoundscape = pObj["autoSoftenSoundscape"]!!.jsonPrimitive.boolean
      )
      val inObj = obj["input"]!!.jsonObject
      val input = FlowGuardianSignalInput(
        isArmed = inObj["isArmed"]!!.jsonPrimitive.boolean,
        manualOverride = FlowManualOverride.parse(inObj["manualOverride"]!!.jsonPrimitive.content),
        windowSwitchesPerMinute = inObj["windowSwitchesPerMinute"]!!.jsonPrimitive.float,
        buildErrorCount = inObj["buildErrorCount"]!!.jsonPrimitive.int,
        buildWarningCount = inObj["buildWarningCount"]!!.jsonPrimitive.int,
        upcomingCalendarBlocksNext2h = inObj["upcomingCalendarBlocksNext2h"]!!.jsonPrimitive.int,
        gentleSenseFatigue01 = inObj["gentleSenseFatigue01"]!!.jsonPrimitive.float,
        pomodoroFocusMinutes = inObj["pomodoroFocusMinutes"]!!.jsonPrimitive.float,
        isAsmrActive = inObj["isAsmrActive"]!!.jsonPrimitive.boolean,
        isFullscreenDndActive = inObj["isFullscreenDndActive"]!!.jsonPrimitive.boolean,
        isDanceOrSpeechActive = inObj["isDanceOrSpeechActive"]!!.jsonPrimitive.boolean,
        isColdHibernated = inObj["isColdHibernated"]!!.jsonPrimitive.boolean
      )
      val initState = FlowGuardianState.valueOf(obj["initialState"]!!.jsonPrimitive.content)
      val hyst = FlowGuardianHysteresisState(activeState = initState, pendingState = initState, stateEnteredEpochSec = 1000.0)
      val (eval, _) = FlowGuardianSolver.evaluate(prefs, input, hyst, obj["dtSeconds"]!!.jsonPrimitive.float, 1030.0)

      assertEquals("state for $id", obj["expectedState"]!!.jsonPrimitive.content, eval.state.wire)
      assertEquals("sipTea for $id", obj["expectedRecommendSipTea"]!!.jsonPrimitive.boolean, eval.recommendSippingTea)
      assertTrue(eval.warmthTintR in 0.82f..1.18f)
      assertTrue(eval.warmthTintG in 0.82f..1.18f)
      assertTrue(eval.warmthTintB in 0.82f..1.18f)
      obj["expectedDrumStrip01"]?.jsonPrimitive?.float?.let { assertEquals("drumStrip for $id", it, eval.drumStrip01, 1e-4f) }
      obj["expectedDrumStripMin"]?.jsonPrimitive?.float?.let { assertTrue("drumStripMin for $id", eval.drumStrip01 >= it) }
      obj["expectedOverloadMin"]?.jsonPrimitive?.float?.let { assertTrue("loadMin for $id", eval.overloadScore01 >= it) }
      obj["expectedOverloadMax"]?.jsonPrimitive?.float?.let { assertTrue("loadMax for $id", eval.overloadScore01 <= it) }
    }
  }

  @Test
  fun storeManager_isFailClosed_andDelegateDrivesSoundscapeWidgetAndSipTea() {
    val prefs = InMemoryPrefs()
    val crypto = CryptoManager(context = null)
    val mgr = FlowGuardianStoreManager(prefs, json, crypto, Any())

    val saved = mgr.savePreferences(FlowGuardianPreferences(allowedProcesses = listOf("code.exe", "1password.exe", "blender.exe")))
    assertFalse("Sensitive process must be stripped on sanitize", saved.allowedProcesses.any { it.contains("1password") })
    assertTrue(saved.allowedProcesses.contains("blender.exe"))
    val raw = prefs.getString(FlowGuardianStoreManager.KEY_FLOW_GUARDIAN_PREFS, null)
    assertNotNull(raw)
    assertTrue(crypto.isEncrypted(raw!!))

    // Fail-closed encryption failure refuses plaintext write
    val failMgr = FlowGuardianStoreManager(prefs, json, crypto, Any(), encryptFn = { null })
    try {
      failMgr.savePreferences(saved)
      fail("Expected IllegalStateException on fail-closed encrypt failure")
    } catch (expected: IllegalStateException) {
      assertTrue(expected.message!!.contains("Fail-closed"))
    }

    // Soundscape synthesizer Live Score drum-strip low-pass produces bounded valid PCM
    val pcmA = ShortArray(512)
    val pcmB = ShortArray(512)
    val settings = SoundscapeSettings(isPlaying = true, masterVolume = 0.8f, activeTrackId = SoundscapePcmSynthesizer.TRACK_MUSIC_BOX)
    SoundscapePcmSynthesizer.synthesizeFrame(pcmA, settings, false, immediateDuck = true)
    SoundscapePcmSynthesizer.synthesizeFrame(pcmB, settings, false, immediateDuck = true, flowProfile = FlowGuardianAudioProfile(0.9f, 0.85f))
    var diffCount = 0
    for (i in pcmA.indices) if (pcmA[i] != pcmB[i]) diffCount++
    assertTrue("Live Score stem softening must audibly shape PCM", diffCount > 200)

    // Coordinator + FlowGuardianDelegate integration
    val tempDir = File(System.getProperty("java.io.tmpdir"), "miyuki_c2_coord_${System.nanoTime()}").apply { mkdirs() }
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
      val requestedActivities = mutableListOf<String>()
      var currentActivity = "SeatedIdle"
      var asmrActive = false
      var performanceStageActive = false
      val coordinator = WellnessAndSafetyCoordinatorDelegate(
        scope = scope,
        ioDispatcher = Dispatchers.Unconfined,
        repository = repo,
        onStatusBanner = {},
        moodWeather = moodWeather,
        soundscapeEngine = soundscape,
        appContext = ctx,
        isAsmrActiveProvider = { asmrActive },
        isPerformanceStageActiveProvider = { performanceStageActive },
        currentActivityProvider = { currentActivity },
        onRequestActivity = { act ->
          currentActivity = act
          requestedActivities.add(act)
        }
      )

      // Strictly DISARMED on boot
      assertFalse(coordinator.flowGuardian.state.value.isArmed)
      assertEquals(FlowGuardianState.Disarmed, coordinator.flowGuardian.state.value.evaluation.state)

      // Unicode-obfuscated sensitive window title and sensitive parent path are blocked fail-closed
      assertTrue(coordinator.flowGuardian.evaluateAllowlistSample("Sign\u00A0in - 1\u200BPassword", "code.exe", false).isBlockedSensitive)
      assertFalse(coordinator.flowGuardian.addAllowlistedProcess("C:\\Program Files\\1Password\\helper.exe"))

      // Force CalmRecovery -> requests SippingTea, engages Live Score drum strip, updates PII-free WidgetSummaryCache
      coordinator.flowGuardian.setManualShieldOverride(FlowManualOverride.ForceCalmRecovery)
      assertTrue(coordinator.flowGuardian.state.value.isArmed)
      assertEquals(FlowGuardianState.CalmRecovery, coordinator.flowGuardian.state.value.evaluation.state)
      assertTrue(soundscape.currentFlowProfile().drumStrip01 >= 0.85f)
      assertEquals("SippingTea", requestedActivities.lastOrNull())

      val widgetSnap = WidgetSummaryCache.loadSummary(ctx)
      assertTrue(widgetSnap.flowShieldActive)
      assertEquals("Calm Tea Recovery", widgetSnap.flowShieldLabel)

      // Remote LAN mesh merge preserves highest protected streak minutes and never accepts arbitrary PII label
      val merged = coordinator.flowGuardian.mergeRemoteWidgetSnapshot(
        FlowShieldWidgetSnapshot(
          isShieldActive = true,
          stateWire = "flow_shielded",
          protectedStreakMinutes = 35,
          shieldReasonLabel = "LEAKED_BANK_TITLE_SHOULD_BE_SCRUBBED",
          updatedAtUtcMs = System.currentTimeMillis() + 5000L
        )
      )
      assertEquals(35, merged.protectedStreakMinutes)
      assertEquals("Flow Shield Active", merged.shieldReasonLabel)

      // Active Dance / Singing / Story performance suppresses Live Score low-pass & SippingTea
      performanceStageActive = true
      val perfEval = coordinator.flowGuardian.evaluateSignals(dtSeconds = 1f)
      assertFalse(perfEval.recommendSippingTea)
      assertEquals(0f, perfEval.drumStrip01, 1e-4f)
      performanceStageActive = false
      coordinator.flowGuardian.evaluateSignals(dtSeconds = 1f)

      // Option 1 ASMR event immediately clears C2 soundscape softening & SippingTea without needing manual evaluateSignals
      asmrActive = true
      coordinator.onAsmrModeChanged(true)
      assertEquals(0f, soundscape.currentFlowProfile().drumStrip01, 1e-4f)
      asmrActive = false
      coordinator.onAsmrModeChanged(false)

      // User switching manually to WorkingFocus is NOT overwritten with SeatedIdle when Flow Shield is released
      currentActivity = "WorkingFocus"
      val beforeReleaseCount = requestedActivities.size
      coordinator.onHostPaused()
      assertFalse(coordinator.flowGuardian.state.value.isArmed)
      assertEquals(0f, soundscape.currentFlowProfile().drumStrip01, 1e-4f)
      assertEquals("WorkingFocus", currentActivity)
      assertEquals(beforeReleaseCount, requestedActivities.size)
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

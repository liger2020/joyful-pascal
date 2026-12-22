package com.joyfulpascal.companion

import android.app.Application
import android.content.Context
import android.content.SharedPreferences
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleOwner
import androidx.lifecycle.LifecycleRegistry
import com.joyfulpascal.companion.ai.LocalRagStudyEngine
import com.joyfulpascal.companion.ai.RpsMove
import com.joyfulpascal.companion.camera.GestureMirrorAnalyzer
import com.joyfulpascal.companion.camera.GestureMirrorCameraBackend
import com.joyfulpascal.companion.camera.OnDeviceGestureMirrorController
import com.joyfulpascal.companion.data.CompanionBondState
import com.joyfulpascal.companion.data.CompanionSettings
import com.joyfulpascal.companion.data.CompanionSyncBundle
import com.joyfulpascal.companion.data.CryptoManager
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.sync.LanSyncCrypto
import com.joyfulpascal.companion.sync.LanSyncMergeEngine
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
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test

/**
 * Phase 3B / Phase 6 Android cross-feature priority arbitration, thermal guard, privacy invariant,
 * and Desktop <-> Android LAN Sync stress regression test.
 */
@OptIn(ExperimentalCoroutinesApi::class)
class CrossFeaturePriorityAndSyncStressTest {

  private val testDispatcher = UnconfinedTestDispatcher()
  private lateinit var tempDir: File
  private val json = Json {
    ignoreUnknownKeys = true
    encodeDefaults = true
  }

  @Before
  fun setUp() {
    Dispatchers.setMain(testDispatcher)
    tempDir = Files.createTempDirectory("miyuki_cross_stress_android_").toFile()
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
    override fun start(
      onLumaFrame: (ByteArray, Int, Int, Long) -> Unit,
      onActiveChanged: (Boolean) -> Unit,
      onError: (String) -> Unit
    ): Boolean {
      startCount++
      isSessionOpen = true
      onActiveChanged(true)
      return true
    }

    override fun stopSynchronously() {
      stopCount++
      isSessionOpen = false
    }
  }

  private class DummyLifecycleOwner : LifecycleOwner {
    override val lifecycle: Lifecycle = LifecycleRegistry(this)
  }

  @Test
  fun rapidCrossFeatureSwitch_enforcesPriorityThermalPrivacyAndDesktopLanSyncRoundtrip() = runTest {
    val app = createTestApp()
    val repo = DataRepository(app, CryptoManager(context = null), ioDispatcher = testDispatcher)
    val rag = LocalRagStudyEngine(repo) { 1766000000000L }
    val vm = MainScreenViewModel(app, repo, ragStudyEngine = rag, ioDispatcher = testDispatcher)
    advanceUntilIdle()

    // Privacy invariant: front-camera gesture mirror MUST default strictly OFF
    assertFalse("Front-camera gesture mirror must default strictly OFF", vm.interactivePlay.state.value.frontCameraGestureMirrorEnabled)
    assertFalse(vm.interactivePlay.state.value.isGestureMirrorActive)

    var maxObservedXp = vm.uiState.value.bondState.trustXp

    // 1. Touch zones
    vm.interactivePlay.triggerTouchZone("cheekLeft")
    vm.interactivePlay.triggerTouchZone("handRight")
    vm.interactivePlay.triggerTouchZone("headpat")
    val noseReaction = vm.interactivePlay.resolveTouchReaction("noseBoop")
    assertEquals("surprised", noseReaction.first)
    assertTrue("Touch zones should advance Bond XP", vm.uiState.value.bondState.trustXp >= maxObservedXp)
    maxObservedXp = vm.uiState.value.bondState.trustXp

    // 2. Finger toy
    vm.interactivePlay.selectToy("firefly")
    vm.interactivePlay.updateToyPointer(0.35f, -0.25f)
    assertEquals("firefly", vm.interactivePlay.state.value.activeToy)
    assertEquals("none", vm.interactivePlay.state.value.activeProp)

    // 3. Hand prop (PropUse > ToyPlay: clears active firefly toy cleanly!)
    vm.interactivePlay.selectHandProp("plushie")
    assertEquals("plushie", vm.interactivePlay.state.value.activeProp)
    assertEquals("none", vm.interactivePlay.state.value.activeToy)
    assertTrue("Handing prop must never lose Bond XP", vm.uiState.value.bondState.trustXp >= maxObservedXp)
    maxObservedXp = vm.uiState.value.bondState.trustXp

    // 4. AR Desk tap-to-walk (AR Walk > PropUse > ToyPlay: clears active plushie prop & toy!)
    vm.updateSettings(vm.uiState.value.settings.copy(environmentPreset = "AR Desk Mode"))
    vm.interactivePlay.walkToArPoint(0.60f, -0.35f)
    assertTrue(vm.interactivePlay.state.value.isArWalking)
    assertEquals("none", vm.interactivePlay.state.value.activeProp)
    assertEquals("none", vm.interactivePlay.state.value.activeToy)

    // 5. RPS (DeskActivity > AR Walk/Prop/Toy: yields AR walk & props cleanly + awards Bond XP!)
    val rpsStart = vm.cozyActivities.startRpsMatch()
    assertTrue(rpsStart.isActive)
    assertFalse("RPS must cancel active AR walk", vm.interactivePlay.state.value.isArWalking)
    assertEquals("none", vm.interactivePlay.state.value.activeProp)
    assertEquals("none", vm.interactivePlay.state.value.activeToy)
    vm.cozyActivities.playRpsMove(RpsMove.ROCK, forcedMiyukiMove = RpsMove.SCISSORS)
    val rpsDone = vm.cozyActivities.playRpsMove(RpsMove.PAPER, forcedMiyukiMove = RpsMove.ROCK)
    assertTrue(rpsDone.isComplete)
    assertTrue("RPS completion must award Bond XP", vm.uiState.value.bondState.trustXp > maxObservedXp)
    maxObservedXp = vm.uiState.value.bondState.trustXp

    // 6. RAG Trivia (DeskActivity mutual exclusion: deactivates prior RPS + runs Trivia + awards Bond XP!)
    val studyDoc = rag.ingestText(
      "companion_stress.md",
      "# Spaced Repetition\nSpaced repetition schedules active recall reviews across expanding intervals.\n## Vulkan\nVulkan reduces CPU draw call overhead on mobile GPUs.",
      "md"
    ).getOrThrow()
    val triviaStart = vm.cozyActivities.startTriviaBlitz(durationSec = 60, docIdFilter = studyDoc.docId)
    assertTrue(triviaStart.isActive)
    assertFalse("Starting RAG Trivia must deactivate prior RPS state", vm.cozyActivities.state.value.rps.isActive)
    assertNotNull(triviaStart.currentCard)
    repeat(5) {
      val card = vm.cozyActivities.state.value.trivia.currentCard ?: return@repeat
      vm.cozyActivities.submitTriviaAnswer(card.answer)
    }
    assertTrue(vm.cozyActivities.state.value.trivia.isComplete)
    assertTrue("Trivia completion must award Bond XP", vm.uiState.value.bondState.trustXp > maxObservedXp)
    maxObservedXp = vm.uiState.value.bondState.trustXp

    // 7. Front-Camera Gesture Mirror opt-in + automatic AR Desk exit (strict mutual exclusion!)
    val fakeCamera = FakeCameraBackend()
    val lifecycleOwner = DummyLifecycleOwner()
    val mirrorCtrl = OnDeviceGestureMirrorController(
      backend = fakeCamera,
      analyzer = GestureMirrorAnalyzer(),
      onGestureDetected = { vm.interactivePlay.onGestureMirrorDetected(it) },
      onActiveChanged = { vm.interactivePlay.onGestureMirrorActiveChanged(it) },
      onError = { vm.interactivePlay.onGestureMirrorError(it) }
    )
    mirrorCtrl.onStateChanged(lifecycleOwner, Lifecycle.Event.ON_RESUME)

    assertTrue(vm.interactivePlay.setFrontCameraGestureMirrorEnabled(true))
    assertEquals("Studio Dark", vm.uiState.value.settings.environmentPreset)
    mirrorCtrl.updateState(
      userOptedIn = vm.interactivePlay.state.value.frontCameraGestureMirrorEnabled,
      isArDeskActive = vm.uiState.value.settings.environmentPreset == "AR Desk Mode",
      isSevereThermal = vm.interactivePlay.state.value.performanceTier == "severe"
    )
    assertTrue(fakeCamera.isSessionOpen)
    assertTrue(vm.interactivePlay.state.value.isGestureMirrorActive)

    // 8. AR Desk mutual exclusion: re-entering AR Desk immediately turns OFF Front-Camera Gesture Mirror!
    vm.updateSettings(vm.uiState.value.settings.copy(environmentPreset = "AR Desk Mode"))
    assertFalse(vm.interactivePlay.state.value.frontCameraGestureMirrorEnabled)
    assertFalse(vm.interactivePlay.state.value.isGestureMirrorActive)
    mirrorCtrl.updateState(
      userOptedIn = vm.interactivePlay.state.value.frontCameraGestureMirrorEnabled,
      isArDeskActive = true,
      isSevereThermal = false
    )
    assertFalse("Rear AR Desk must synchronously close front camera backend", fakeCamera.isSessionOpen)

    // 9. Severe thermal tier auto-pause (re-enable mirror outside AR, then trigger severe thermal!)
    assertTrue(vm.interactivePlay.setFrontCameraGestureMirrorEnabled(true))
    mirrorCtrl.updateState(userOptedIn = true, isArDeskActive = false, isSevereThermal = false)
    assertTrue(fakeCamera.isSessionOpen)

    vm.interactivePlay.onThermalTierChanged("moderate")
    assertEquals("moderate", vm.interactivePlay.state.value.performanceTier)
    assertTrue(vm.interactivePlay.state.value.frontCameraGestureMirrorEnabled)

    vm.interactivePlay.onThermalTierChanged("moderate_30")
    assertEquals("moderate_30", vm.interactivePlay.state.value.performanceTier)

    vm.interactivePlay.onThermalTierChanged("severe")
    assertEquals("severe", vm.interactivePlay.state.value.performanceTier)
    assertFalse("Severe thermal tier must auto-pause gesture mirror", vm.interactivePlay.state.value.frontCameraGestureMirrorEnabled)
    assertFalse(vm.interactivePlay.state.value.isGestureMirrorActive)
    assertTrue(vm.interactivePlay.state.value.isGestureMirrorPausedByThermal)
    mirrorCtrl.updateState(userOptedIn = false, isArDeskActive = false, isSevereThermal = true)
    assertFalse("Severe thermal tier must close camera backend synchronously", fakeCamera.isSessionOpen)
    assertFalse("Re-enabling gesture mirror must be refused during severe thermal tier", vm.interactivePlay.setFrontCameraGestureMirrorEnabled(true))

    // Also verify higher-priority GroupDance & AsmrHeadRest yield AND reject lower-priority interactive/activity starts
    vm.interactivePlay.onThermalTierChanged("nominal")
    vm.interactivePlay.selectHandProp("teacup")
    vm.startGroupDance()
    assertTrue(vm.uiState.value.isGroupDanceActive)
    assertEquals("none", vm.interactivePlay.state.value.activeProp)
    assertEquals("none", vm.interactivePlay.state.value.activeToy)
    assertFalse(vm.cozyActivities.state.value.trivia.isActive)
    assertFalse(vm.cozyActivities.state.value.rps.isActive)
    // Lower-priority interactive / activity / story starts must be rejected while GroupDance is active
    vm.interactivePlay.selectHandProp("snack")
    vm.interactivePlay.selectToy("firefly")
    vm.cozyActivities.startRpsMatch()
    vm.cozyActivities.startTriviaBlitz()
    vm.startTimeOfDayStory()
    assertEquals("none", vm.interactivePlay.state.value.activeProp)
    assertEquals("none", vm.interactivePlay.state.value.activeToy)
    assertFalse(vm.cozyActivities.state.value.rps.isActive)
    assertFalse(vm.cozyActivities.state.value.trivia.isActive)
    assertFalse(vm.uiState.value.storyState.isActive)
    vm.stopGroupDance()

    vm.interactivePlay.selectToy("paperPlane")
    vm.setActivity("AsmrHeadRest")
    assertEquals("AsmrHeadRest", vm.uiState.value.activeActivity)
    assertEquals("none", vm.interactivePlay.state.value.activeToy)
    assertEquals("none", vm.interactivePlay.state.value.activeProp)
    assertNull(vm.interactivePlay.state.value.lastTouchZone)
    vm.interactivePlay.selectToy("firefly")
    vm.interactivePlay.selectHandProp("teacup")
    vm.cozyActivities.startRpsMatch()
    assertEquals("none", vm.interactivePlay.state.value.activeToy)
    assertEquals("none", vm.interactivePlay.state.value.activeProp)
    assertFalse(vm.cozyActivities.state.value.rps.isActive)
    vm.setActivity("SeatedIdle")

    // 10. Desktop-format LAN Sync bundle merge roundtrip (Protocol v2 AES-256-CBC + HMAC-SHA256)
    val androidLocalBundle = repo.exportSyncBundle().copy(
      companionBondState = vm.uiState.value.bondState
    )
    val desktopHigherXp = maxObservedXp + 420
    val desktopUpdatedMs = maxOf(
      System.currentTimeMillis(),
      androidLocalBundle.companionBondState?.stateUpdatedUtcMs ?: 0L
    ) + 60_000L
    val desktopJson = """
      {
        "schemaVersion": 2,
        "exportedAtMs": $desktopUpdatedMs,
        "settings": { "characterName": "Miyuki", "backdropPreset": "Cozy Study Desk" },
        "pinnedMemories": ["Desktop note: loves matcha"],
        "memoryBlocks": [],
        "chatHistory": [],
        "companionBondState": {
          "mood": "Joyful",
          "moodScore01": 0.91,
          "energy01": 0.88,
          "trustXp": $desktopHigherXp,
          "bondLevel": 4,
          "dailyStreakDays": 5,
          "lastInteractionUtcMs": ${desktopUpdatedMs - 5_000L},
          "stateUpdatedUtcMs": $desktopUpdatedMs,
          "unlockedRewardIds": ["bond_ep_lv2_starlight_tea", "bond_prop_lv2_starlight_lantern", "bond_ep_lv4_rooftop_duet", "bond_ribbon_lv4_velvet_accent"],
          "routineOverride": "Morning"
        }
      }
    """.trimIndent()

    // Encrypt & decrypt using Protocol v2 authenticated envelope (byte-identical to Desktop LanSyncCrypto.cs)
    val masterKey = ByteArray(32) { (0x10 + it).toByte() }
    val sessionId = "stress_sync_sid"
    val nowMs = desktopUpdatedMs + 5_000L
    val envelope = LanSyncCrypto.encryptEnvelope(
      masterKey = masterKey,
      sessionId = sessionId,
      direction = LanSyncCrypto.DIRECTION_DESKTOP_TO_CLIENT,
      timestampMs = nowMs,
      plaintextJson = desktopJson
    )
    val decryptedDesktopJson = LanSyncCrypto.decryptEnvelope(
      masterKey = masterKey,
      expectedSessionId = sessionId,
      expectedDirection = LanSyncCrypto.DIRECTION_DESKTOP_TO_CLIENT,
      envelopeJson = LanSyncCrypto.encodeEnvelopeJson(envelope),
      nowUtcMs = nowMs + 1000L,
      seenNonces = mutableSetOf()
    ).getOrThrow()

    val desktopBundle = json.decodeFromString<CompanionSyncBundle>(decryptedDesktopJson)
    val (mergedOnce, _) = LanSyncMergeEngine.mergeBundles(androidLocalBundle, desktopBundle)
    val (mergedTwice, _) = LanSyncMergeEngine.mergeBundles(mergedOnce, desktopBundle)

    val mergedBond = requireNotNull(mergedOnce.companionBondState) { "Merged bundle must contain companionBondState" }
    assertEquals("Bond XP must take max with zero XP loss", desktopHigherXp, mergedBond.trustXp)
    assertTrue("Bond level must be >= 4", mergedBond.bondLevel >= 4)
    assertEquals(5, mergedBond.dailyStreakDays)
    assertTrue(mergedBond.unlockedRewardIds.contains("bond_ribbon_lv4_velvet_accent"))
    assertEquals("Joyful", mergedBond.mood)
    assertEquals("Morning", mergedBond.routineOverride)

    // Idempotency: re-merging identical Desktop bundle yields identical bond state
    assertEquals(mergedOnce.companionBondState, mergedTwice.companionBondState)

    // Backward compatibility: legacy v1 JSON lacking companionBondState decodes and merges cleanly without XP loss
    val legacyV1Json = """{"schemaVersion":1,"exportedAtMs":1765000000000,"pinnedMemories":["Legacy v1 memory"]}"""
    val legacyBundle = json.decodeFromString<CompanionSyncBundle>(legacyV1Json)
    val (mergedWithV1, _) = LanSyncMergeEngine.mergeBundles(mergedOnce, legacyBundle)
    val v1Bond = requireNotNull(mergedWithV1.companionBondState) { "v1 merge must preserve companionBondState" }
    assertEquals("Merging legacy v1 bundle must preserve earned Bond XP", desktopHigherXp, v1Bond.trustXp)
    assertTrue(mergedWithV1.pinnedMemories.contains("Legacy v1 memory"))

    // Verify front-camera privacy default-OFF survives settings serialization & fresh ViewModel hydration
    val serializedSettings = json.encodeToString(CompanionSettings())
    assertFalse(serializedSettings.contains("frontCameraGestureMirror"))
    val freshVm = MainScreenViewModel(app, repo, ragStudyEngine = rag, ioDispatcher = testDispatcher)
    advanceUntilIdle()
    assertFalse("Fresh ViewModel must ALWAYS boot with gesture mirror OFF", freshVm.interactivePlay.state.value.frontCameraGestureMirrorEnabled)
  }

  private class InMemoryPrefs : SharedPreferences {
    private val map = mutableMapOf<String, Any?>()
    override fun getAll(): MutableMap<String, *> = map.toMutableMap()
    override fun getString(key: String?, defValue: String?): String? = map[key] as? String ?: defValue
    @Suppress("UNCHECKED_CAST")
    override fun getStringSet(key: String?, defValues: MutableSet<String>?): MutableSet<String>? =
      (map[key] as? MutableSet<String>) ?: defValues
    override fun getInt(key: String?, defValue: Int): Int = map[key] as? Int ?: defValue
    override fun getLong(key: String?, defValue: Long): Long = map[key] as? Long ?: defValue
    override fun getFloat(key: String?, defValue: Float): Float = map[key] as? Float ?: defValue
    override fun getBoolean(key: String?, defValue: Boolean): Boolean = map[key] as? Boolean ?: defValue
    override fun contains(key: String?): Boolean = map.containsKey(key)
    override fun registerOnSharedPreferenceChangeListener(listener: SharedPreferences.OnSharedPreferenceChangeListener?) {}
    override fun unregisterOnSharedPreferenceChangeListener(listener: SharedPreferences.OnSharedPreferenceChangeListener?) {}
    override fun edit(): SharedPreferences.Editor = object : SharedPreferences.Editor {
      private val pending = mutableMapOf<String, Any?>()
      private val removals = mutableSetOf<String>()
      private var clearAll = false
      override fun putString(key: String?, value: String?): SharedPreferences.Editor = apply { if (key != null) pending[key] = value }
      override fun putStringSet(key: String?, values: MutableSet<String>?): SharedPreferences.Editor = apply { if (key != null) pending[key] = values }
      override fun putInt(key: String?, value: Int): SharedPreferences.Editor = apply { if (key != null) pending[key] = value }
      override fun putLong(key: String?, value: Long): SharedPreferences.Editor = apply { if (key != null) pending[key] = value }
      override fun putFloat(key: String?, value: Float): SharedPreferences.Editor = apply { if (key != null) pending[key] = value }
      override fun putBoolean(key: String?, value: Boolean): SharedPreferences.Editor = apply { if (key != null) pending[key] = value }
      override fun remove(key: String?): SharedPreferences.Editor = apply { if (key != null) removals.add(key) }
      override fun clear(): SharedPreferences.Editor = apply { clearAll = true }
      override fun commit(): Boolean { apply(); return true }
      override fun apply() {
        if (clearAll) map.clear()
        removals.forEach { map.remove(it) }
        map.putAll(pending)
      }
    }
  }
}

package com.joyfulpascal.companion.ui.main

import android.app.Application
import android.content.Context
import android.content.SharedPreferences
import androidx.lifecycle.ViewModel
import com.joyfulpascal.companion.data.CryptoManager
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.data.EmotionGestureParser
import com.joyfulpascal.companion.ui.components.VrmViewportController
import java.io.File
import java.nio.file.Files
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.test.StandardTestDispatcher
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlinx.coroutines.test.advanceTimeBy
import kotlinx.coroutines.test.advanceUntilIdle
import kotlinx.coroutines.test.resetMain
import kotlinx.coroutines.test.runTest
import kotlinx.coroutines.test.setMain
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertSame
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test

@OptIn(ExperimentalCoroutinesApi::class)
class MainScreenViewModelTest {

  private val testDispatcher = UnconfinedTestDispatcher()
  private lateinit var tempDir: File

  @Before
  fun setUp() {
    Dispatchers.setMain(testDispatcher)
    tempDir = Files.createTempDirectory("miyuki_vm_test_").toFile()
  }

  @After
  fun tearDown() {
    Dispatchers.resetMain()
    tempDir.deleteRecursively()
  }

  private fun createTestApplication(): Application {
    val prefs = InMemorySharedPreferences()
    return object : Application() {
      override fun getApplicationContext(): Context = this
      override fun getFilesDir(): File = tempDir
      override fun getSharedPreferences(name: String?, mode: Int): SharedPreferences = prefs
    }
  }

  @Test
  fun parseExplicitEmotionAndGestureTags() {
    val raw = "[emotion:happy][gesture:Wave] Welcome back! I'm running on your Pixel 10 Pro XL."
    val parsed = EmotionGestureParser.parse(raw)
    assertEquals("happy", parsed.emotion)
    assertEquals("Wave", parsed.gesture)
    assertEquals("Welcome back! I'm running on your Pixel 10 Pro XL.", parsed.cleanText)
  }

  @Test
  fun parseSentimentFallbackWhenTagsOmitted() {
    val raw = "Oh! You really surprised me with that question!"
    val parsed = EmotionGestureParser.parse(raw)
    assertEquals("surprised", parsed.emotion)
  }

  @Test
  fun resolveModelLoadTarget_handlesBundledV1V2AndCustomModels() {
    val customDir = File(tempDir, "custom_models").apply { mkdirs() }

    assertNull(DataRepository.resolveModelLoadTarget("", customDir))
    assertNull(DataRepository.resolveModelLoadTarget("shiba_miyuki.vrm", customDir))

    val mobileV2 = DataRepository.resolveModelLoadTarget("shiba_miyuki_v2_mobile.vrm", customDir)
    assertEquals(
      Pair(
        "https://appassets.androidplatform.net/assets/models/shiba_miyuki_v2_mobile.vrm",
        "shiba_miyuki_v2_mobile.vrm"
      ),
      mobileV2
    )

    assertNull(DataRepository.resolveModelLoadTarget("custom_avatar.vrm", customDir))

    val customFile = File(customDir, "user_loaded_model.vrm").apply { writeBytes(byteArrayOf(1, 2, 3)) }
    val resolvedCustom = DataRepository.resolveModelLoadTarget("custom_avatar.vrm", customDir)
    assertEquals("custom_avatar.vrm", resolvedCustom?.second)
    assertEquals(
      "https://appassets.androidplatform.net/custom-models/user_loaded_model.vrm?t=${customFile.lastModified()}",
      resolvedCustom?.first
    )
  }

  @Test
  fun viewModel_studioControlsUpdateStateAndValidateEnums() {
    val app = createTestApplication()
    val vm = MainScreenViewModel(app, repository = DataRepository(app, CryptoManager(context = null), ioDispatcher = testDispatcher), ioDispatcher = testDispatcher)

    assertEquals("shiba_miyuki.vrm", vm.uiState.value.settings.activeModelSource)
    assertEquals("Auto", vm.uiState.value.settings.workPeriod)
    assertEquals("Clear", vm.uiState.value.settings.weatherPreset)
    assertEquals("SeatedIdle", vm.uiState.value.activeActivity)

    vm.switchBundledModel("shiba_miyuki_v2_mobile.vrm")
    assertEquals("shiba_miyuki_v2_mobile.vrm", vm.uiState.value.settings.activeModelSource)

    vm.switchBundledModel("unknown_model.vrm")
    assertEquals("shiba_miyuki.vrm", vm.uiState.value.settings.activeModelSource)

    vm.setWorkPeriod("sunset")
    assertEquals("Sunset", vm.uiState.value.settings.workPeriod)
    vm.setWorkPeriod("invalid_period")
    assertEquals("Auto", vm.uiState.value.settings.workPeriod)

    vm.setWeatherPreset("cherry_blossoms")
    assertEquals("CherryBlossoms", vm.uiState.value.settings.weatherPreset)
    vm.setWeatherPreset("invalid_weather")
    assertEquals("Clear", vm.uiState.value.settings.weatherPreset)

    vm.setActivity("asmr_head_rest")
    assertEquals("AsmrHeadRest", vm.uiState.value.activeActivity)
    vm.setActivity("working-focus")
    assertEquals("WorkingFocus", vm.uiState.value.activeActivity)
    vm.setActivity("bogus_activity")
    assertEquals("SeatedIdle", vm.uiState.value.activeActivity)
  }

  @Test
  fun viewModel_onModelLoadedRestoresExplicitActivityAndPersistsSettings() {
    val sharedPrefs = InMemorySharedPreferences()
    val app = object : Application() {
      override fun getApplicationContext(): Context = this
      override fun getFilesDir(): File = tempDir
      override fun getSharedPreferences(name: String?, mode: Int): SharedPreferences = sharedPrefs
    }
    val vm = MainScreenViewModel(app, repository = DataRepository(app, CryptoManager(context = null), ioDispatcher = testDispatcher), ioDispatcher = testDispatcher)
    vm.switchBundledModel("shiba_miyuki_v2_mobile.vrm")
    vm.setWorkPeriod("Sunset")
    vm.setWeatherPreset("CherryBlossoms")
    vm.setActivity("AsmrHeadRest")

    vm.viewportController.pendingScripts.clear()
    vm.onModelLoaded(com.joyfulpascal.companion.data.ModelStats(fileName = "shiba_miyuki_v2_mobile.vrm"))

    val dispatched = vm.viewportController.pendingScripts.joinToString("\n")
    org.junit.Assert.assertTrue(
      "onModelLoaded must restore active explicit activity AsmrHeadRest",
      dispatched.contains("""setActivity("AsmrHeadRest")""")
    )
    org.junit.Assert.assertFalse(
      "onModelLoaded must not overwrite explicit activity with setGesture(\"Idle\")",
      dispatched.contains("""setGesture("Idle"""")
    )

    // Verify DataRepository instance resolves mobile v2 bundled URL
    val repo = DataRepository(app)
    assertEquals(
      Pair(
        "https://appassets.androidplatform.net/assets/models/shiba_miyuki_v2_mobile.vrm",
        "shiba_miyuki_v2_mobile.vrm"
      ),
      repo.resolveModelLoadTarget("shiba_miyuki_v2_mobile.vrm")
    )
    assertNull(repo.resolveModelLoadTarget("shiba_miyuki.vrm"))
  }

  @Test
  fun viewModelFactory_injectsDependenciesAndRejectsUnknownViewModel() {
    val app = createTestApplication()
    val customController = VrmViewportController()
    val customRepo = DataRepository(app, CryptoManager(context = null), ioDispatcher = testDispatcher)
    val factory = MainScreenViewModelFactory(
      application = app,
      repositoryFactory = { customRepo },
      viewportControllerFactory = { customController },
      ioDispatcher = testDispatcher
    )

    val vm = factory.create(MainScreenViewModel::class.java)
    assertSame(customController, vm.viewportController)

    class DummyVm : ViewModel()
    assertThrows(IllegalArgumentException::class.java) {
      factory.create(DummyVm::class.java)
    }
  }

  @Test
  fun viewModel_vrmaDanceBridgeCallbacksUpdatePlaybackStateAndErrors() {
    val app = createTestApplication()
    val vm = MainScreenViewModel(app, repository = DataRepository(app, CryptoManager(context = null), ioDispatcher = testDispatcher), ioDispatcher = testDispatcher)

    assertFalse(vm.uiState.value.isVrmaDancePlaying)

    // JS notifies dance started
    vm.viewportController.notifyVrmaDanceStateChanged("""{"playing":true,"name":"Idol Spin"}""")
    assertTrue(vm.uiState.value.isVrmaDancePlaying)
    assertEquals("Idol Spin", vm.uiState.value.activeVrmaDanceName)

    // JS notifies non-looping dance finished
    vm.viewportController.notifyVrmaDanceStateChanged("""{"playing":false,"name":""}""")
    assertFalse(vm.uiState.value.isVrmaDancePlaying)
    assertTrue(vm.uiState.value.statusBannerMessage?.contains("Dance finished") == true)

    // JS notifies dance error
    vm.viewportController.notifyVrmaDanceStateChanged("""{"playing":true,"name":"Broken"}""")
    assertTrue(vm.uiState.value.isVrmaDancePlaying)
    vm.viewportController.notifyVrmaDanceError("Invalid VRMA file: missing VRMC_vrm_animation data.")
    assertFalse(vm.uiState.value.isVrmaDancePlaying)
    assertEquals(
      "Dance error: Invalid VRMA file: missing VRMC_vrm_animation data.",
      vm.uiState.value.statusBannerMessage
    )
  }

  @Test
  fun viewModel_rosterSelectionDeletionAndGroupDanceSyncViewport() {
    val app = createTestApplication()
    val repo = DataRepository(app, CryptoManager(context = null), ioDispatcher = testDispatcher)
    val vm = MainScreenViewModel(app, repository = repo, ioDispatcher = testDispatcher)

    vm.selectRosterCharacter("aria_co")
    assertEquals("aria_co", vm.uiState.value.characterRoster.activeCharacterId)
    assertEquals("shiba_miyuki_v2_mobile.vrm", vm.uiState.value.settings.activeModelSource)
    assertEquals("SemiRealisticPBR", vm.uiState.value.settings.avatarRenderStyle)

    vm.deleteRosterCharacter("aria_co")
    assertEquals("miyuki_primary", vm.uiState.value.characterRoster.activeCharacterId)
    assertEquals("shiba_miyuki.vrm", vm.uiState.value.settings.activeModelSource)
    assertEquals("AnimeToon", vm.uiState.value.settings.avatarRenderStyle)

    vm.setGroupFormation("VShape")
    vm.setGroupSyncPattern("CanonWave", 0.5f)
    vm.setGroupSquadCount(3)
    vm.startGroupDance()
    assertTrue(vm.uiState.value.isGroupDanceActive)
    val dispatched = vm.viewportController.pendingScripts.joinToString("\n")
    assertTrue(dispatched.contains("""setGroupFormation("VShape")"""))
    assertTrue(dispatched.contains("""setGroupSyncPattern("CanonWave", 0.5)"""))
    assertTrue(dispatched.contains("setGroupDanceSquad("))

    vm.stopGroupDance()
    assertFalse(vm.uiState.value.isGroupDanceActive)
  }

  @Test
  fun viewModel_coldStartHydrateDoesNotClobberEarlyRosterOrSettingsMutations() = runTest {
    val pausedIo = StandardTestDispatcher(testScheduler)
    val app = createTestApplication()
    val repo = DataRepository(app, CryptoManager(context = null), ioDispatcher = pausedIo)
    val vm = MainScreenViewModel(app, repository = repo, ioDispatcher = pausedIo)

    // Mutate roster & settings BEFORE cold-start IO hydration runs
    vm.selectRosterCharacter("aria_co")
    vm.setWorkPeriod("Sunset")
    assertEquals("aria_co", vm.uiState.value.characterRoster.activeCharacterId)
    assertEquals("shiba_miyuki_v2_mobile.vrm", vm.uiState.value.settings.activeModelSource)

    // Now let cold-start IO hydration run to completion
    advanceUntilIdle()

    // Early user mutations must NOT be overwritten by stale defaults loaded from disk
    assertEquals("aria_co", vm.uiState.value.characterRoster.activeCharacterId)
    assertEquals("shiba_miyuki_v2_mobile.vrm", vm.uiState.value.settings.activeModelSource)
    assertEquals("SemiRealisticPBR", vm.uiState.value.settings.avatarRenderStyle)
    assertEquals("Sunset", vm.uiState.value.settings.workPeriod)
  }

  @Test
  fun viewModel_singingDoesNotDuckSoundscape_andBrokenCustomModelRevertsOnError() {
    val app = createTestApplication()
    val repo = DataRepository(app, CryptoManager(context = null), ioDispatcher = testDispatcher)
    val vm = MainScreenViewModel(app, repository = repo, ioDispatcher = testDispatcher)

    // 1. Singing must NOT trigger soundscape TTS ducking
    vm.startSinging()
    assertFalse(vm.uiState.value.soundscapeState.isDucking)
    vm.stopSinging()

    // 2. Photo-only send helper defaults empty text to "Explain this image." when photo attached
    assertEquals("Explain this image.", vm.resolveSendPrompt("   ", hasAttachedPhoto = true, isTouchAction = false))
    assertEquals("", vm.resolveSendPrompt("   ", hasAttachedPhoto = false, isTouchAction = false))
    assertEquals("", vm.resolveSendPrompt("   ", hasAttachedPhoto = true, isTouchAction = true))
    assertEquals("Solve this integral", vm.resolveSendPrompt("  Solve this integral ", hasAttachedPhoto = true, isTouchAction = false))

    // 3. Renderer memory-pressure recovery preserves selected v2 model
    vm.switchBundledModel(DataRepository.MOBILE_V2_BUNDLED_MODEL)
    assertEquals(DataRepository.MOBILE_V2_BUNDLED_MODEL, vm.uiState.value.settings.activeModelSource)
    vm.onModelError("3D renderer recovered after memory pressure")
    assertEquals(DataRepository.MOBILE_V2_BUNDLED_MODEL, vm.uiState.value.settings.activeModelSource)

    // 4. Actual model load error reverts broken custom activeModelSource back to default Miyuki
    vm.updateSettings(vm.uiState.value.settings.copy(activeModelSource = "broken_custom.vrm"))
    assertEquals("broken_custom.vrm", vm.uiState.value.settings.activeModelSource)
    vm.onModelError("Failed to parse VRM buffer")
    assertEquals(DataRepository.DEFAULT_BUNDLED_MODEL, vm.uiState.value.settings.activeModelSource)
    assertTrue(vm.uiState.value.statusBannerMessage?.contains("Reverted") == true)
  }

  @Test
  fun viewModel_rosterOffMainThreadPersistenceAndCanonLagDebounce() = runTest {
    val pausedIo = StandardTestDispatcher(testScheduler)
    val app = createTestApplication()
    val repo = DataRepository(app, CryptoManager(context = null), ioDispatcher = pausedIo)
    val vm = MainScreenViewModel(app, repository = repo, ioDispatcher = pausedIo)

    // Rapid canon beat lag slider updates update UI state synchronously on Main
    vm.setGroupCanonBeatLag(0.25f)
    vm.setGroupCanonBeatLag(0.75f)
    vm.setGroupCanonBeatLag(1.25f)
    assertEquals(1.25f, vm.uiState.value.characterRoster.groupConfig.canonBeatLag, 1e-4f)

    // Before the 200ms debounce window elapses, encrypted disk store still has default 0.5f
    advanceTimeBy(100L)
    assertEquals(0.5f, repo.loadRosterStore().groupConfig.canonBeatLag, 1e-4f)

    // After debounce completes on ioDispatcher, the latest lag value is persisted
    advanceUntilIdle()
    assertEquals(1.25f, repo.loadRosterStore().groupConfig.canonBeatLag, 1e-4f)
  }

  private class InMemorySharedPreferences : SharedPreferences {
    private val data = mutableMapOf<String, Any?>()

    override fun getAll(): MutableMap<String, *> = data.toMutableMap()
    override fun getString(key: String?, defValue: String?): String? = data[key] as? String ?: defValue
    @Suppress("UNCHECKED_CAST")
    override fun getStringSet(key: String?, defValues: MutableSet<String>?): MutableSet<String>? =
      (data[key] as? MutableSet<String>) ?: defValues
    override fun getInt(key: String?, defValue: Int): Int = data[key] as? Int ?: defValue
    override fun getLong(key: String?, defValue: Long): Long = data[key] as? Long ?: defValue
    override fun getFloat(key: String?, defValue: Float): Float = data[key] as? Float ?: defValue
    override fun getBoolean(key: String?, defValue: Boolean): Boolean = data[key] as? Boolean ?: defValue
    override fun contains(key: String?): Boolean = data.containsKey(key)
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
        if (clearAll) data.clear()
        removals.forEach { data.remove(it) }
        data.putAll(pending)
      }
    }
  }
}

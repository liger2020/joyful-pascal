package com.joyfulpascal.companion

import android.app.Application
import android.content.Context
import android.content.SharedPreferences
import com.joyfulpascal.companion.ai.StudyImageDecoder
import com.joyfulpascal.companion.data.CryptoManager
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.ui.components.MiyukiBridgeScriptBuilder
import com.joyfulpascal.companion.ui.components.SnapshotCapturedPayload
import com.joyfulpascal.companion.ui.components.VrmViewportController
import com.joyfulpascal.companion.ui.main.MainScreenViewModel
import java.io.File
import java.nio.file.Files
import java.util.Base64
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlinx.coroutines.test.advanceUntilIdle
import kotlinx.coroutines.test.resetMain
import kotlinx.coroutines.test.runTest
import kotlinx.coroutines.test.setMain
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test

@OptIn(ExperimentalCoroutinesApi::class)
class SecurityAuditRoundS2AndroidTest {

  private val testDispatcher = UnconfinedTestDispatcher()
  private lateinit var tempDir: File

  @Before
  fun setUp() {
    Dispatchers.setMain(testDispatcher)
    tempDir = Files.createTempDirectory("miyuki_s2_sec_").toFile()
  }

  @After
  fun tearDown() {
    Dispatchers.resetMain()
    tempDir.deleteRecursively()
  }

  private fun createTestApp(): Pair<Application, InMemoryPrefsS2> {
    val prefs = InMemoryPrefsS2()
    val app = object : Application() {
      override fun getApplicationContext(): Context = this
      override fun getFilesDir(): File = tempDir
      override fun getSharedPreferences(name: String?, mode: Int): SharedPreferences = prefs
    }
    return app to prefs
  }

  @Test
  fun studyImageDecoder_downsamplesExtremeAspectRatioAndRejectsPixelBombs() {
    val sampleWide = StudyImageDecoder.calculateInSampleSize(16384, 64, 1024)
    val sampleTall = StudyImageDecoder.calculateInSampleSize(64, 16384, 1024)
    assertTrue("Extreme wide aspect ratio must downsample >= 8x, got $sampleWide", sampleWide >= 8)
    assertTrue("Extreme tall aspect ratio must downsample >= 8x, got $sampleTall", sampleTall >= 8)

    assertTrue(
      "65536x65536 pixel bomb must be rejected before decode",
      StudyImageDecoder.validateImageBounds(65536, 65536).isFailure
    )
    assertTrue(
      "65536x64 dimension bomb (>16384 px) must be rejected",
      StudyImageDecoder.validateImageBounds(65536, 64).isFailure
    )
    assertTrue(
      "9000x9000 (81 MP > 64 MP) must be rejected",
      StudyImageDecoder.validateImageBounds(9000, 9000).isFailure
    )
    assertTrue(
      "Zero/negative dimensions must be rejected",
      StudyImageDecoder.validateImageBounds(0, 100).isFailure
    )
    assertTrue(
      "Normal 1920x1080 image bounds must pass",
      StudyImageDecoder.validateImageBounds(1920, 1080).isSuccess
    )
  }

  @Test
  fun bridgeScriptBuilder_rejectsEncodedTraversalOnAllCustomAssetUrls() {
    // Custom dance URLs
    assertFalse(
      MiyukiBridgeScriptBuilder.isValidCustomDanceUrl(
        "https://appassets.androidplatform.net/custom-dances/%2e%2e%2fsecret.vrma"
      )
    )
    assertFalse(
      MiyukiBridgeScriptBuilder.isValidCustomDanceUrl(
        "https://appassets.androidplatform.net/custom-dances/.hidden.vrma"
      )
    )
    assertFalse(
      MiyukiBridgeScriptBuilder.isValidCustomDanceUrl(
        "https://appassets.androidplatform.net/custom-dances/sub/dance.vrma"
      )
    )
    assertTrue(
      MiyukiBridgeScriptBuilder.isValidCustomDanceUrl(
        "https://appassets.androidplatform.net/custom-dances/dance_1700_idol.vrma"
      )
    )

    // Model URLs (bundled + custom)
    assertFalse(
      MiyukiBridgeScriptBuilder.isValidModelUrl("https://evil.com/assets/models/shiba_miyuki.vrm")
    )
    assertFalse(
      MiyukiBridgeScriptBuilder.isValidModelUrl(
        "https://appassets.androidplatform.net/custom-models/%2e%2e%2fsecret.vrm"
      )
    )
    assertFalse(
      MiyukiBridgeScriptBuilder.isValidModelUrl(
        "https://appassets.androidplatform.net/custom-models/.hidden.vrm"
      )
    )
    assertFalse(
      MiyukiBridgeScriptBuilder.isValidCustomModelUrl(
        "https://appassets.androidplatform.net/custom-models/user_loaded_model.vrm?foo=bar"
      )
    )
    assertTrue(
      MiyukiBridgeScriptBuilder.isValidModelUrl(
        "https://appassets.androidplatform.net/assets/models/shiba_miyuki.vrm"
      )
    )
    assertTrue(
      MiyukiBridgeScriptBuilder.isValidModelUrl(
        "https://appassets.androidplatform.net/custom-models/user_loaded_model.vrm?t=1765700000123"
      )
    )

    // Custom splat URLs
    assertFalse(
      MiyukiBridgeScriptBuilder.isValidCustomSplatUrl(
        "https://appassets.androidplatform.net/custom-splats/%2e%2e%2fsecret.splat"
      )
    )
    assertFalse(
      MiyukiBridgeScriptBuilder.isValidCustomSplatUrl(
        "https://appassets.androidplatform.net/custom-splats/.hidden.ply"
      )
    )
    assertTrue(
      MiyukiBridgeScriptBuilder.isValidCustomSplatUrl(
        "https://appassets.androidplatform.net/custom-splats/cozy_room_01.splat"
      )
    )
  }

  @Test
  fun viewModel_rejectsUnsolicitedOrOversizedSnapshotAndInvalidModelUrls() = runTest(testDispatcher) {
    // 1. VrmViewportController.loadModelUrl drops non-allowlisted model URLs
    val controller = VrmViewportController()
    controller.loadModelUrl("https://evil.com/a.vrm", "evil")
    controller.loadModelUrl("https://appassets.androidplatform.net/custom-models/%2e%2e%2fx.vrm", "escape")
    assertTrue("Invalid model URLs must be dropped before queuing JS", controller.pendingScripts.isEmpty())

    controller.loadModelUrl(
      "https://appassets.androidplatform.net/assets/models/shiba_miyuki.vrm",
      "shiba_miyuki.vrm"
    )
    assertEquals(1, controller.pendingScripts.size)
    assertTrue(controller.pendingScripts[0].contains("loadModelUrl("))

    // 2. MainScreenViewModel rejects unsolicited & oversized snapshots, accepts solicited valid snapshot
    val (app, _) = createTestApp()
    val repo = DataRepository(app, CryptoManager(context = null), ioDispatcher = testDispatcher)
    val vm = MainScreenViewModel(
      application = app,
      repository = repo,
      ioDispatcher = testDispatcher
    )
    advanceUntilIdle()

    val validJpegBytes = byteArrayOf(0xFF.toByte(), 0xD8.toByte(), 0xFF.toByte(), 0xE0.toByte(), 0x00, 0x10)
    val validDataUrl = "data:image/jpeg;base64," + Base64.getEncoder().encodeToString(validJpegBytes)

    // Unsolicited snapshot (isCapturingSnapshot == false) MUST be ignored completely
    assertFalse(vm.uiState.value.isCapturingSnapshot)
    vm.onSnapshotPayloadReceived(
      SnapshotCapturedPayload(dataUrl = validDataUrl, stage = "Anime Room", emotion = "happy")
    )
    advanceUntilIdle()
    assertTrue(
      "Unsolicited snapshot must NOT persist to Photo Diary",
      vm.uiState.value.photoDiaryEntries.isEmpty()
    )

    // Solicited oversized snapshot (> 12 MB) MUST fail cleanly without decoding/saving
    vm.snapPhotoDiaryEntry(customTitle = "Huge Shot", timeoutMs = 10_000L)
    assertTrue(vm.uiState.value.isCapturingSnapshot)
    val oversizedDataUrl = "data:image/jpeg;base64," + "A".repeat(MiyukiBridgeScriptBuilder.MAX_BRIDGE_SNAPSHOT_CHARS + 64)
    vm.onSnapshotPayloadReceived(SnapshotCapturedPayload(dataUrl = oversizedDataUrl))
    advanceUntilIdle()
    assertFalse("Oversized snapshot must reset isCapturingSnapshot", vm.uiState.value.isCapturingSnapshot)
    assertTrue(vm.uiState.value.photoDiaryEntries.isEmpty())
    assertTrue(
      vm.uiState.value.statusBannerMessage.orEmpty().contains("safety size limit", ignoreCase = true)
    )

    // Solicited valid snapshot saves cleanly via ioDispatcher
    vm.snapPhotoDiaryEntry(customTitle = "Sunset Tea", timeoutMs = 10_000L)
    assertTrue(vm.uiState.value.isCapturingSnapshot)
    vm.onSnapshotPayloadReceived(
      SnapshotCapturedPayload(dataUrl = validDataUrl, stage = "Cafe Window", emotion = "relaxed")
    )
    advanceUntilIdle()
    assertFalse(vm.uiState.value.isCapturingSnapshot)
    assertEquals(1, vm.uiState.value.photoDiaryEntries.size)
    assertEquals("Sunset Tea", vm.uiState.value.photoDiaryEntries[0].title)
  }

  private class InMemoryPrefsS2 : SharedPreferences {
    val map = LinkedHashMap<String, Any?>()
    override fun getAll(): MutableMap<String, *> = HashMap(map)
    override fun getString(key: String?, defValue: String?): String? = (map[key] as? String) ?: defValue
    @Suppress("UNCHECKED_CAST")
    override fun getStringSet(key: String?, defValues: MutableSet<String>?): MutableSet<String>? =
      (map[key] as? MutableSet<String>) ?: defValues
    override fun getInt(key: String?, defValue: Int): Int = (map[key] as? Int) ?: defValue
    override fun getLong(key: String?, defValue: Long): Long = (map[key] as? Long) ?: defValue
    override fun getFloat(key: String?, defValue: Float): Float = (map[key] as? Float) ?: defValue
    override fun getBoolean(key: String?, defValue: Boolean): Boolean = (map[key] as? Boolean) ?: defValue
    override fun contains(key: String?): Boolean = map.containsKey(key)
    override fun registerOnSharedPreferenceChangeListener(listener: SharedPreferences.OnSharedPreferenceChangeListener?) {}
    override fun unregisterOnSharedPreferenceChangeListener(listener: SharedPreferences.OnSharedPreferenceChangeListener?) {}
    override fun edit(): SharedPreferences.Editor = object : SharedPreferences.Editor {
      private val staged = LinkedHashMap<String, Any?>()
      private val removed = HashSet<String>()
      private var cleared = false
      override fun putString(key: String?, value: String?) = apply { if (key != null) staged[key] = value }
      override fun putStringSet(key: String?, values: MutableSet<String>?) = apply { if (key != null) staged[key] = values }
      override fun putInt(key: String?, value: Int) = apply { if (key != null) staged[key] = value }
      override fun putLong(key: String?, value: Long) = apply { if (key != null) staged[key] = value }
      override fun putFloat(key: String?, value: Float) = apply { if (key != null) staged[key] = value }
      override fun putBoolean(key: String?, value: Boolean) = apply { if (key != null) staged[key] = value }
      override fun remove(key: String?) = apply { if (key != null) removed.add(key) }
      override fun clear() = apply { cleared = true }
      override fun commit(): Boolean { apply(); return true }
      override fun apply() {
        if (cleared) map.clear()
        removed.forEach { map.remove(it) }
        staged.forEach { (k, v) -> if (v == null) map.remove(k) else map[k] = v }
      }
    }
  }
}

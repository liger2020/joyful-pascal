package com.joyfulpascal.companion.ai

import android.app.Application
import android.content.Context
import android.content.SharedPreferences
import com.joyfulpascal.companion.data.CharacterRosterStore
import com.joyfulpascal.companion.data.CompanionSyncBundle
import com.joyfulpascal.companion.data.CryptoManager
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.data.GroupDanceConfig
import com.joyfulpascal.companion.data.PhotoDiaryEntrySummary
import com.joyfulpascal.companion.data.PhotoDiaryStoreManager
import com.joyfulpascal.companion.data.RosterStore
import com.joyfulpascal.companion.sync.LanSyncMergeEngine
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
import kotlinx.coroutines.test.advanceTimeBy
import kotlinx.coroutines.test.resetMain
import kotlinx.coroutines.test.runTest
import kotlinx.coroutines.test.setMain
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import org.junit.After
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test

@OptIn(ExperimentalCoroutinesApi::class)
class PhotoDiaryAndCreativeTest {

  private val testDispatcher = UnconfinedTestDispatcher()
  private lateinit var tempDir: File

  @Before
  fun setUp() {
    Dispatchers.setMain(testDispatcher)
    tempDir = Files.createTempDirectory("miyuki_photo_diary_test_").toFile()
  }

  @After
  fun tearDown() {
    Dispatchers.resetMain()
    tempDir.deleteRecursively()
  }

  private fun createTestContext(): Pair<Application, InMemorySharedPreferences> {
    val prefs = InMemorySharedPreferences()
    val app = object : Application() {
      override fun getApplicationContext(): Context = this
      override fun getFilesDir(): File = tempDir
      override fun getSharedPreferences(name: String?, mode: Int): SharedPreferences = prefs
    }
    return app to prefs
  }

  private fun awaitUntil(timeoutMs: Long = 2500L, predicate: () -> Boolean) {
    val deadline = System.currentTimeMillis() + timeoutMs
    while (!predicate() && System.currentTimeMillis() < deadline) {
      Thread.sleep(10L)
    }
    assertTrue("Timed out waiting for condition", predicate())
  }

  @Test
  fun cryptoManager_encryptBytes_isFailClosed_andRoundTrips() {
    val crypto = CryptoManager(context = null)
    val plain = byteArrayOf(0xFF.toByte(), 0xD8.toByte(), 0xFF.toByte(), 1, 2, 3, 4, 5)
    val cipher = crypto.encryptBytes(plain)
    assertNotNull(cipher)
    assertFalse(cipher!!.contentEquals(plain))
    val restored = crypto.decryptBytes(cipher)
    assertArrayEquals(plain, restored)

    // Tampered ciphertext returns null (fail-closed)
    val tampered = cipher.clone().also { it[it.lastIndex] = (it[it.lastIndex].toInt() xor 0xFF).toByte() }
    assertNull(crypto.decryptBytes(tampered))

    // Truncated payload returns null (fail-closed)
    assertNull(crypto.decryptBytes(ByteArray(12)))

    // When non-null Context is supplied on JVM without AndroidKeyStore, encryptBytes MUST return null (never plaintext)
    val (app, _) = createTestContext()
    val failClosedCrypto = CryptoManager(context = app)
    assertNull(failClosedCrypto.encryptBytes(plain))
  }

  @Test
  fun photoDiaryStoreManager_encryptsSanitizesEvictsAt32AndDeletesCleanly() {
    val (app, prefs) = createTestContext()
    val repo = DataRepository(app, CryptoManager(context = null))
    val sampleJpeg = byteArrayOf(0xFF.toByte(), 0xD8.toByte(), 0xFF.toByte(), 0xE0.toByte(), 1, 2, 3)

    // Path traversal / unsafe entryId rejected
    val badEntry = PhotoDiaryEntrySummary(entryId = "../escape_attempt", title = "Bad", capturedAtMs = 1000L)
    assertTrue(repo.savePhotoDiaryEntry(badEntry, sampleJpeg).isFailure)
    assertTrue(repo.savePhotoDiaryEntry(PhotoDiaryEntrySummary(entryId = "a/b", capturedAtMs = 1000L), sampleJpeg).isFailure)
    assertTrue(repo.savePhotoDiaryEntry(PhotoDiaryEntrySummary(entryId = "ok_id", capturedAtMs = 1000L), ByteArray(0)).isFailure)
    assertNull(repo.loadPhotoDiaryImageBytes("../escape_attempt"))

    // Save 34 entries -> cap is 32, oldest 2 .enc files must be evicted on disk
    for (i in 1..34) {
      val res = repo.savePhotoDiaryEntry(
        PhotoDiaryEntrySummary(
          entryId = "pd_$i",
          title = "Photo #$i",
          stagePreset = "Night Balcony",
          capturedAtMs = 10_000L + i
        ),
        sampleJpeg + byteArrayOf(i.toByte())
      )
      assertTrue("Save $i should succeed", res.isSuccess)
    }

    val store = repo.loadPhotoDiaryStore()
    assertEquals(PhotoDiaryStoreManager.MAX_PHOTO_DIARY_ENTRIES, store.entries.size)
    assertEquals("pd_34", store.entries.first().entryId)
    assertFalse(store.entries.any { it.entryId == "pd_1" })
    assertFalse(store.entries.any { it.entryId == "pd_2" })

    val photoDir = File(tempDir, PhotoDiaryStoreManager.PHOTO_DIARY_DIR_NAME)
    assertFalse(File(photoDir, "pd_1.enc").exists())
    assertFalse(File(photoDir, "pd_2.enc").exists())
    assertTrue(File(photoDir, "pd_34.enc").exists())

    // Encrypted on disk (does not start with JPEG SOI magic FF D8 FF)
    val onDisk = File(photoDir, "pd_34.enc").readBytes()
    assertFalse(onDisk[0] == 0xFF.toByte() && onDisk[1] == 0xD8.toByte())

    // Decrypted bytes match original
    val loaded = repo.loadPhotoDiaryImageBytes("pd_34")
    assertArrayEquals(sampleJpeg + byteArrayOf(34.toByte()), loaded)

    // Metadata stored encrypted in prefs
    val rawMeta = prefs.getString(PhotoDiaryStoreManager.KEY_PHOTO_DIARY_STORE_ENCRYPTED, null)
    assertNotNull(rawMeta)
    assertTrue(rawMeta!!.startsWith(CryptoManager.ENCRYPTION_PREFIX))

    // Delete removes both metadata and .enc file
    val afterDelete = repo.deletePhotoDiaryEntry("pd_34")
    assertEquals(31, afterDelete.entries.size)
    assertFalse(File(photoDir, "pd_34.enc").exists())
    assertNull(repo.loadPhotoDiaryImageBytes("pd_34"))
  }

  @Test
  fun lanSyncMerge_andToctouCatchup_mergePhotoDiaryEntriesAndPreserveLocalCards() {
    val (app, _) = createTestContext()
    val repo = DataRepository(app, CryptoManager(context = null))

    // 1. Direct merge dedup by entryId (case-insensitive) and fallback contentHash (case-insensitive)
    val local = listOf(
      PhotoDiaryEntrySummary(entryId = "pd_1", title = "Old Title", contentHash = "hash_1", capturedAtMs = 1000L, sourceDevice = "Android"),
      PhotoDiaryEntrySummary(entryId = "pd_local_only", title = "Local", contentHash = "hash_local", capturedAtMs = 2000L, sourceDevice = "Android")
    )
    val remote = listOf(
      PhotoDiaryEntrySummary(entryId = "PD_1", title = "Newer Title", contentHash = "HASH_1", capturedAtMs = 5000L, sourceDevice = "Desktop"),
      PhotoDiaryEntrySummary(entryId = "pd_alias", title = "Hash Match Newer", contentHash = "HASH_LOCAL", capturedAtMs = 6000L, sourceDevice = "Desktop"),
      PhotoDiaryEntrySummary(entryId = "pd_desk_9", title = "Desktop Balcony", contentHash = "hash_desk_9", capturedAtMs = 4000L, sourceDevice = "Desktop")
    )
    val merged = LanSyncMergeEngine.mergePhotoDiaryEntries(local, remote)
    assertEquals(3, merged.size)
    assertEquals("pd_alias", merged[0].entryId)
    assertEquals("PD_1", merged[1].entryId)
    assertEquals("pd_desk_9", merged[2].entryId)

    // 2. TOCTOU catchup during LAN sync preserves concurrent local photo card
    val jpegA = byteArrayOf(0xFF.toByte(), 0xD8.toByte(), 1, 2, 3)
    val savedInitial = repo.savePhotoDiaryEntry(
      PhotoDiaryEntrySummary(entryId = "pd_pre", title = "Pre-Sync", capturedAtMs = 10_000L),
      jpegA
    ).getOrThrow()
    val preSyncExport = repo.exportSyncBundle(nowMs = 10_000L)
    assertEquals(1, preSyncExport.photoDiaryEntries.size)

    val remoteDesktopEntry = PhotoDiaryEntrySummary(
      entryId = "pd_desk_remote",
      title = "Desktop Night Balcony",
      stagePreset = "Night Balcony",
      contentHash = "hash_remote_desk",
      capturedAtMs = 15_000L,
      sourceDevice = "Desktop"
    )
    val desktopMerged = CompanionSyncBundle(
      schemaVersion = 2,
      exportedAtMs = 15_000L,
      photoDiaryEntries = listOf(savedInitial, remoteDesktopEntry)
    )

    // Concurrent capture while sync is in flight
    val jpegB = byteArrayOf(0xFF.toByte(), 0xD8.toByte(), 9, 8, 7)
    val concurrentSaved = repo.savePhotoDiaryEntry(
      PhotoDiaryEntrySummary(entryId = "pd_concurrent", title = "Concurrent Snap", capturedAtMs = 12_000L),
      jpegB
    ).getOrThrow()

    val finalBundle = repo.applyMergedSyncBundleWithLocalCatchup(desktopMerged, preSyncExport)
    assertEquals(3, finalBundle.photoDiaryEntries.size)

    val stored = repo.loadPhotoDiaryStore()
    assertEquals(2, stored.entries.size)
    assertTrue(stored.entries.any { it.entryId == savedInitial.entryId })
    assertTrue(stored.entries.any { it.entryId == concurrentSaved.entryId })
    assertEquals(1, stored.syncedRemoteSummaries.size)
    assertEquals("pd_desk_remote", stored.syncedRemoteSummaries.first().entryId)
  }

  @Test
  fun nightBalconyNormalization_worksAcrossRepositoryRosterAndWebViewBridge() {
    assertEquals("Night Balcony", DataRepository.normalizeBackdropPreset("night_balcony"))
    assertEquals("Night Balcony", DataRepository.normalizeBackdropPreset("Balcony"))
    assertEquals("Night Balcony", MiyukiBridgeScriptBuilder.normalizeRoomStage("night-balcony"))
    assertTrue("Night Balcony" in MiyukiBridgeScriptBuilder.VALID_ROOM_STAGES)
    assertTrue("NightBalcony" in RosterStore.VALID_STAGE_MODES)

    val sanitizedRoster = RosterStore.sanitizeRosterStore(
      CharacterRosterStore(
        groupConfig = GroupDanceConfig(stageMode = "nightbalcony")
      )
    )
    assertEquals("NightBalcony", sanitizedRoster.groupConfig.stageMode)
  }

  @Test
  fun viewModel_practiceCountIn_poseFreeze_andSnapshotCapture_behaveCleanly() = runTest {
    val (app, _) = createTestContext()
    val repo = DataRepository(app, CryptoManager(context = null), ioDispatcher = testDispatcher)
    val controller = VrmViewportController()
    val vm = MainScreenViewModel(app, repo, viewportController = controller, ioDispatcher = testDispatcher)

    // Pose freeze & mirror & tempo
    vm.setPoseFrozen(true)
    assertTrue(vm.uiState.value.isPoseFrozen)
    vm.setDanceMirror(true)
    assertTrue(vm.uiState.value.isDanceMirrored)
    vm.setPracticeTempo(0.75f)
    assertEquals(0.75f, vm.uiState.value.vrmaDanceSpeed, 1e-4f)

    // Snapshot capture -> encrypted Photo Card save -> delete
    val sampleBytes = byteArrayOf(0xFF.toByte(), 0xD8.toByte(), 0xFF.toByte(), 10, 20, 30)
    val dataUrl = "data:image/jpeg;base64," + Base64.getEncoder().encodeToString(sampleBytes)
    vm.snapPhotoDiaryEntry("Balcony Shot", "With fairy lights")
    assertTrue(vm.uiState.value.isCapturingSnapshot)
    controller.notifySnapshotCaptured(
      Json.encodeToString(
        SnapshotCapturedPayload(
          dataUrl = dataUrl,
          width = 720,
          height = 405,
          stage = "Night Balcony",
          emotion = "happy",
          gesture = "Peace",
          poseFrozen = true
        )
      )
    )
    awaitUntil { !vm.uiState.value.isCapturingSnapshot && vm.uiState.value.photoDiaryEntries.size == 1 }
    val saved = vm.uiState.value.photoDiaryEntries.first()
    assertEquals("Balcony Shot", saved.title)
    assertEquals("Night Balcony", saved.stagePreset)
    assertArrayEquals(sampleBytes, vm.loadPhotoDiaryBitmapBytes(saved.entryId))

    vm.deletePhotoDiaryEntry(saved.entryId)
    awaitUntil { vm.uiState.value.photoDiaryEntries.isEmpty() }

    // Dance-With-Me count-in progression & ON_PAUSE cancellation
    vm.startDancePractice(countInStepMs = 100L)
    assertEquals("4", vm.uiState.value.danceCountInLabel)
    advanceTimeBy(110L)
    assertEquals("3", vm.uiState.value.danceCountInLabel)

    // Simulate ON_PAUSE while count-in is active
    controller.notifyViewportPaused()
    assertNull(vm.uiState.value.danceCountInLabel)
    assertFalse(vm.uiState.value.isDancePracticeActive)

    // Full count-in to GO! and active solo practice (clears poseFreeze & groupDance)
    vm.setPoseFrozen(true)
    vm.startGroupDance()
    assertTrue(vm.uiState.value.isGroupDanceActive)
    vm.startDancePractice(countInStepMs = 50L)
    assertFalse(vm.uiState.value.isPoseFrozen)
    assertFalse(vm.uiState.value.isGroupDanceActive)
    advanceTimeBy(220L)
    assertTrue(vm.uiState.value.isDancePracticeActive)
    vm.stopDancePractice()
    assertFalse(vm.uiState.value.isDancePracticeActive)
    assertNull(vm.uiState.value.danceCountInLabel)

    // Snapshot timeout & backgrounding reset isCapturingSnapshot cleanly (never locks Snap button)
    vm.snapPhotoDiaryEntry(timeoutMs = 100L)
    assertTrue(vm.uiState.value.isCapturingSnapshot)
    advanceTimeBy(120L)
    assertFalse(vm.uiState.value.isCapturingSnapshot)

    vm.snapPhotoDiaryEntry(timeoutMs = 5000L)
    assertTrue(vm.uiState.value.isCapturingSnapshot)
    vm.onAppBackgrounded()
    assertFalse(vm.uiState.value.isCapturingSnapshot)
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

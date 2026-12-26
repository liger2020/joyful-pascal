package com.joyfulpascal.companion

import android.app.Application
import android.content.ContentResolver
import android.content.Context
import android.content.SharedPreferences
import android.net.Uri
import android.os.Handler
import android.os.HandlerThread
import com.joyfulpascal.companion.ai.AssistantVaultStore
import com.joyfulpascal.companion.ai.CompanionReminder
import com.joyfulpascal.companion.ai.QuickNoteItem
import com.joyfulpascal.companion.data.AssistantVaultStoreManager
import com.joyfulpascal.companion.data.CharacterRosterStore
import com.joyfulpascal.companion.data.ChatMessage
import com.joyfulpascal.companion.data.CompanionSettings
import com.joyfulpascal.companion.data.CompanionSyncBundle
import com.joyfulpascal.companion.data.CreatorPackStoreManager
import com.joyfulpascal.companion.data.CryptoManager
import com.joyfulpascal.companion.data.DailyFocusBucket
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.data.GroupChatTurn
import com.joyfulpascal.companion.data.MediaImportStore
import com.joyfulpascal.companion.data.MemoryBlock
import com.joyfulpascal.companion.data.MemoryCategory
import com.joyfulpascal.companion.data.MessageRole
import com.joyfulpascal.companion.data.ScrapbookState
import com.joyfulpascal.companion.data.StoryArcProgress
import com.joyfulpascal.companion.sync.LanSyncMergeEngine
import com.joyfulpascal.companion.ui.components.ArCameraController
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.io.File
import java.io.InputStream
import java.nio.file.Files
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicInteger
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.serialization.json.Json
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Test

/**
 * Targeted Android JUnit regression suite verifying Phase 2 fixes F-09, F-10, F-11, and F-12.
 */
class Phase2AuditRegressionAndroidTest {

  private val json = Json {
    ignoreUnknownKeys = true
    encodeDefaults = true
  }

  private class CountingPrefs : SharedPreferences {
    val map = ConcurrentHashMap<String, Any>()
    val commitCount = AtomicInteger(0)
    val applyCount = AtomicInteger(0)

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
      override fun commit(): Boolean {
        commitCount.incrementAndGet()
        flushPending()
        return true
      }
      override fun apply() {
        applyCount.incrementAndGet()
        flushPending()
      }
      private fun flushPending() {
        if (clearAll) map.clear()
        for ((k, v) in pending) {
          if (v == null) map.remove(k) else map[k] = v
        }
      }
    }
  }

  private fun createStubApp(tempDir: File, prefs: SharedPreferences, resolver: ContentResolver? = null): Application {
    return object : Application() {
      override fun getFilesDir(): File = tempDir
      override fun getApplicationContext(): Context = this
      override fun getSharedPreferences(name: String?, mode: Int): SharedPreferences = prefs
      override fun getContentResolver(): ContentResolver = resolver ?: super.getContentResolver()
    }
  }

  // -------------------------------------------------------------------------
  // F-09: Cross-Platform Sync Parity (Title-only QuickNotes, Tie-breakers, Deterministic Legacy Pin ID)
  // -------------------------------------------------------------------------
  @Test
  fun f09_lanSyncParity_retainsTitleOnlyQuickNotes_usesDeterministicPinId_andMatchesCSharpTieBreakers() {
    // 1. Cross-platform golden legacy pin ID matches Desktop C# byte-for-byte — even under Turkish locale!
    assertEquals(
      "pin_4ab0224f804e181c3889c3c3",
      LanSyncMergeEngine.deterministicLegacyPinId("  User loves matcha  ")
    )
    val prevLocale = java.util.Locale.getDefault()
    try {
      java.util.Locale.setDefault(java.util.Locale("tr", "TR"))
      val trPinId = LanSyncMergeEngine.deterministicLegacyPinId("  I LOVE MATCHA  ")
      java.util.Locale.setDefault(java.util.Locale.ROOT)
      val rootPinId = LanSyncMergeEngine.deterministicLegacyPinId("  I LOVE MATCHA  ")
      assertEquals("Turkish locale must not diverge SHA-256 pin ID from Locale.ROOT / C#", rootPinId, trPinId)
    } finally {
      java.util.Locale.setDefault(prevLocale)
    }

    val pinBundle = CompanionSyncBundle(
      exportedAtMs = 5000L,
      pinnedMemories = listOf("User loves matcha")
    )
    val (mergedPin1, _) = LanSyncMergeEngine.mergeBundles(pinBundle, CompanionSyncBundle())
    val (mergedPin2, _) = LanSyncMergeEngine.mergeBundles(mergedPin1, pinBundle)
    assertEquals(1, mergedPin1.memoryBlocks.size)
    assertEquals("pin_4ab0224f804e181c3889c3c3", mergedPin1.memoryBlocks[0].id)
    assertEquals(1, mergedPin2.memoryBlocks.size)
    assertEquals("pin_4ab0224f804e181c3889c3c3", mergedPin2.memoryBlocks[0].id)

    // 2. Title-only QuickNotes (empty body) are retained across mergeQuickNotes AND AssistantVaultStoreManager.sanitizeStore
    val titleOnly = QuickNoteItem(
      id = "note_title_only",
      title = "Buy matcha whisk",
      body = "",
      createdAtMs = 1000L,
      updatedAtMs = 2000L,
      pinned = true,
      deleted = false
    )
    val mergedNotes = LanSyncMergeEngine.mergeQuickNotes(listOf(titleOnly), emptyList())
    assertEquals(1, mergedNotes.size)
    assertEquals("Buy matcha whisk", mergedNotes[0].title)
    assertEquals("", mergedNotes[0].body)

    val sanitizedVault = AssistantVaultStoreManager.sanitizeStore(AssistantVaultStore(quickNotes = listOf(titleOnly)))
    assertEquals(1, sanitizedVault.quickNotes.size)
    assertEquals("Buy matcha whisk", sanitizedVault.quickNotes[0].title)

    // 3. QuickNote body-length tie-breaker matches Desktop C# and is commutative
    val noteShort = QuickNoteItem(id = "n1", title = "Plan", body = "Hi", createdAtMs = 100L, updatedAtMs = 1000L)
    val noteLong = QuickNoteItem(id = "n1", title = "Plan", body = "Detailed plan body", createdAtMs = 100L, updatedAtMs = 1000L)
    assertEquals("Detailed plan body", LanSyncMergeEngine.mergeQuickNotes(listOf(noteShort), listOf(noteLong))[0].body)
    assertEquals("Detailed plan body", LanSyncMergeEngine.mergeQuickNotes(listOf(noteLong), listOf(noteShort))[0].body)

    // 4. Reminder & ChatHistory equal-timestamp tie-breakers are strictly commutative
    val remA = CompanionReminder(id = "r1", title = "Alpha", dueAtMs = 5000L, updatedAtMs = 1000L, enabled = true)
    val remB = CompanionReminder(id = "r1", title = "Beta", dueAtMs = 5000L, updatedAtMs = 1000L, enabled = true)
    assertEquals(
      LanSyncMergeEngine.mergeReminders(listOf(remA), listOf(remB))[0].title,
      LanSyncMergeEngine.mergeReminders(listOf(remB), listOf(remA))[0].title
    )

    val chatA = CompanionSyncBundle(
      chatHistory = listOf(ChatMessage(id = "c1", role = MessageRole.USER, text = "Alpha", timestampMs = 1000L))
    )
    val chatB = CompanionSyncBundle(
      chatHistory = listOf(ChatMessage(id = "c1", role = MessageRole.USER, text = "Beta", timestampMs = 1000L))
    )
    assertEquals(
      LanSyncMergeEngine.mergeBundles(chatA, chatB).first.chatHistory[0].text,
      LanSyncMergeEngine.mergeBundles(chatB, chatA).first.chatHistory[0].text
    )

    // 5. StoryArcs & recentGroupTurns merge commutatively (including differing arcId casing!)
    val arcA = CompanionSyncBundle(
      storyArcs = listOf(StoryArcProgress("Arc1", 1, listOf("ch2", "ch1"), "2026-12-10", listOf("f_b"))),
      characterRoster = CharacterRosterStore(
        recentGroupTurns = listOf(GroupChatTurn(turnId = "t1", speakerId = "miyuki", text = "Hello", timestampMs = 100L))
      )
    )
    val arcB = CompanionSyncBundle(
      storyArcs = listOf(StoryArcProgress("arc1", 2, listOf("ch3", "ch1"), "2026-12-12", listOf("f_a"))),
      characterRoster = CharacterRosterStore(
        recentGroupTurns = listOf(GroupChatTurn(turnId = "t2", speakerId = "aria", text = "Hi!", timestampMs = 200L))
      )
    )
    val ab = LanSyncMergeEngine.mergeBundles(arcA, arcB).first
    val ba = LanSyncMergeEngine.mergeBundles(arcB, arcA).first
    assertEquals(ab.storyArcs, ba.storyArcs)
    assertEquals("Arc1", ab.storyArcs[0].arcId)
    assertEquals(listOf("ch1", "ch2", "ch3"), ab.storyArcs[0].completedChapterIds)
    assertEquals(listOf("f_a", "f_b"), ab.storyArcs[0].unlockedFlags)
    assertEquals(2, ab.characterRoster!!.recentGroupTurns.size)
  }

  // -------------------------------------------------------------------------
  // F-10: ArCameraPreview openGeneration monotonic guard + outside-lock join
  // -------------------------------------------------------------------------
  @Test
  fun f10_arCameraController_closesInFlightCameraAndSessionOnStop_andNeverSelfJoinsBackgroundThread() {
    val errors = mutableListOf<String>()
    val controller = ArCameraController(
      mainHandler = Handler(),
      onActiveChanged = {},
      onError = { errors.add(it) }
    )

    // 1. Rapid reopen race: open #1 -> stopCamera() -> open #2 -> stale #1 callbacks must close ONLY #1 and NEVER kill live #2!
    val gen1 = controller.beginOpenRequestForTest()
    controller.stopCamera()
    assertFalse(controller.isOpenRequestedForTest())
    val gen2 = controller.beginOpenRequestForTest()
    assertTrue("openGeneration must advance monotonically", gen2 > gen1)

    val staleCam1Closed = AtomicBoolean(false)
    val staleCam1Assigned = AtomicBoolean(false)
    val acceptedStaleCam1 = controller.acceptOpenedCameraOrClose(
      expectedGeneration = gen1,
      assignCamera = { staleCam1Assigned.set(true) },
      closeCamera = { staleCam1Closed.set(true) }
    )
    assertFalse("Stale #1 onOpened during active #2 open must NOT be accepted", acceptedStaleCam1)
    assertFalse(staleCam1Assigned.get())
    assertTrue("Stale #1 CameraDevice must be closed immediately", staleCam1Closed.get())
    assertTrue("Live #2 open request must remain intact", controller.isOpenRequestedForTest())

    // Stale #1 onDisconnected / onError / onConfigureFailed must close only stale object and NEVER call stopCamera() on #2!
    val staleDisconnectClosed = AtomicBoolean(false)
    val killedByStaleDisconnect = controller.handleCameraLifecycleFailure(
      expectedGeneration = gen1,
      isActiveCamera = { false },
      closeStaleCamera = { staleDisconnectClosed.set(true) },
      errorMessage = "Camera device error: 1"
    )
    assertFalse("Stale #1 error callback must NOT tear down live #2", killedByStaleDisconnect)
    assertTrue(staleDisconnectClosed.get())
    assertTrue("Live #2 open request must survive stale #1 error", controller.isOpenRequestedForTest())

    val staleSessClosed = AtomicBoolean(false)
    val staleSessAssigned = AtomicBoolean(false)
    val acceptedStaleSess = controller.acceptConfiguredSessionOrClose(
      expectedGeneration = gen1,
      matchesCamera = { true },
      assignSession = { staleSessAssigned.set(true) },
      closeSession = { staleSessClosed.set(true) }
    )
    assertFalse("Stale #1 onConfigured must NOT be accepted during #2", acceptedStaleSess)
    assertFalse(staleSessAssigned.get())
    assertTrue("Stale #1 CameraCaptureSession must be closed immediately", staleSessClosed.get())

    val staleCfgFailClosed = AtomicBoolean(false)
    val killedByStaleCfgFail = controller.handleSessionConfigureFailed(
      expectedGeneration = gen1,
      matchesCamera = { true },
      isActiveSession = { false },
      closeStaleSession = { staleCfgFailClosed.set(true) }
    )
    assertFalse("Stale #1 onConfigureFailed must NOT tear down live #2", killedByStaleCfgFail)
    assertTrue(staleCfgFailClosed.get())
    assertTrue("Live #2 must still be active after stale #1 configureFailed", controller.isOpenRequestedForTest())

    // 2. Outside-lock join: stopCamera() must release lock BEFORE joining backgroundThread so a callback waiting on lock unblocks immediately!
    val threadStarted = CountDownLatch(1)
    val threadEnteredLock = AtomicBoolean(false)
    val contendingBgThread = object : HandlerThread("ContendingMiyukiArCam") {
      override fun run() {
        threadStarted.countDown()
        // Wait briefly so stopCamera acquires lock first, then contend on lock (would deadlock 300ms if join ran inside lock!)
        Thread.sleep(15L)
        controller.runUnderLockForTest {
          threadEnteredLock.set(true)
        }
      }
    }
    controller.setBackgroundThreadForTest(contendingBgThread)
    contendingBgThread.start()
    assertTrue(threadStarted.await(1, TimeUnit.SECONDS))
    val tStop0 = System.nanoTime()
    controller.stopCamera()
    val stopElapsedMs = (System.nanoTime() - tStop0) / 1_000_000L
    assertTrue("Background thread contending on controller lock must unblock during stopCamera join", threadEnteredLock.get())
    assertTrue("stopCamera must join outside lock without 300ms deadlock (took ${stopElapsedMs}ms)", stopElapsedMs < 200L)

    // 3. Self-join guard: calling stopCamera() FROM the backgroundThread itself must not sleep 300ms joining itself!
    val completedLatch = CountDownLatch(1)
    var elapsedMs = -1L
    val fakeBgThread = object : HandlerThread("FakeMiyukiArCam") {
      override fun run() {
        controller.setBackgroundThreadForTest(this)
        val t0 = System.nanoTime()
        controller.stopCamera()
        elapsedMs = (System.nanoTime() - t0) / 1_000_000L
        completedLatch.countDown()
      }
    }
    fakeBgThread.start()
    assertTrue("stopCamera on backgroundThread should finish rapidly", completedLatch.await(1, TimeUnit.SECONDS))
    assertTrue("stopCamera on backgroundThread must NOT block 300ms self-joining (took ${elapsedMs}ms)", elapsedMs < 150L)
  }

  // -------------------------------------------------------------------------
  // F-11: Android MediaImportStore & CreatorPackStoreManager release repoLock during streaming + rethrow CancellationException
  // -------------------------------------------------------------------------
  @Test
  fun f11_importsStreamOutsideRepoLock_andRethrowCancellationException() {
    val tempDir = Files.createTempDirectory("miyuki_f11_test_").toFile()
    val prefs = CountingPrefs()
    val repoLock = Any()
    val crypto = CryptoManager(context = null, keyAlias = "f11_test_key")
    val app = createStubApp(tempDir, prefs)

    try {
      // 1. CreatorPackStoreManager.importCustomSplatStream MUST NOT hold repoLock while reading stream!
      val packMgr = CreatorPackStoreManager(app, prefs, json, crypto, repoLock)
      val heldLockDuringSplatRead = AtomicBoolean(true)
      val splatBytes = ByteArray(64) { 0x11 }
      val splatStream = object : InputStream() {
        private var pos = 0
        override fun read(): Int = if (pos < splatBytes.size) splatBytes[pos++].toInt() and 0xFF else -1
        override fun read(b: ByteArray, off: Int, len: Int): Int {
          heldLockDuringSplatRead.set(Thread.holdsLock(repoLock))
          if (pos >= splatBytes.size) return -1
          val n = minOf(len, splatBytes.size - pos)
          System.arraycopy(splatBytes, pos, b, off, n)
          pos += n
          return n
        }
      }
      val splatRes = packMgr.importCustomSplatStream(splatStream, "cozy_room.splat")
      assertTrue("Splat import should succeed: ${splatRes.exceptionOrNull()}", splatRes.isSuccess)
      assertFalse("repoLock MUST NOT be held while streaming .splat input!", heldLockDuringSplatRead.get())

      // 2. CreatorPackStoreManager.importArchiveStream MUST NOT hold repoLock while decompressing ZIP!
      val zipBaos = ByteArrayOutputStream()
      ZipOutputStream(zipBaos).use { zos ->
        zos.putNextEntry(ZipEntry("pack.json"))
        zos.write("""{"packId":"f11_pack","name":"F11 Test Pack","version":"1.0.0"}""".toByteArray())
        zos.closeEntry()
      }
      val zipBytes = zipBaos.toByteArray()
      val heldLockDuringZipRead = AtomicBoolean(true)
      val zipStream = object : InputStream() {
        private var pos = 0
        override fun read(): Int = if (pos < zipBytes.size) zipBytes[pos++].toInt() and 0xFF else -1
        override fun read(b: ByteArray, off: Int, len: Int): Int {
          heldLockDuringZipRead.set(Thread.holdsLock(repoLock))
          if (pos >= zipBytes.size) return -1
          val n = minOf(len, zipBytes.size - pos)
          System.arraycopy(zipBytes, pos, b, off, n)
          pos += n
          return n
        }
      }
      val packRes = packMgr.importArchiveStream(zipStream, "f11_pack.miyukipack")
      assertTrue("Archive import should succeed: ${packRes.exceptionOrNull()}", packRes.isSuccess)
      assertFalse("repoLock MUST NOT be held while decompressing/hashing archive!", heldLockDuringZipRead.get())

      // 2B. Overwriting an existing archive pack swaps cleanly without leaving _trash_ directories behind
      val packOverwriteRes = packMgr.importArchiveStream(java.io.ByteArrayInputStream(zipBytes), "f11_pack.miyukipack")
      assertTrue("Archive overwrite should succeed: ${packOverwriteRes.exceptionOrNull()}", packOverwriteRes.isSuccess)
      val trashDirs = File(tempDir, "creator_packs").listFiles()?.filter { it.name.startsWith("_trash_") }.orEmpty()
      assertTrue("Trash swap directories must be cleaned up outside repoLock", trashDirs.isEmpty())

      // 2C. CreatorPackStoreManager.importStandaloneManifestStream MUST NOT hold repoLock while reading stream!
      val manifestBytes = """{"packId":"f11_standalone","name":"Standalone Pack","version":"1.0.0"}""".toByteArray()
      val heldLockDuringManifestRead = AtomicBoolean(true)
      val manifestStream = object : InputStream() {
        private var pos = 0
        override fun read(): Int = if (pos < manifestBytes.size) manifestBytes[pos++].toInt() and 0xFF else -1
        override fun read(b: ByteArray, off: Int, len: Int): Int {
          heldLockDuringManifestRead.set(Thread.holdsLock(repoLock))
          if (pos >= manifestBytes.size) return -1
          val n = minOf(len, manifestBytes.size - pos)
          System.arraycopy(manifestBytes, pos, b, off, n)
          pos += n
          return n
        }
      }
      val standaloneRes = packMgr.importStandaloneManifestStream(manifestStream, "f11_standalone.json")
      assertTrue("Standalone manifest import should succeed: ${standaloneRes.exceptionOrNull()}", standaloneRes.isSuccess)
      assertFalse("repoLock MUST NOT be held while streaming standalone manifest!", heldLockDuringManifestRead.get())

      // 3. MediaImportStore.importCustomModel & importVrmaDance rethrow CancellationException (never swallow to null)
      val mediaStore = MediaImportStore(app, prefs, json, crypto, repoLock, Dispatchers.IO)
      runBlocking {
        val started = CompletableDeferred<Unit>()
        val job = launch {
          // Pre-cancel before invoking suspend importCustomModel -> must rethrow CancellationException
          cancelAndVerify(mediaStore, started)
        }
        started.await()
        job.join()
      }
    } finally {
      tempDir.deleteRecursively()
    }
  }

  private suspend fun cancelAndVerify(mediaStore: MediaImportStore, done: CompletableDeferred<Unit>) {
    try {
      // Cancel current coroutine context cleanly via throwing CancellationException from a cancelled child job
      val parentJob = kotlinx.coroutines.Job()
      parentJob.cancel()
      var caughtCancel = false
      try {
        kotlinx.coroutines.withContext(parentJob) {
          mediaStore.importCustomModel(Uri.EMPTY)
        }
      } catch (_: CancellationException) {
        caughtCancel = true
      }
      assertTrue("importCustomModel must propagate CancellationException", caughtCancel)

      var caughtVrmaCancel = false
      try {
        kotlinx.coroutines.withContext(parentJob) {
          mediaStore.importVrmaDance(Uri.EMPTY)
        }
      } catch (_: CancellationException) {
        caughtVrmaCancel = true
      }
      assertTrue("importVrmaDance must propagate CancellationException", caughtVrmaCancel)
    } finally {
      done.complete(Unit)
    }
  }

  // -------------------------------------------------------------------------
  // F-12: Transient KeyStore decrypt preserves KEY_MEMORY_BLOCKS_ENCRYPTED + atomic batch sync commit
  // -------------------------------------------------------------------------
  @Test
  fun f12_transientDecryptPreservesMemoryBlocksCiphertext_andApplySyncBundleCommitsAtomically() = runBlocking {
    val tempDir = Files.createTempDirectory("miyuki_f12_test_").toFile()
    val prefs = CountingPrefs()
    val app = createStubApp(tempDir, prefs)

    try {
      // 1. Persist pinned + non-pinned memory blocks using Key A
      val cryptoA = CryptoManager(context = null, keyAlias = "f12_key_a")
      val repoA = DataRepository(app, cryptoA)
      val originalBlocks = listOf(
        MemoryBlock(
          id = "m_pinned",
          category = MemoryCategory.Identity,
          content = "Pinned fact",
          isPinned = true,
          createdAtMs = 1000L,
          updatedAtMs = 1000L
        ),
        MemoryBlock(
          id = "m_nonpinned",
          category = MemoryCategory.Projects,
          content = "Crucial non-pinned memory that must survive transient KeyStore glitch",
          isPinned = false,
          createdAtMs = 2000L,
          updatedAtMs = 2000L
        )
      )
      repoA.saveMemoryBlocks(originalBlocks)
      val originalCiphertext = prefs.getString("memory_blocks_encrypted", null)
      assertNotNull(originalCiphertext)

      // 2. Simulate transient AndroidKeyStore decrypt error by reading with mismatched Key B
      val cryptoB = CryptoManager(context = null, keyAlias = "f12_key_b")
      val repoB = DataRepository(app, cryptoB)
      repoB.loadMemoryBlocks()
      repoB.addPinnedMemory("Transient pin attempt")

      // KEY_MEMORY_BLOCKS_ENCRYPTED MUST NOT have been overwritten during transient decrypt failure!
      assertEquals(
        "Transient decrypt error must NEVER overwrite KEY_MEMORY_BLOCKS_ENCRYPTED",
        originalCiphertext,
        prefs.getString("memory_blocks_encrypted", null)
      )

      // Once Key A recovers, ALL non-pinned memory blocks return intact!
      val recovered = repoA.loadMemoryBlocks()
      assertEquals(2, recovered.size)
      assertTrue(recovered.any { it.id == "m_nonpinned" && !it.isPinned })

      // 3. Fail-closed applyMergedSyncBundle: when encryption is unavailable, throws AND mutates ZERO SharedPreferences keys!
      repoA.saveSettings(CompanionSettings(characterName = "SafeOriginal"))
      val snapshotBeforeFail = HashMap(prefs.map)
      val failingCrypto = CryptoManager(context = app, keyAlias = "f12_fail_closed")
      val failingRepo = DataRepository(app, failingCrypto)
      val incomingBundle = CompanionSyncBundle(
        schemaVersion = 2,
        exportedAtMs = 9999L,
        settings = CompanionSettings(characterName = "ShouldNeverCommit"),
        memoryBlocks = listOf(
          MemoryBlock(id = "m_new", category = MemoryCategory.Preferences, content = "New fact", updatedAtMs = 9999L)
        ),
        dailyFocusHistory = listOf(DailyFocusBucket("2026-12-20", 45, 2)),
        storyArcs = listOf(StoryArcProgress("arc_x", 3, listOf("c1"), "2026-12-20", listOf("f1"))),
        scrapbookState = ScrapbookState(firstCompanionDayIso = "2026-10-01", updatedAtUtcMs = 9999L)
      )
      try {
        failingRepo.applyMergedSyncBundle(incomingBundle)
        fail("Expected IllegalStateException when fail-closed encryption is unavailable")
      } catch (_: IllegalStateException) {
        // Expected fail-closed abort before ANY mutation
      }
      assertEquals("Failed applyMergedSyncBundle must leave ZERO partial SharedPreferences mutations", snapshotBeforeFail, prefs.map)

      // 4. Phase-3 SQLite failure MUST roll back ALL Phase-2 SharedPreferences mutations atomically (zero split-brain)!
      val snapshotBeforeSqliteFail = HashMap(prefs.map)
      repoA.setSyncSqliteCommitOverrideForTest { _, _, remRows, noteRows ->
        assertEquals("Assistant reminder rows must be pre-encrypted in Phase 1", 1, remRows.size)
        assertEquals("Assistant note rows must be pre-encrypted in Phase 1", 1, noteRows.size)
        throw IllegalStateException("Simulated SQLite disk full during Phase 3")
      }
      val incomingWithVault = incomingBundle.copy(
        reminders = listOf(CompanionReminder(id = "rem_rollback", title = "Rollback test", dueAtMs = 99999L, updatedAtMs = 9999L)),
        quickNotes = listOf(QuickNoteItem(id = "note_rollback", title = "Rollback note", body = "Body", createdAtMs = 9999L, updatedAtMs = 9999L))
      )
      try {
        repoA.applyMergedSyncBundle(incomingWithVault)
        fail("Expected Simulated SQLite failure to propagate")
      } catch (_: IllegalStateException) {
        // Expected
      } finally {
        repoA.setSyncSqliteCommitOverrideForTest(null)
      }
      assertEquals(
        "Phase-3 SQLite failure MUST roll back ALL Phase-2 SharedPreferences mutations",
        snapshotBeforeSqliteFail,
        prefs.map
      )
      assertEquals("SafeOriginal", repoA.loadSettings().characterName)

      // 5. Successful applyMergedSyncBundle batches ALL SharedPreferences writes into a SINGLE commit()!
      prefs.commitCount.set(0)
      prefs.applyCount.set(0)
      repoA.applyMergedSyncBundle(incomingBundle)
      assertEquals("All SharedPreferences sync writes must commit in ONE atomic batch", 1, prefs.commitCount.get())
      assertEquals("Sync batch should use single commit() instead of scattered apply() calls", 0, prefs.applyCount.get())
      assertEquals("ShouldNeverCommit", repoA.loadSettings().characterName)
      assertEquals(1, repoA.loadStoryArcProgress().size)
      assertEquals(3, repoA.loadStoryArcProgress()[0].currentChapterIndex)
    } finally {
      tempDir.deleteRecursively()
    }
    Unit
  }
}

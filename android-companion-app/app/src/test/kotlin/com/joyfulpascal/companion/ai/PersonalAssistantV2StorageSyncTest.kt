package com.joyfulpascal.companion.ai

import android.app.Application
import android.content.Context
import android.content.SharedPreferences
import com.joyfulpascal.companion.data.AssistantVaultStoreManager
import com.joyfulpascal.companion.data.CompanionSettings
import com.joyfulpascal.companion.data.CompanionSyncBundle
import com.joyfulpascal.companion.data.CryptoManager
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.sync.LanSyncMergeEngine
import com.joyfulpascal.companion.ui.main.MainScreenViewModel
import java.io.File
import java.nio.file.Files
import java.time.Instant
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlinx.coroutines.test.advanceUntilIdle
import kotlinx.coroutines.test.resetMain
import kotlinx.coroutines.test.runTest
import kotlinx.coroutines.test.setMain
import kotlinx.serialization.json.Json
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test

@OptIn(ExperimentalCoroutinesApi::class)
class PersonalAssistantV2StorageSyncTest {

  private val testDispatcher = UnconfinedTestDispatcher()
  private lateinit var tempDir: File
  private val baseTimeMs = Instant.parse("2026-12-21T08:00:00Z").toEpochMilli()

  @Before
  fun setUp() {
    Dispatchers.setMain(testDispatcher)
    tempDir = Files.createTempDirectory("miyuki_assistant_v2_test_").toFile()
  }

  @After
  fun tearDown() {
    Dispatchers.resetMain()
    tempDir.deleteRecursively()
  }

  private fun createTestApp(prefs: InMemorySharedPreferences = InMemorySharedPreferences()): Application {
    return object : Application() {
      override fun getApplicationContext(): Context = this
      override fun getFilesDir(): File = tempDir
      override fun getSharedPreferences(name: String?, mode: Int): SharedPreferences = prefs
    }
  }

  @Test
  fun assistantVaultSupportsMultiYearCapacityTombstonesAndEncryptedAtRest() {
    val prefs = InMemorySharedPreferences()
    val crypto = CryptoManager(context = null)
    val json = Json { ignoreUnknownKeys = true; encodeDefaults = true }
    val manager = AssistantVaultStoreManager(prefs, json, crypto, Any())

    for (i in 1..240) {
      manager.addReminder(
        CompanionReminder(
          id = "rem_$i",
          title = "Long-term reminder #$i",
          dueAtMs = baseTimeMs + i * 60_000L,
          repeatIntervalMinutes = 0,
          enabled = true,
          updatedAtMs = baseTimeMs + i * 1_000L,
          deleted = false
        ),
        nowMs = baseTimeMs + i * 1_000L
      )
      manager.addQuickNote(
        QuickNoteItem(
          id = "note_$i",
          title = "Note #$i",
          body = "Encrypted vault note body #$i",
          createdAtMs = baseTimeMs + i * 1_000L,
          updatedAtMs = baseTimeMs + i * 1_000L,
          deleted = false,
          pinned = false
        ),
        nowMs = baseTimeMs + i * 1_000L
      )
    }

    val active = manager.loadStore(includeDeleted = false)
    assertEquals("Vault must retain >200 reminders locally", 240, active.reminders.size)
    assertEquals("Vault must retain >200 quick notes locally", 240, active.quickNotes.size)

    // Pin note_10 and tombstone delete rem_5 + note_5
    manager.toggleQuickNotePin("note_10", nowMs = baseTimeMs + 900_000L)
    manager.deleteReminder("rem_5", nowMs = baseTimeMs + 950_000L)
    manager.deleteQuickNote("note_5", nowMs = baseTimeMs + 950_000L)

    val afterDeleteActive = manager.loadStore(includeDeleted = false)
    assertEquals(239, afterDeleteActive.reminders.size)
    assertEquals(239, afterDeleteActive.quickNotes.size)
    assertEquals("Pinned note must sort first", "note_10", afterDeleteActive.quickNotes.first().id)
    assertTrue(afterDeleteActive.quickNotes.first().pinned)

    val withTombstones = manager.loadStore(includeDeleted = true)
    assertEquals(240, withTombstones.reminders.size)
    val remTombstone = withTombstones.reminders.first { it.id == "rem_5" }
    assertTrue(remTombstone.deleted)
    assertFalse(remTombstone.enabled)

    val noteTombstone = withTombstones.quickNotes.first { it.id == "note_5" }
    assertTrue(noteTombstone.deleted)
    assertFalse(noteTombstone.pinned)

    // Compact LAN sync export caps at 200 items while prioritizing newest edits & tombstones
    val exported = manager.exportForSyncLocked()
    assertEquals(AssistantVaultStoreManager.SYNC_WINDOW_LIMIT, exported.reminders.size)
    assertEquals(AssistantVaultStoreManager.SYNC_WINDOW_LIMIT, exported.quickNotes.size)
    assertTrue("Recent tombstone must be included in LAN sync window", exported.reminders.any { it.id == "rem_5" && it.deleted })
    assertTrue("Recent note tombstone must be included in LAN sync window", exported.quickNotes.any { it.id == "note_5" && it.deleted })

    val rawPref = prefs.getString(AssistantVaultStoreManager.KEY_ASSISTANT_VAULT_ENCRYPTED, null)
    assertNotNull(rawPref)
    assertTrue(rawPref!!.startsWith("enc:v1:"))
    assertFalse(rawPref.contains("Long-term reminder"))
    assertFalse(rawPref.contains("Encrypted vault note body"))
  }

  @Test
  fun lanSyncMergeRemindersAndQuickNotesEnforcesLwwTombstonesAndIdempotence() {
    val localBundle = CompanionSyncBundle(
      exportedAtMs = baseTimeMs + 5_000L,
      settings = CompanionSettings(),
      reminders = listOf(
        CompanionReminder(id = "r_shared", title = "Old Local Title", dueAtMs = baseTimeMs + 10_000L, updatedAtMs = baseTimeMs + 1_000L, deleted = false),
        CompanionReminder(id = "r_del_remote", title = "Delete Me Remotely", dueAtMs = baseTimeMs + 20_000L, updatedAtMs = baseTimeMs + 2_000L, deleted = false),
        CompanionReminder(id = "r_tie", title = "Tie Active", dueAtMs = baseTimeMs + 30_000L, updatedAtMs = baseTimeMs + 3_000L, deleted = false)
      ),
      quickNotes = listOf(
        QuickNoteItem(id = "n_shared", title = "Local Note", body = "Newer local edit", createdAtMs = baseTimeMs, updatedAtMs = baseTimeMs + 9_000L, deleted = false, pinned = true),
        QuickNoteItem(id = "n_del", title = "To Delete", body = "Soon gone", createdAtMs = baseTimeMs, updatedAtMs = baseTimeMs + 2_000L, deleted = false, pinned = true)
      )
    )

    val remoteBundle = CompanionSyncBundle(
      exportedAtMs = baseTimeMs + 6_000L,
      settings = CompanionSettings(),
      reminders = listOf(
        CompanionReminder(id = "r_shared", title = "Newer Desktop Title", dueAtMs = baseTimeMs + 15_000L, updatedAtMs = baseTimeMs + 8_000L, deleted = false),
        CompanionReminder(id = "r_del_remote", title = "Delete Me Remotely", dueAtMs = baseTimeMs + 20_000L, updatedAtMs = baseTimeMs + 7_000L, deleted = true, enabled = false),
        CompanionReminder(id = "r_tie", title = "Tie Deleted", dueAtMs = baseTimeMs + 30_000L, updatedAtMs = baseTimeMs + 3_000L, deleted = true, enabled = false),
        CompanionReminder(id = "r_desktop_only", title = "Desktop Exclusive", dueAtMs = baseTimeMs + 50_000L, updatedAtMs = baseTimeMs + 4_000L, deleted = false)
      ),
      quickNotes = listOf(
        QuickNoteItem(id = "n_shared", title = "Stale Remote", body = "Older", createdAtMs = baseTimeMs - 500L, updatedAtMs = baseTimeMs + 1_000L, deleted = false, pinned = false),
        QuickNoteItem(id = "n_del", title = "To Delete", body = "", createdAtMs = baseTimeMs, updatedAtMs = baseTimeMs + 8_000L, deleted = true, pinned = false),
        QuickNoteItem(id = "n_desktop_only", title = "PC Spec", body = "RTX 4070 Ti", createdAtMs = baseTimeMs + 1_000L, updatedAtMs = baseTimeMs + 4_000L, deleted = false, pinned = false)
      )
    )

    val (firstMerged, firstReport) = LanSyncMergeEngine.mergeBundles(localBundle, remoteBundle)
    val mergedRemById = firstMerged.reminders.associateBy { it.id }
    val mergedNoteById = firstMerged.quickNotes.associateBy { it.id }

    assertEquals("Newer Desktop Title", mergedRemById["r_shared"]!!.title)
    assertTrue("Remote tombstone must propagate", mergedRemById["r_del_remote"]!!.deleted)
    assertFalse("Tombstoned reminder must be disabled", mergedRemById["r_del_remote"]!!.enabled)
    assertTrue("Equal updatedAtMs tie-break must favor delete", mergedRemById["r_tie"]!!.deleted)
    assertEquals("Desktop Exclusive", mergedRemById["r_desktop_only"]!!.title)

    assertEquals("Newer local edit", mergedNoteById["n_shared"]!!.body)
    assertTrue(mergedNoteById["n_shared"]!!.pinned)
    assertEquals("Earliest createdAtMs should be preserved", baseTimeMs - 500L, mergedNoteById["n_shared"]!!.createdAtMs)
    assertTrue("Remote note tombstone must propagate", mergedNoteById["n_del"]!!.deleted)
    assertFalse("Tombstoned note must clear pin", mergedNoteById["n_del"]!!.pinned)
    assertEquals("RTX 4070 Ti", mergedNoteById["n_desktop_only"]!!.body)

    assertEquals(4, firstMerged.reminders.size)
    assertEquals(3, firstMerged.quickNotes.size)
    assertEquals(2, firstReport.remindersCount)
    assertEquals(2, firstReport.quickNotesCount)

    // Idempotence: merging again with remoteBundle yields identical reminder & note lists
    val (secondMerged, _) = LanSyncMergeEngine.mergeBundles(firstMerged, remoteBundle)
    assertEquals(firstMerged.reminders, secondMerged.reminders)
    assertEquals(firstMerged.quickNotes, secondMerged.quickNotes)
  }

  @Test
  fun sqliteV3AssistantTablesEncryptAtRestAndUseIndexes() {
    val sdkDir = File(System.getProperty("user.home"), "AppData/Local/Android/Sdk/platform-tools")
    val sqliteExe = File(sdkDir, "sqlite3.exe")
    assertTrue("sqlite3.exe must exist at ${sqliteExe.absolutePath}", sqliteExe.exists())

    val dbFile = File(tempDir, "assistant_v3_verify.db")
    val crypto = CryptoManager(context = null)

    fun runSql(sql: String): String {
      val proc = ProcessBuilder(sqliteExe.absolutePath, dbFile.absolutePath, sql)
        .redirectErrorStream(true)
        .start()
      val out = proc.inputStream.bufferedReader().readText().trim()
      assertEquals("sqlite3 error: $out", 0, proc.waitFor())
      return out
    }

    runSql(
      """
      CREATE TABLE IF NOT EXISTS assistant_reminders (
        id TEXT PRIMARY KEY,
        payload_enc TEXT NOT NULL,
        due_at_ms INTEGER NOT NULL,
        updated_at_ms INTEGER NOT NULL,
        deleted INTEGER NOT NULL DEFAULT 0
      );
      CREATE INDEX IF NOT EXISTS idx_assistant_reminders_updated ON assistant_reminders(deleted, updated_at_ms DESC);
      CREATE TABLE IF NOT EXISTS assistant_notes (
        id TEXT PRIMARY KEY,
        payload_enc TEXT NOT NULL,
        created_at_ms INTEGER NOT NULL,
        updated_at_ms INTEGER NOT NULL,
        pinned INTEGER NOT NULL DEFAULT 0,
        deleted INTEGER NOT NULL DEFAULT 0
      );
      CREATE INDEX IF NOT EXISTS idx_assistant_notes_updated ON assistant_notes(deleted, pinned DESC, updated_at_ms DESC);
      """.trimIndent()
    )

    val secretRemPayload = """{"id":"r1","title":"Top Secret Dentist Appointment #7788","dueAtMs":$baseTimeMs,"repeatIntervalMinutes":0,"enabled":true,"updatedAtMs":$baseTimeMs,"deleted":false}"""
    val secretNotePayload = """{"id":"n1","title":"Recovery Key","body":"Classified vault passphrase 0xCAFEBABE","createdAtMs":$baseTimeMs,"updatedAtMs":$baseTimeMs,"deleted":false,"pinned":true}"""

    val encRem = crypto.encrypt(secretRemPayload)
    val encNote = crypto.encrypt(secretNotePayload)
    runSql("INSERT INTO assistant_reminders VALUES ('r1', '$encRem', $baseTimeMs, $baseTimeMs, 0);")
    runSql("INSERT INTO assistant_notes VALUES ('n1', '$encNote', $baseTimeMs, $baseTimeMs, 1, 0);")

    val rawBytes = dbFile.readBytes().toString(Charsets.ISO_8859_1)
    assertFalse("Reminder plaintext must not exist on disk", rawBytes.contains("Top Secret Dentist Appointment"))
    assertFalse("Note plaintext must not exist on disk", rawBytes.contains("Classified vault passphrase"))

    val remPlan = runSql("EXPLAIN QUERY PLAN SELECT payload_enc FROM assistant_reminders WHERE deleted = 0 ORDER BY updated_at_ms DESC LIMIT 200;")
    val notePlan = runSql("EXPLAIN QUERY PLAN SELECT payload_enc FROM assistant_notes WHERE deleted = 0 ORDER BY pinned DESC, updated_at_ms DESC LIMIT 200;")
    assertTrue("Reminder query must use index: $remPlan", remPlan.contains("idx_assistant_reminders_updated"))
    assertTrue("Note query must use index: $notePlan", notePlan.contains("idx_assistant_notes_updated"))

    assertEquals(secretRemPayload, crypto.decrypt(runSql("SELECT payload_enc FROM assistant_reminders WHERE id='r1';")))
    assertEquals(secretNotePayload, crypto.decrypt(runSql("SELECT payload_enc FROM assistant_notes WHERE id='n1';")))
  }

  @Test
  fun dataRepositoryBidirectionalSyncExportAndCatchupMergePreservesVault() = runTest {
    val prefs = InMemorySharedPreferences()
    val app = createTestApp(prefs)
    val repo = DataRepository(app, CryptoManager(context = null), testDispatcher)

    repo.addAssistantReminder(
      CompanionReminder(id = "r_local", title = "Phone Reminder", dueAtMs = baseTimeMs + 60_000L, updatedAtMs = baseTimeMs + 1_000L)
    )
    repo.addAssistantQuickNote(
      QuickNoteItem(id = "n_local", title = "Phone Note", body = "Buy matcha", createdAtMs = baseTimeMs, updatedAtMs = baseTimeMs + 1_000L)
    )

    val exported = repo.exportSyncBundle()
    assertEquals(1, exported.reminders.size)
    assertEquals("r_local", exported.reminders[0].id)
    assertEquals(1, exported.quickNotes.size)
    assertEquals("n_local", exported.quickNotes[0].id)

    val desktopMerged = exported.copy(
      exportedAtMs = baseTimeMs + 10_000L,
      reminders = exported.reminders + CompanionReminder(
        id = "r_from_pc",
        title = "PC Synced Alarm",
        dueAtMs = baseTimeMs + 120_000L,
        updatedAtMs = baseTimeMs + 9_000L
      ),
      quickNotes = exported.quickNotes + QuickNoteItem(
        id = "n_from_pc",
        title = "PC Quick Note",
        body = "Synced from Windows Desktop",
        createdAtMs = baseTimeMs + 5_000L,
        updatedAtMs = baseTimeMs + 9_000L,
        pinned = true
      )
    )

    val applied = repo.applyMergedSyncBundleWithLocalCatchup(desktopMerged, exported)
    assertTrue(applied.reminders.any { it.id == "r_local" })
    assertTrue(applied.reminders.any { it.id == "r_from_pc" })
    assertTrue(applied.quickNotes.any { it.id == "n_local" })
    assertTrue(applied.quickNotes.any { it.id == "n_from_pc" && it.pinned })

    val vault = repo.loadAssistantVaultStore(includeDeleted = false)
    assertEquals(2, vault.reminders.size)
    assertEquals(2, vault.quickNotes.size)
    assertEquals("n_from_pc", vault.quickNotes.first().id)
  }

  @Test
  fun viewModelSupportsChatSearchAndQuickNotePinToggle() = runTest {
    val prefs = InMemorySharedPreferences()
    val app = createTestApp(prefs)
    val repo = DataRepository(app, CryptoManager(context = null), testDispatcher)
    val vm = MainScreenViewModel(
      application = app,
      repository = repo,
      ioDispatcher = testDispatcher,
      assistantActionExecutor = AndroidAssistantActionExecutor(app, repo) { Result.success(Unit) }
    )
    advanceUntilIdle()

    vm.sendMessage("Save note: check encrypted pin sorting")
    advanceUntilIdle()
    vm.confirmPendingAssistantAction()
    advanceUntilIdle()

    val savedNote = vm.uiState.value.assistantQuickNotes.first()
    assertFalse(savedNote.pinned)

    vm.toggleAssistantQuickNotePin(savedNote.id)
    advanceUntilIdle()
    assertTrue(vm.uiState.value.assistantQuickNotes.first { it.id == savedNote.id }.pinned)

    vm.setChatSearchActive(true)
    vm.updateChatSearchQuery("encrypted pin")
    advanceUntilIdle()
    assertTrue(vm.uiState.value.chatHistoryState.isSearchActive)
    assertEquals("encrypted pin", vm.uiState.value.chatHistoryState.searchQuery)

    vm.setChatSearchActive(false)
    assertFalse(vm.uiState.value.chatHistoryState.isSearchActive)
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

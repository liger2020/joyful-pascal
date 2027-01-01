package com.joyfulpascal.companion.data

import android.content.ContentValues
import android.content.Context
import android.content.SharedPreferences
import android.database.sqlite.SQLiteDatabase
import android.database.sqlite.SQLiteOpenHelper
import androidx.core.content.edit
import androidx.core.database.sqlite.transaction
import com.joyfulpascal.companion.ai.AssistantVaultStore
import com.joyfulpascal.companion.ai.ChatHistoryPage
import com.joyfulpascal.companion.ai.CompanionReminder
import com.joyfulpascal.companion.ai.QuickNoteItem
import com.joyfulpascal.companion.sync.LanSyncMergeEngine
import java.util.UUID
import java.util.concurrent.atomic.AtomicInteger
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json

/**
 * AES-256-GCM encrypted SQLite + SharedPreferences store for chat transcripts,
 * pinned companion facts, structured memory blocks, and LAN sync bundle export/import.
 */
internal class ChatAndMemoryStore(
  context: Context,
  private val prefs: SharedPreferences,
  private val json: Json,
  private val cryptoManager: CryptoManager,
  private val repoLock: Any,
  private val settingsStore: SettingsStore,
  private val rosterStore: RosterStore,
  private val ragStoreManager: RagKnowledgeStoreManager,
  private val photoDiaryStoreManager: PhotoDiaryStoreManager,
  private val wardrobeStoreManager: WardrobeStoreManager,
  private val socraticDebateStoreManager: SocraticDebateStoreManager,
  private val scrapbookStoreManager: ScrapbookStoreManager,
  private val creatorPackStoreManager: CreatorPackStoreManager,
  private val assistantVaultStoreManager: AssistantVaultStoreManager,
  private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO
) {

  companion object {
    private const val TAG = "ChatAndMemoryStore"
    private const val DATABASE_NAME = "companion_memory.db"
    private const val DATABASE_VERSION = 3
    private const val KEY_DEFAULT_MEMORIES_SEEDED = "default_memories_seeded"
    private const val KEY_MEMORY_BLOCKS_ENCRYPTED = "memory_blocks_encrypted"
    private const val MAX_MEMORY_BLOCKS = 80
    private const val MAX_PINNED_MEMORIES = 50
    private const val MAX_CHAT_HISTORY = 200
    private const val SEARCH_BATCH_SIZE = 250
    private const val INITIAL_WELCOME_MESSAGE_ID = "initial_welcome_msg"
    private const val CORRUPTED_MESSAGE_PLACEHOLDER = "[Encrypted message could not be restored]"
    internal const val SQLITE_JOURNAL_MODE = "WAL"
    internal const val SQLITE_SYNCHRONOUS_MODE = "NORMAL"
    internal const val SQLITE_WAL_AUTOCHECKPOINT_PAGES = 200
    private val VALID_WAL_CHECKPOINT_MODES = setOf("PASSIVE", "TRUNCATE")

    /**
     * Coordinates a cross-DB LAN sync commit across `companion_memory.db` (primary) and
     * `rag_study_vault.db` (secondary) with zero split-brain:
     * 1. Snapshot secondary DB state before writing.
     * 2. Write primary DB inside an uncommitted transaction.
     * 3. Commit secondary DB BEFORE marking primary DB successful (so secondary failure natively
     *    rolls back primary DB via `endPrimary()`).
     * 4. If primary DB's final `endPrimary()` commit throws after secondary committed, restore
     *    secondary DB from its pre-commit snapshot.
     */
    internal fun <S> executeCoordinatedCrossDbCommit(
      snapshotSecondary: () -> S?,
      beginPrimary: () -> Unit,
      writePrimary: () -> Unit,
      commitSecondary: () -> Unit,
      markPrimarySuccessful: () -> Unit,
      endPrimary: () -> Unit,
      restoreSecondary: (S) -> Unit
    ) {
      val priorSecondary = snapshotSecondary()
      var secondaryCommitted = false
      beginPrimary()
      try {
        writePrimary()
        commitSecondary()
        secondaryCommitted = true
        markPrimarySuccessful()
      } finally {
        try {
          endPrimary()
        } catch (commitErr: Throwable) {
          if (secondaryCommitted && priorSecondary != null) {
            runCatching { restoreSecondary(priorSecondary) }
          }
          throw commitErr
        }
      }
    }
  }

  internal interface CrossDbSyncTestDriver {
    fun snapshotSecondary(): Any?
    fun beginPrimary()
    fun writePrimary(
      encryptedPinnedFacts: List<String>,
      encodedChatRows: List<ContentValues>,
      encodedRemRows: List<ContentValues>,
      encodedNoteRows: List<ContentValues>
    )
    fun commitSecondary()
    fun markPrimarySuccessful()
    fun endPrimary()
    fun restoreSecondary(snapshot: Any)
  }

  private val dbHelper = CompanionDatabaseHelper(context)
  @Volatile
  internal var sqliteSyncCommitOverrideForTest: ((List<String>, List<ContentValues>, List<ContentValues>, List<ContentValues>) -> Unit)? = null
  @Volatile
  internal var crossDbSyncTestDriver: CrossDbSyncTestDriver? = null
  @Volatile
  internal var onInsertOrUpdateMessageForTest: ((ChatMessage) -> Unit)? = null

  fun close() = synchronized(repoLock) {
    runCatching { dbHelper.close() }
  }

  internal fun dbHelperCloseCountForTest(): Int = dbHelper.closeCountForTest()

  init {
    assistantVaultStoreManager.sqliteLoadHookLocked = { loadAssistantVaultFromSqliteLocked() }
    assistantVaultStoreManager.sqlitePersistHookLocked = { store -> persistAssistantVaultToSqliteLocked(store) }
  }

  private fun openWritableDbOrNull(operation: String): SQLiteDatabase? {
    return try {
      dbHelper.writableDatabase
    } catch (e: RuntimeException) {
      val msg = e.message.orEmpty()
      if (!msg.contains("not mocked", ignoreCase = true)) {
        safeRepoLogW(TAG, "SQLite writableDatabase failed during $operation", e)
      }
      null
    }
  }

  /**
   * Runs a bounded SQLite WAL checkpoint (whitelisted PASSIVE/TRUNCATE only) to keep WAL growth
   * controlled and minimize flash wear when the app backgrounds.
   */
  fun checkpointDatabaseWal(mode: String = "PASSIVE"): Boolean = synchronized(repoLock) {
    val safeMode = mode.trim().uppercase()
    if (safeMode !in VALID_WAL_CHECKPOINT_MODES) return@synchronized false
    val db = openWritableDbOrNull("checkpointDatabaseWal") ?: return@synchronized false
    runCatching {
      db.rawQuery("PRAGMA wal_checkpoint($safeMode)", null).use { cursor ->
        cursor.moveToFirst()
      }
      true
    }.onFailure { err ->
      safeRepoLogW(TAG, "SQLite WAL checkpoint ($safeMode) warning", err)
    }.getOrDefault(false)
  }

  private fun buildMessageContentValues(msg: ChatMessage): ContentValues? {
    val safeMsg = DataRepository.sanitizeImportedChatMessage(msg)
    val encryptedText = cryptoManager.encryptOrNull(safeMsg.text)
    if (encryptedText == null) {
      safeRepoLogW(TAG, "Refusing to persist plaintext chat message: encryption unavailable")
      return null
    }
    return ContentValues().apply {
      put("id", safeMsg.id)
      put("role", safeMsg.role.name)
      put("text", encryptedText)
      put("emotion", safeMsg.emotion)
      put("gesture", safeMsg.gesture)
      put("timestamp_ms", safeMsg.timestampMs)
      if (safeMsg.tokensPerSec != null) {
        put("tokens_per_sec", safeMsg.tokensPerSec)
      } else {
        putNull("tokens_per_sec")
      }
    }
  }

  suspend fun loadChatHistoryPage(limit: Int = 60, beforeTimestampMs: Long? = null): ChatHistoryPage = withContext(ioDispatcher) {
    synchronized(repoLock) {
      loadChatHistoryPageLocked(limit.coerceIn(1, 200), beforeTimestampMs)
    }
  }

  suspend fun searchChatHistory(query: String, limit: Int = 50): List<ChatMessage> = withContext(ioDispatcher) {
    val needle = query.trim().lowercase()
    if (needle.isEmpty()) return@withContext emptyList()
    val safeLimit = limit.coerceIn(1, 100)
    synchronized(repoLock) {
      val db = openWritableDbOrNull("searchChatHistory") ?: return@synchronized emptyList()
      val matches = ArrayList<ChatMessage>(safeLimit)
      var cursorBeforeTs: Long? = null
      while (matches.size < safeLimit) {
        val batch = queryChatRowsLocked(db, SEARCH_BATCH_SIZE, cursorBeforeTs)
        if (batch.isEmpty()) break
        for (msg in batch) {
          if (msg.text.lowercase().contains(needle)) {
            matches.add(msg)
            if (matches.size >= safeLimit) break
          }
        }
        val oldestTs = batch.last().timestampMs
        if (cursorBeforeTs != null && oldestTs >= cursorBeforeTs) break
        cursorBeforeTs = oldestTs
        if (batch.size < SEARCH_BATCH_SIZE) break
      }
      matches
    }
  }

  private fun countChatMessagesLocked(db: SQLiteDatabase): Int {
    return db.rawQuery("SELECT COUNT(*) FROM chat_messages", null).use { c ->
      if (c.moveToFirst()) c.getInt(0) else 0
    }
  }

  private fun queryChatRowsLocked(db: SQLiteDatabase, limit: Int, beforeTimestampMs: Long?): List<ChatMessage> {
    val selection = if (beforeTimestampMs != null) "timestamp_ms < ?" else null
    val selectionArgs = if (beforeTimestampMs != null) arrayOf(beforeTimestampMs.toString()) else null
    val list = mutableListOf<ChatMessage>()
    val legacyMigrations = mutableListOf<Pair<String, String>>()
    db.query(
      "chat_messages",
      arrayOf("id", "role", "text", "emotion", "gesture", "timestamp_ms", "tokens_per_sec"),
      selection,
      selectionArgs,
      null,
      null,
      "timestamp_ms DESC",
      limit.toString()
    ).use { cursor ->
      while (cursor.moveToNext()) {
        val id = cursor.getString(0)
        val roleStr = cursor.getString(1)
        val rawText = cursor.getString(2)
        val text = if (!cryptoManager.isEncrypted(rawText)) {
          val encrypted = cryptoManager.encryptOrNull(rawText)
          if (encrypted != null && cryptoManager.isEncrypted(encrypted)) {
            legacyMigrations.add(id to encrypted)
          }
          rawText
        } else {
          val decrypted = cryptoManager.decrypt(rawText)
          if (cryptoManager.isEncrypted(decrypted)) {
            CORRUPTED_MESSAGE_PLACEHOLDER
          } else {
            decrypted
          }
        }
        val emotion = cursor.getString(3) ?: "neutral"
        val gesture = cursor.getString(4) ?: "Idle"
        val ts = cursor.getLong(5)
        val rawTps = if (cursor.isNull(6)) null else cursor.getFloat(6)
        val tps = rawTps?.takeIf { it.isFinite() && it > 0f }
        val role = runCatching { MessageRole.valueOf(roleStr) }.onFailure { err ->
          safeRepoLogW(TAG, "Unknown chat message role '$roleStr'; defaulting to ASSISTANT", err)
        }.getOrDefault(MessageRole.ASSISTANT)
        list.add(
          ChatMessage(
            id = id,
            role = role,
            text = text,
            emotion = emotion,
            gesture = gesture,
            timestampMs = ts,
            isStreaming = false,
            tokensPerSec = tps
          )
        )
      }
    }
    if (legacyMigrations.isNotEmpty()) {
      db.transaction {
        for ((id, encryptedText) in legacyMigrations) {
          val cv = ContentValues().apply { put("text", encryptedText) }
          update("chat_messages", cv, "id = ?", arrayOf(id))
        }
      }
    }
    return list
  }

  private fun loadChatHistoryPageLocked(limit: Int, beforeTimestampMs: Long?): ChatHistoryPage {
    val db = openWritableDbOrNull("loadChatHistoryPage") ?: return ChatHistoryPage(emptyList(), false, 0)
    val totalCount = countChatMessagesLocked(db)
    if (beforeTimestampMs == null && totalCount == 0) {
      val initial = loadChatHistoryLocked(limit)
      return ChatHistoryPage(messages = initial, hasMoreOlder = false, totalCount = initial.size)
    }
    val rowsDesc = queryChatRowsLocked(db, limit + 1, beforeTimestampMs)
    val hasMore = rowsDesc.size > limit
    val pageMessages = rowsDesc.take(limit).reversed()
    return ChatHistoryPage(messages = pageMessages, hasMoreOlder = hasMore, totalCount = totalCount)
  }

  private fun loadAssistantVaultFromSqliteLocked(): AssistantVaultStore? {
    val db = openWritableDbOrNull("loadAssistantVault") ?: return null
    val reminders = ArrayList<CompanionReminder>()
    db.query(
      "assistant_reminders",
      arrayOf("payload"),
      null,
      null,
      null,
      null,
      "updated_at_ms DESC",
      AssistantVaultStoreManager.MAX_REMINDERS.toString()
    ).use { cursor ->
      while (cursor.moveToNext()) {
        val raw = cursor.getString(0) ?: continue
        val dec = cryptoManager.decrypt(raw)
        if (dec.isNotBlank() && !cryptoManager.isEncrypted(dec)) {
          runCatching { json.decodeFromString<CompanionReminder>(dec) }.getOrNull()?.let(reminders::add)
        }
      }
    }
    val notes = ArrayList<QuickNoteItem>()
    db.query(
      "assistant_notes",
      arrayOf("payload"),
      null,
      null,
      null,
      null,
      "updated_at_ms DESC",
      AssistantVaultStoreManager.MAX_QUICK_NOTES.toString()
    ).use { cursor ->
      while (cursor.moveToNext()) {
        val raw = cursor.getString(0) ?: continue
        val dec = cryptoManager.decrypt(raw)
        if (dec.isNotBlank() && !cryptoManager.isEncrypted(dec)) {
          runCatching { json.decodeFromString<QuickNoteItem>(dec) }.getOrNull()?.let(notes::add)
        }
      }
    }
    return AssistantVaultStore(reminders = reminders, quickNotes = notes)
  }

  private fun prepareAssistantVaultSqliteRowsOrThrow(
    store: AssistantVaultStore
  ): Pair<List<ContentValues>, List<ContentValues>> {
    val remRows = ArrayList<ContentValues>(store.reminders.size)
    for (r in store.reminders) {
      val enc = cryptoManager.encryptOrNull(json.encodeToString(r))
        ?: throw IllegalStateException("Fail-closed AES-256-GCM encryption failed for assistant_reminders")
      remRows.add(
        ContentValues().apply {
          put("id", r.id)
          put("payload", enc)
          put("due_at_ms", r.dueAtMs)
          put("updated_at_ms", r.updatedAtMs)
          put("deleted", if (r.deleted) 1 else 0)
        }
      )
    }
    val noteRows = ArrayList<ContentValues>(store.quickNotes.size)
    for (n in store.quickNotes) {
      val enc = cryptoManager.encryptOrNull(json.encodeToString(n))
        ?: throw IllegalStateException("Fail-closed AES-256-GCM encryption failed for assistant_notes")
      noteRows.add(
        ContentValues().apply {
          put("id", n.id)
          put("payload", enc)
          put("updated_at_ms", n.updatedAtMs)
          put("deleted", if (n.deleted) 1 else 0)
        }
      )
    }
    return remRows to noteRows
  }

  private fun persistAssistantVaultToSqliteLocked(store: AssistantVaultStore) {
    val db = openWritableDbOrNull("persistAssistantVault") ?: return
    val (remRows, noteRows) = try {
      prepareAssistantVaultSqliteRowsOrThrow(store)
    } catch (e: IllegalStateException) {
      safeRepoLogW(TAG, "Skipping assistant vault SQLite mirror: ${e.message}")
      return
    }
    db.transaction {
      delete("assistant_reminders", null, null)
      for (cv in remRows) {
        insertWithOnConflict("assistant_reminders", null, cv, SQLiteDatabase.CONFLICT_REPLACE)
      }
      delete("assistant_notes", null, null)
      for (cv in noteRows) {
        insertWithOnConflict("assistant_notes", null, cv, SQLiteDatabase.CONFLICT_REPLACE)
      }
    }
  }

  private fun loadChatHistoryLocked(limit: Int = 60): List<ChatMessage> {
    val db = openWritableDbOrNull("sqliteAccess") ?: return emptyList()
    val list = mutableListOf<ChatMessage>()
    val legacyMigrations = mutableListOf<Pair<String, String>>()
    db.query(
      "chat_messages",
      arrayOf("id", "role", "text", "emotion", "gesture", "timestamp_ms", "tokens_per_sec"),
      null,
      null,
      null,
      null,
      "timestamp_ms DESC",
      limit.toString()
    ).use { cursor ->
      while (cursor.moveToNext()) {
        val id = cursor.getString(0)
        val roleStr = cursor.getString(1)
        val rawText = cursor.getString(2)
        val text = if (!cryptoManager.isEncrypted(rawText)) {
          val encrypted = cryptoManager.encryptOrNull(rawText)
          if (encrypted != null && cryptoManager.isEncrypted(encrypted)) {
            legacyMigrations.add(id to encrypted)
          }
          rawText
        } else {
          val decrypted = cryptoManager.decrypt(rawText)
          if (cryptoManager.isEncrypted(decrypted)) {
            CORRUPTED_MESSAGE_PLACEHOLDER
          } else {
            decrypted
          }
        }
        val emotion = cursor.getString(3) ?: "neutral"
        val gesture = cursor.getString(4) ?: "Idle"
        val ts = cursor.getLong(5)
        val rawTps = if (cursor.isNull(6)) null else cursor.getFloat(6)
        val tps = rawTps?.takeIf { it.isFinite() && it > 0f }
        val role = runCatching { MessageRole.valueOf(roleStr) }.onFailure { err ->
          safeRepoLogW(TAG, "Unknown chat message role '$roleStr'; defaulting to ASSISTANT", err)
        }.getOrDefault(MessageRole.ASSISTANT)
        list.add(
          ChatMessage(
            id = id,
            role = role,
            text = text,
            emotion = emotion,
            gesture = gesture,
            timestampMs = ts,
            isStreaming = false,
            tokensPerSec = tps
          )
        )
      }
    }

    if (legacyMigrations.isNotEmpty()) {
      db.transaction {
        for ((id, encryptedText) in legacyMigrations) {
          val cv = ContentValues().apply { put("text", encryptedText) }
          update("chat_messages", cv, "id = ?", arrayOf(id))
        }
      }
    }

    return if (list.isEmpty()) {
      val welcome = ChatMessage(
        id = INITIAL_WELCOME_MESSAGE_ID,
        role = MessageRole.ASSISTANT,
        text = "Welcome back! I'm Miyuki, running directly on your Pixel 10 Pro XL's built-in Gemini Nano. Tap on me, use your voice, or type below whenever you'd like to talk.",
        emotion = "happy",
        gesture = "Wave",
        timestampMs = System.currentTimeMillis()
      )
      buildMessageContentValues(welcome)?.let { cv ->
        db.insertWithOnConflict("chat_messages", null, cv, SQLiteDatabase.CONFLICT_IGNORE)
      }
      listOf(welcome)
    } else {
      list.reversed()
    }
  }

  suspend fun insertOrUpdateMessage(msg: ChatMessage) = withContext(ioDispatcher) {
    synchronized(repoLock) {
      onInsertOrUpdateMessageForTest?.invoke(msg)
      val db = openWritableDbOrNull("sqliteAccess") ?: return@synchronized
      val cv = buildMessageContentValues(msg) ?: return@synchronized
      db.insertWithOnConflict("chat_messages", null, cv, SQLiteDatabase.CONFLICT_REPLACE)
    }
  }

  suspend fun clearChatHistory(): List<ChatMessage> = withContext(ioDispatcher) {
    synchronized(repoLock) {
      val fresh = ChatMessage(
        id = UUID.randomUUID().toString(),
        role = MessageRole.ASSISTANT,
        text = "Our conversation log has been cleared. How may I assist you today?",
        emotion = "relaxed",
        gesture = "Bow",
        timestampMs = System.currentTimeMillis()
      )
      val db = openWritableDbOrNull("sqliteAccess")
      if (db != null) {
        val cv = buildMessageContentValues(fresh)
        db.transaction {
          delete("chat_messages", null, null)
          if (cv != null) {
            insertWithOnConflict("chat_messages", null, cv, SQLiteDatabase.CONFLICT_REPLACE)
          }
        }
      }
      listOf(fresh)
    }
  }

  private fun readAndMigratePinnedMemoriesLocked(db: SQLiteDatabase): MutableList<String> {
    val facts = mutableListOf<String>()
    val legacyMigrations = mutableListOf<Pair<Long, String>>()
    db.query("pinned_memories", arrayOf("id", "fact"), null, null, null, null, "id ASC").use { cursor ->
      while (cursor.moveToNext()) {
        val id = cursor.getLong(0)
        val raw = cursor.getString(1)
        if (!cryptoManager.isEncrypted(raw)) {
          val encrypted = cryptoManager.encryptOrNull(raw)
          if (encrypted != null && cryptoManager.isEncrypted(encrypted)) {
            legacyMigrations.add(id to encrypted)
          }
          facts.add(raw)
        } else {
          val decrypted = cryptoManager.decrypt(raw)
          if (!cryptoManager.isEncrypted(decrypted)) {
            facts.add(decrypted)
          } else {
            safeRepoLogW(TAG, "Skipping corrupted pinned memory row id=$id")
          }
        }
      }
    }

    if (legacyMigrations.isNotEmpty()) {
      db.transaction {
        for ((id, encryptedFact) in legacyMigrations) {
          val cv = ContentValues().apply { put("fact", encryptedFact) }
          update("pinned_memories", cv, "id = ?", arrayOf(id.toString()))
        }
      }
    }

    if (facts.isEmpty() && !prefs.getBoolean(KEY_DEFAULT_MEMORIES_SEEDED, false)) {
      val defaults = listOf(
        "User owns a Google Pixel 10 Pro XL running on-device Gemini Nano via AICore.",
        "Miyuki's 3D avatar is Shiba Miyuki V9.1 (shiba_miyuki.vrm & shiba_miyuki.glb: 126,086 triangles, 54 humanoid bones, 19 expressions, 15 SpringBone physics chains)."
      )
      val now = System.currentTimeMillis()
      val encryptedDefaults = defaults.mapNotNull { defaultFact -> cryptoManager.encryptOrNull(defaultFact) }
      if (encryptedDefaults.size == defaults.size) {
        db.transaction {
          for (encFact in encryptedDefaults) {
            val cv = ContentValues().apply {
              put("fact", encFact)
              put("created_at", now)
            }
            insertWithOnConflict("pinned_memories", null, cv, SQLiteDatabase.CONFLICT_IGNORE)
          }
        }
        prefs.edit { putBoolean(KEY_DEFAULT_MEMORIES_SEEDED, true) }
      }
      facts.addAll(defaults)
    }

    return facts
  }

  suspend fun loadPinnedMemories(): List<String> = withContext(ioDispatcher) {
    synchronized(repoLock) {
      val db = openWritableDbOrNull("sqliteAccess")
      if (db != null) {
        readAndMigratePinnedMemoriesLocked(db)
      } else {
        loadMemoryBlocksLocked().filter { it.isPinned }.map { it.content }
      }
    }
  }

  suspend fun addPinnedMemory(fact: String): List<String> = withContext(ioDispatcher) {
    synchronized(repoLock) {
      val trimmed = fact.trim()
      val db = openWritableDbOrNull("sqliteAccess")
      val updatedPinned = if (db != null) {
        val existing = readAndMigratePinnedMemoriesLocked(db)
        if (trimmed.isNotEmpty() && !existing.contains(trimmed)) {
          val encrypted = cryptoManager.encryptOrNull(trimmed)
          if (encrypted != null) {
            val cv = ContentValues().apply {
              put("fact", encrypted)
              put("created_at", System.currentTimeMillis())
            }
            db.insertWithOnConflict("pinned_memories", null, cv, SQLiteDatabase.CONFLICT_IGNORE)
          } else {
            safeRepoLogW(TAG, "Refusing to persist plaintext pinned memory: encryption unavailable")
          }
          existing + trimmed
        } else {
          existing
        }
      } else {
        val current = loadMemoryBlocksLocked().filter { it.isPinned }.map { it.content }.toMutableList()
        if (trimmed.isNotEmpty() && !current.contains(trimmed)) current.add(trimmed)
        current
      }
      if (trimmed.isNotEmpty()) {
        syncPinnedFactIntoMemoryBlocksLocked(trimmed, isPinned = true)
      }
      updatedPinned
    }
  }

  suspend fun removePinnedMemory(fact: String): List<String> = withContext(ioDispatcher) {
    synchronized(repoLock) {
      val target = fact.trim()
      if (target.isEmpty()) {
        val db = openWritableDbOrNull("sqliteAccess")
        return@synchronized if (db != null) {
          readAndMigratePinnedMemoriesLocked(db)
        } else {
          loadMemoryBlocksLocked().filter { it.isPinned }.map { it.content }
        }
      }
      val db = openWritableDbOrNull("sqliteAccess")
      val remaining = if (db != null) {
        val idsToDelete = mutableListOf<Long>()
        db.query("pinned_memories", arrayOf("id", "fact"), null, null, null, null, null).use { cursor ->
          while (cursor.moveToNext()) {
            val id = cursor.getLong(0)
            val rawFact = cursor.getString(1)
            val decrypted = cryptoManager.decrypt(rawFact).trim()
            if (decrypted == target || rawFact.trim() == target) {
              idsToDelete.add(id)
            }
          }
        }
        if (idsToDelete.isNotEmpty()) {
          db.transaction {
            for (id in idsToDelete) {
              delete("pinned_memories", "id = ?", arrayOf(id.toString()))
            }
          }
        }
        readAndMigratePinnedMemoriesLocked(db)
      } else {
        loadMemoryBlocksLocked().filter { it.isPinned && it.content.trim() != target }.map { it.content }
      }
      syncPinnedFactIntoMemoryBlocksLocked(target, isPinned = false)
      remaining
    }
  }

  fun loadMemoryBlocks(): List<MemoryBlock> = synchronized(repoLock) {
    loadMemoryBlocksLocked()
  }

  private fun loadMemoryBlocksLocked(): List<MemoryBlock> = loadMemoryBlocksWithStatusLocked().first

  /**
   * Returns (blocks, transientDecryptFailed). When KEY_MEMORY_BLOCKS_ENCRYPTED exists on disk
   * but transient AndroidKeyStore decryption fails, NEVER overwrites KEY_MEMORY_BLOCKS_ENCRYPTED
   * with a legacy migration (which would permanently wipe all non-pinned memory blocks).
   */
  private fun loadMemoryBlocksWithStatusLocked(): Pair<List<MemoryBlock>, Boolean> {
    val encrypted = prefs.getString(KEY_MEMORY_BLOCKS_ENCRYPTED, null)
    if (encrypted != null) {
      val decoded = runCatching {
        val rawJson = cryptoManager.decrypt(encrypted)
        if (cryptoManager.isEncrypted(rawJson) || rawJson.isBlank()) {
          error("Decryption returned ciphertext or blank payload")
        }
        json.decodeFromString<List<MemoryBlock>>(rawJson)
      }.onFailure { err ->
        safeRepoLogW(TAG, "Transient failure decoding encrypted memory blocks; preserving ciphertext on disk", err)
      }.getOrNull()
      if (decoded != null) {
        return decoded.take(MAX_MEMORY_BLOCKS) to false
      }
      val db = openWritableDbOrNull("sqliteAccess")
      val legacyPinned = if (db != null) readAndMigratePinnedMemoriesLocked(db) else emptyList()
      val now = System.currentTimeMillis()
      val readOnlyFallback = legacyPinned.take(MAX_MEMORY_BLOCKS).map { text ->
        MemoryBlock(
          id = LanSyncMergeEngine.deterministicLegacyPinId(text),
          category = DataRepository.inferMemoryCategory(text),
          content = text,
          confidence = 1.0f,
          createdAtMs = now,
          updatedAtMs = now,
          sourceSessionId = "migrated",
          isPinned = true
        )
      }
      // Do NOT overwrite KEY_MEMORY_BLOCKS_ENCRYPTED when encrypted != null!
      return readOnlyFallback to true
    }

    val db = openWritableDbOrNull("sqliteAccess")
    val legacyPinned = if (db != null) readAndMigratePinnedMemoriesLocked(db) else emptyList()
    val now = System.currentTimeMillis()
    val migrated = legacyPinned.take(MAX_MEMORY_BLOCKS).map { text ->
      MemoryBlock(
        id = LanSyncMergeEngine.deterministicLegacyPinId(text),
        category = DataRepository.inferMemoryCategory(text),
        content = text,
        confidence = 1.0f,
        createdAtMs = now,
        updatedAtMs = now,
        sourceSessionId = "migrated",
        isPinned = true
      )
    }
    saveMemoryBlocksPrefsLocked(migrated)
    return migrated to false
  }

  fun saveMemoryBlocks(blocks: List<MemoryBlock>) = synchronized(repoLock) {
    val safe = blocks.filter { it.content.isNotBlank() }.take(MAX_MEMORY_BLOCKS)
    saveMemoryBlocksPrefsLocked(safe)
    syncPinnedMemoriesTableFromBlocksLocked(safe)
  }

  private fun saveMemoryBlocksPrefsLocked(blocks: List<MemoryBlock>) {
    val jsonString = json.encodeToString(blocks.take(MAX_MEMORY_BLOCKS))
    val encrypted = cryptoManager.encryptOrNull(jsonString)
    if (encrypted == null) {
      safeRepoLogW(TAG, "Refusing to persist plaintext memory blocks: encryption unavailable")
      return
    }
    prefs.edit { putString(KEY_MEMORY_BLOCKS_ENCRYPTED, encrypted) }
  }

  private fun syncPinnedFactIntoMemoryBlocksLocked(fact: String, isPinned: Boolean) {
    val cleanFact = fact.trim()
    if (cleanFact.isBlank()) return
    val (loadedBlocks, transientDecryptFailed) = loadMemoryBlocksWithStatusLocked()
    if (transientDecryptFailed) {
      safeRepoLogW(TAG, "Skipping memory-block overwrite during transient decryption failure to protect existing blocks")
      return
    }
    val current = loadedBlocks.toMutableList()
    val now = System.currentTimeMillis()
    val idx = current.indexOfFirst { it.content.trim().equals(cleanFact, ignoreCase = true) }
    if (idx >= 0) {
      if (isPinned) {
        current[idx] = current[idx].copy(isPinned = true, updatedAtMs = now)
      } else {
        current.removeAt(idx)
      }
    } else if (isPinned && current.size < MAX_MEMORY_BLOCKS) {
      current.add(
        MemoryBlock(
          id = LanSyncMergeEngine.deterministicLegacyPinId(cleanFact),
          category = DataRepository.inferMemoryCategory(cleanFact),
          content = cleanFact,
          confidence = 1.0f,
          createdAtMs = now,
          updatedAtMs = now,
          sourceSessionId = "pinned",
          isPinned = true
        )
      )
    }
    saveMemoryBlocksPrefsLocked(current)
  }

  private fun syncPinnedMemoriesTableFromBlocksLocked(blocks: List<MemoryBlock>) {
    val db = openWritableDbOrNull("sqliteAccess") ?: return
    val pinned = blocks.filter { it.isPinned }.map { it.content.trim() }.distinct().take(MAX_PINNED_MEMORIES)
    val now = System.currentTimeMillis()
    val encryptedFacts = pinned.mapNotNull { fact -> cryptoManager.encryptOrNull(fact) }
    if (encryptedFacts.size != pinned.size) {
      safeRepoLogW(TAG, "Refusing to overwrite pinned_memories table: encryption unavailable")
      return
    }
    db.transaction {
      delete("pinned_memories", null, null)
      for (encFact in encryptedFacts) {
        val cv = ContentValues().apply {
          put("fact", encFact)
          put("created_at", now)
        }
        insertWithOnConflict("pinned_memories", null, cv, SQLiteDatabase.CONFLICT_IGNORE)
      }
    }
    prefs.edit { putBoolean(KEY_DEFAULT_MEMORIES_SEEDED, true) }
  }

  fun exportSyncBundle(nowMs: Long = System.currentTimeMillis()): CompanionSyncBundle = synchronized(repoLock) {
    exportSyncBundleLocked(nowMs)
  }

  private fun exportSyncBundleLocked(nowMs: Long): CompanionSyncBundle {
    val settings = settingsStore.loadSettings()
    val blocks = loadMemoryBlocksLocked()
    val db = openWritableDbOrNull("sqliteAccess")
    val pinned = if (db != null) {
      readAndMigratePinnedMemoriesLocked(db)
    } else {
      blocks.filter { it.isPinned }.map { it.content }
    }
    val chat = loadChatHistoryLocked(MAX_CHAT_HISTORY).map { DataRepository.sanitizeImportedChatMessage(it) }
    val focus = settingsStore.loadDailyFocusHistory()
    val arcs = settingsStore.loadStoryArcProgress()
    val roster = rosterStore.loadRosterStoreLocked()
    val ragStore = ragStoreManager.loadStoreLocked()
    val exportedRagDocs = LanSyncMergeEngine.mergeRagDocuments(
      ragStore.documents.map { it.toSummary() },
      ragStore.syncedRemoteSummaries
    )
    val photoStore = photoDiaryStoreManager.loadStoreLocked()
    val exportedPhotos = LanSyncMergeEngine.mergePhotoDiaryEntries(
      photoStore.entries,
      photoStore.syncedRemoteSummaries
    )
    val modPackStore = creatorPackStoreManager.loadStoreLocked()
    val exportedPacks = LanSyncMergeEngine.mergeModPacks(
      modPackStore.packs,
      modPackStore.syncedRemotePacks
    )
    val exportedAssistantVault = assistantVaultStoreManager.exportForSyncLocked()
    val bondState = settingsStore.loadCompanionBondStateLocked()
    val photoWallState = photoDiaryStoreManager.loadPhotoWallStateLocked()
    val wardrobeStudioState = wardrobeStoreManager.loadStateLocked()
    val socraticDebateState = socraticDebateStoreManager.loadStateLocked()
    val scrapbookState = scrapbookStoreManager.loadStateLocked()
    val choreographyCoachState = settingsStore.loadChoreographyCoachStateLocked()

    val exportedFsrs = if (ragStore.fsrsCards.size > com.joyfulpascal.companion.ai.StudyVaultCaps.MAX_SYNCED_FSRS_CARDS) {
      ragStore.fsrsCards
        .sortedWith(compareByDescending<FsrsCardState> { it.updatedAtUtcMs }.thenBy { it.cardKey })
        .take(com.joyfulpascal.companion.ai.StudyVaultCaps.MAX_SYNCED_FSRS_CARDS)
    } else {
      ragStore.fsrsCards
    }

    return CompanionSyncBundle(
      schemaVersion = 2,
      exportedAtMs = nowMs,
      settings = settings,
      pinnedMemories = pinned.take(MAX_PINNED_MEMORIES),
      memoryBlocks = blocks.take(MAX_MEMORY_BLOCKS),
      chatHistory = chat.takeLast(MAX_CHAT_HISTORY),
      dailyFocusHistory = focus.takeLast(SettingsStore.MAX_DAILY_FOCUS_DAYS),
      storyArcs = arcs,
      characterRoster = roster,
      ragDocuments = exportedRagDocs,
      photoDiaryEntries = exportedPhotos,
      creatorPacks = exportedPacks,
      reminders = exportedAssistantVault.reminders,
      quickNotes = exportedAssistantVault.quickNotes,
      companionBondState = bondState,
      fsrsCards = exportedFsrs,
      photoWallState = photoWallState,
      wardrobeStudioState = wardrobeStudioState,
      socraticDebateState = socraticDebateState,
      scrapbookState = scrapbookState,
      choreographyCoachState = choreographyCoachState
    )
  }

  fun applyMergedSyncBundle(merged: CompanionSyncBundle) = synchronized(repoLock) {
    applyMergedSyncBundleLocked(merged)
  }

  fun applyMergedSyncBundleWithLocalCatchup(
    merged: CompanionSyncBundle,
    exportedLocalBundle: CompanionSyncBundle
  ): CompanionSyncBundle = synchronized(repoLock) {
    val currentLocal = exportSyncBundleLocked(nowMs = System.currentTimeMillis())
    val exportTs = exportedLocalBundle.exportedAtMs

    val exportedMsgIds = exportedLocalBundle.chatHistory.mapTo(HashSet()) { it.id }
    val newMessages = currentLocal.chatHistory.filter { msg ->
      msg.timestampMs > exportTs || msg.id !in exportedMsgIds
    }

    val exportedBlockIds = exportedLocalBundle.memoryBlocks.mapTo(HashSet()) { it.id }
    val exportedBlockContents = exportedLocalBundle.memoryBlocks.mapTo(HashSet()) { it.content.trim().lowercase() }
    val newBlocks = currentLocal.memoryBlocks.filter { block ->
      block.updatedAtMs > exportTs ||
        (block.id !in exportedBlockIds && block.content.trim().lowercase() !in exportedBlockContents)
    }

    val exportedPins = exportedLocalBundle.pinnedMemories.mapTo(HashSet()) { it.trim().lowercase() }
    val newPins = currentLocal.pinnedMemories.filter { pin ->
      pin.trim().lowercase() !in exportedPins
    }

    val exportedFocus = exportedLocalBundle.resolveDailyFocusHistory().toSet()
    val newFocus = currentLocal.dailyFocusHistory.filter { it !in exportedFocus }

    val exportedArcs = exportedLocalBundle.storyArcs.toSet()
    val newArcs = currentLocal.storyArcs.filter { it !in exportedArcs }

    val rosterChanged = currentLocal.characterRoster != exportedLocalBundle.characterRoster

    val exportedRagKeys = exportedLocalBundle.ragDocuments.mapTo(HashSet()) {
      (it.contentHash.ifBlank { it.docId }).trim().lowercase()
    }
    val newRagDocs = currentLocal.ragDocuments.filter { doc ->
      val key = (doc.contentHash.ifBlank { doc.docId }).trim().lowercase()
      key !in exportedRagKeys
    }

    val exportedPhotoKeys = exportedLocalBundle.photoDiaryEntries.mapTo(HashSet()) {
      it.entryId.trim().lowercase()
    }
    val newPhotos = currentLocal.photoDiaryEntries.filter { entry ->
      entry.entryId.trim().lowercase() !in exportedPhotoKeys
    }

    val exportedPackIds = exportedLocalBundle.creatorPacks.mapTo(HashSet()) { it.packId.trim().lowercase() }
    val exportedPackHashes = exportedLocalBundle.creatorPacks.mapNotNullTo(HashSet()) {
      it.contentHash.trim().lowercase().takeIf(String::isNotEmpty)
    }
    val newCreatorPacks = currentLocal.creatorPacks.filter { pack ->
      val id = pack.packId.trim().lowercase()
      val hash = pack.contentHash.trim().lowercase()
      pack.installedAtMs > exportTs ||
        (id !in exportedPackIds && (hash.isEmpty() || hash !in exportedPackHashes))
    }

    val exportedRemById = exportedLocalBundle.reminders.associateBy { it.id }
    val newReminders = currentLocal.reminders.filter { rem ->
      val prev = exportedRemById[rem.id]
      prev == null || rem.updatedAtMs > prev.updatedAtMs || rem != prev
    }

    val exportedNoteById = exportedLocalBundle.quickNotes.associateBy { it.id }
    val newQuickNotes = currentLocal.quickNotes.filter { note ->
      val prev = exportedNoteById[note.id]
      prev == null || note.updatedAtMs > prev.updatedAtMs || note != prev
    }

    val bondChanged = currentLocal.companionBondState != exportedLocalBundle.companionBondState

    val exportedFsrsByKey = exportedLocalBundle.fsrsCards.associateBy { it.cardKey.trim().lowercase() }
    val newFsrsCards = currentLocal.fsrsCards.filter { card ->
      val key = card.cardKey.trim().lowercase()
      val prev = exportedFsrsByKey[key]
      prev == null || card.updatedAtUtcMs > prev.updatedAtUtcMs || card != prev
    }
    val photoWallChanged = currentLocal.photoWallState != exportedLocalBundle.photoWallState
    val wardrobeChanged = currentLocal.wardrobeStudioState != exportedLocalBundle.wardrobeStudioState
    val debateChanged = currentLocal.socraticDebateState != exportedLocalBundle.socraticDebateState
    val scrapbookChanged = currentLocal.scrapbookState != exportedLocalBundle.scrapbookState
    val coachChanged = currentLocal.choreographyCoachState != exportedLocalBundle.choreographyCoachState

    val hasLocalUpdates = newMessages.isNotEmpty() ||
      newBlocks.isNotEmpty() ||
      newPins.isNotEmpty() ||
      newFocus.isNotEmpty() ||
      newArcs.isNotEmpty() ||
      rosterChanged ||
      newRagDocs.isNotEmpty() ||
      newPhotos.isNotEmpty() ||
      newCreatorPacks.isNotEmpty() ||
      newReminders.isNotEmpty() ||
      newQuickNotes.isNotEmpty() ||
      bondChanged ||
      newFsrsCards.isNotEmpty() ||
      photoWallChanged ||
      wardrobeChanged ||
      debateChanged ||
      scrapbookChanged ||
      coachChanged

    val finalBundle = if (hasLocalUpdates) {
      val catchupDelta = CompanionSyncBundle(
        schemaVersion = 2,
        exportedAtMs = merged.exportedAtMs,
        settings = merged.settings,
        pinnedMemories = newPins,
        memoryBlocks = newBlocks,
        chatHistory = newMessages,
        dailyFocusHistory = newFocus,
        storyArcs = newArcs,
        characterRoster = if (rosterChanged) currentLocal.characterRoster else null,
        ragDocuments = newRagDocs,
        photoDiaryEntries = newPhotos,
        creatorPacks = newCreatorPacks,
        reminders = newReminders,
        quickNotes = newQuickNotes,
        companionBondState = if (bondChanged) currentLocal.companionBondState else null,
        fsrsCards = newFsrsCards,
        photoWallState = if (photoWallChanged) currentLocal.photoWallState else null,
        wardrobeStudioState = if (wardrobeChanged) currentLocal.wardrobeStudioState else null,
        socraticDebateState = if (debateChanged) currentLocal.socraticDebateState else null,
        scrapbookState = if (scrapbookChanged) currentLocal.scrapbookState else null,
        choreographyCoachState = if (coachChanged) currentLocal.choreographyCoachState else null
      )
      LanSyncMergeEngine.mergeBundles(merged, catchupDelta).first
    } else {
      merged
    }

    applyMergedSyncBundleLocked(finalBundle)
    finalBundle
  }

  private fun applyMergedSyncBundleLocked(merged: CompanionSyncBundle) {
    // Phase 1: Compute and pre-encrypt ALL target SharedPreferences + SQLite payloads BEFORE mutating any store.
    // Fail-closed: if ANY store fails encryption, IllegalStateException aborts before any write occurs.
    val safeBlocks = merged.memoryBlocks.filter { it.content.isNotBlank() }.take(MAX_MEMORY_BLOCKS)

    val existingScrapbook = scrapbookStoreManager.loadStateLocked()
    val rawMergedScrapbook = merged.scrapbookState?.let {
      LanSyncMergeEngine.mergeScrapbookStates(existingScrapbook, it)
    } ?: existingScrapbook
    val existingWall = photoDiaryStoreManager.loadPhotoWallStateLocked()
    val rawMergedWall = merged.photoWallState?.let {
      LanSyncMergeEngine.mergePhotoWallStates(existingWall, it)
    } ?: existingWall
    val (reconciledScrapbook, reconciledWall) = LanSyncMergeEngine.reconcileScrapbookRedactions(
      mergedScrapbook = rawMergedScrapbook,
      mergedPhotoWall = rawMergedWall,
      memoryBlocks = safeBlocks,
      sourceA = existingScrapbook,
      sourceB = merged.scrapbookState
    )

    val pendingPrefStrings = LinkedHashMap<String, String>(16)

    pendingPrefStrings[SettingsStore.KEY_SETTINGS_ENCRYPTED] =
      settingsStore.encryptSettingsOrThrow(merged.settings)

    merged.characterRoster?.let { roster ->
      pendingPrefStrings[RosterStore.KEY_CHARACTER_ROSTER_ENCRYPTED] =
        rosterStore.encryptRosterStoreOrThrow(roster).second
    }

    val encMemoryBlocks = cryptoManager.encryptOrNull(json.encodeToString(safeBlocks))
      ?: throw IllegalStateException("Fail-closed AES-256-GCM encryption failed for MemoryBlocks")
    pendingPrefStrings[KEY_MEMORY_BLOCKS_ENCRYPTED] = encMemoryBlocks

    pendingPrefStrings[SettingsStore.KEY_DAILY_FOCUS_HISTORY_ENCRYPTED] =
      settingsStore.encryptDailyFocusHistoryOrThrow(merged.resolveDailyFocusHistory())

    if (merged.storyArcs.isNotEmpty()) {
      pendingPrefStrings[SettingsStore.KEY_STORY_ARC_PROGRESS_ENCRYPTED] =
        settingsStore.encryptStoryArcProgressOrThrow(merged.storyArcs)
    }

    merged.companionBondState?.let { bond ->
      pendingPrefStrings[SettingsStore.KEY_COMPANION_BOND_STATE_ENCRYPTED] =
        settingsStore.encryptCompanionBondStateOrThrow(bond)
    }

    val currentRag = ragStoreManager.loadStoreLocked()
    val localHashes = currentRag.documents.mapNotNullTo(HashSet()) {
      it.contentHash.trim().lowercase().takeIf(String::isNotEmpty)
    }
    val localIds = currentRag.documents.mapTo(HashSet()) { it.docId.trim().lowercase() }
    val remoteOnlySummaries = merged.ragDocuments.filter { summary ->
      val hash = summary.contentHash.trim().lowercase()
      val id = summary.docId.trim().lowercase()
      (hash.isEmpty() || hash !in localHashes) && id !in localIds
    }
    val mergedFsrsCards = LanSyncMergeEngine.mergeFsrsCards(currentRag.fsrsCards, merged.fsrsCards)
    val mergedRagStore = currentRag.copy(
      syncedRemoteSummaries = remoteOnlySummaries,
      fsrsCards = mergedFsrsCards
    )
    pendingPrefStrings[RagKnowledgeStoreManager.KEY_RAG_KNOWLEDGE_STORE_ENCRYPTED] =
      ragStoreManager.encryptStoreOrThrow(mergedRagStore).second
    val preparedRagSqliteSync = ragStoreManager.prepareSqliteSyncOrNull(mergedRagStore)

    val currentPhotos = photoDiaryStoreManager.loadStoreLocked()
    val localPhotoIds = currentPhotos.entries.mapTo(HashSet()) { it.entryId.trim().lowercase() }
    val localPhotoHashes = currentPhotos.entries.mapNotNullTo(HashSet()) {
      it.contentHash.trim().lowercase().takeIf(String::isNotEmpty)
    }
    val remoteOnlyPhotos = merged.photoDiaryEntries.filter { summary ->
      val id = summary.entryId.trim().lowercase()
      val hash = summary.contentHash.trim().lowercase()
      id !in localPhotoIds && (hash.isEmpty() || hash !in localPhotoHashes)
    }
    pendingPrefStrings[PhotoDiaryStoreManager.KEY_PHOTO_DIARY_STORE_ENCRYPTED] =
      photoDiaryStoreManager.encryptStoreOrThrow(
        currentPhotos.copy(syncedRemoteSummaries = remoteOnlyPhotos)
      ).second

    if (merged.photoWallState != null || reconciledWall != existingWall) {
      reconciledWall?.let { wall ->
        pendingPrefStrings[PhotoDiaryStoreManager.KEY_PHOTO_WALL_STATE_ENCRYPTED] =
          photoDiaryStoreManager.encryptPhotoWallStateOrThrow(wall).second
      }
    }

    merged.wardrobeStudioState?.let { incomingWardrobe ->
      val existingWardrobe = wardrobeStoreManager.loadStateLocked()
      val mergedWardrobe = LanSyncMergeEngine.mergeWardrobeStudioStates(existingWardrobe, incomingWardrobe)
      pendingPrefStrings[WardrobeStoreManager.KEY_WARDROBE_STUDIO_STATE_ENCRYPTED] =
        wardrobeStoreManager.encryptStateOrThrow(mergedWardrobe).second
    }

    merged.socraticDebateState?.let { incomingDebate ->
      val existingDebate = socraticDebateStoreManager.loadStateLocked()
      val mergedDebate = LanSyncMergeEngine.mergeSocraticDebateStates(existingDebate, incomingDebate)
      pendingPrefStrings[SocraticDebateStoreManager.KEY_SOCRATIC_DEBATE_STATE_ENCRYPTED] =
        socraticDebateStoreManager.encryptStateOrThrow(mergedDebate).second
    }

    val shouldWriteScrapbook = merged.scrapbookState != null || reconciledScrapbook != existingScrapbook
    if (shouldWriteScrapbook) {
      pendingPrefStrings[ScrapbookStoreManager.KEY_SCRAPBOOK_STATE_ENCRYPTED] =
        scrapbookStoreManager.encryptOrThrow(reconciledScrapbook).second
    }

    merged.choreographyCoachState?.let { incomingCoach ->
      val existingCoach = settingsStore.loadChoreographyCoachStateLocked()
      val mergedCoach = LanSyncMergeEngine.mergeChoreographyCoachStates(existingCoach, incomingCoach)
      pendingPrefStrings[SettingsStore.KEY_CHOREOGRAPHY_COACH_STATE_ENCRYPTED] =
        settingsStore.encryptChoreographyCoachStateOrThrow(mergedCoach).second
    }

    val currentPacks = creatorPackStoreManager.loadStoreLocked()
    val localPackIds = currentPacks.packs.mapTo(HashSet()) { it.packId.trim().lowercase() }
    val localPackHashes = currentPacks.packs.mapNotNullTo(HashSet()) {
      it.contentHash.trim().lowercase().takeIf(String::isNotEmpty)
    }
    val remoteOnlyPacks = merged.creatorPacks.filter { summary ->
      val id = summary.packId.trim().lowercase()
      val hash = summary.contentHash.trim().lowercase()
      id !in localPackIds && (hash.isEmpty() || hash !in localPackHashes)
    }
    pendingPrefStrings[CreatorPackStoreManager.KEY_CREATOR_PACKS_STORE_ENCRYPTED] =
      creatorPackStoreManager.encryptStoreOrThrow(
        currentPacks.copy(syncedRemotePacks = remoteOnlyPacks)
      ).second

    var preparedAssistantVault: AssistantVaultStore? = null
    if (merged.reminders.isNotEmpty() || merged.quickNotes.isNotEmpty()) {
      val (sanitizedVault, encVault) = assistantVaultStoreManager.prepareMergeFromSyncLocked(
        merged.reminders,
        merged.quickNotes
      )
      preparedAssistantVault = sanitizedVault
      pendingPrefStrings[AssistantVaultStoreManager.KEY_ASSISTANT_VAULT_ENCRYPTED] = encVault
    }

    // Pre-encrypt ALL SQLite rows (pinned_memories, chat_messages, assistant_reminders, assistant_notes)
    // BEFORE committing SharedPreferences so a crypto error cannot leave partial state.
    val db = openWritableDbOrNull("sqliteAccess")
    val testCommitHook = sqliteSyncCommitOverrideForTest
    val testCrossDbDriver = crossDbSyncTestDriver
    val willCommitSqlite = db != null || testCommitHook != null || testCrossDbDriver != null
    val pinnedFacts = safeBlocks.filter { it.isPinned }.map { it.content.trim() }.distinct().take(MAX_PINNED_MEMORIES)
    val encryptedPinnedFacts = if (willCommitSqlite) {
      pinnedFacts.map { fact ->
        cryptoManager.encryptOrNull(fact)
          ?: throw IllegalStateException("Fail-closed AES-256-GCM encryption failed for pinned_memories")
      }
    } else {
      emptyList()
    }
    val encodedChatRows = if (willCommitSqlite) {
      val safeChat = merged.chatHistory
        .filter { it.text.isNotBlank() }
        .sortedBy { it.timestampMs }
        .takeLast(MAX_CHAT_HISTORY)
        .map { DataRepository.sanitizeImportedChatMessage(it) }
      safeChat.map { msg ->
        buildMessageContentValues(msg)
          ?: throw IllegalStateException("Fail-closed AES-256-GCM encryption failed for chat_messages")
      }
    } else {
      emptyList()
    }
    val (encodedRemRows, encodedNoteRows) = if (willCommitSqlite && preparedAssistantVault != null) {
      prepareAssistantVaultSqliteRowsOrThrow(preparedAssistantVault)
    } else {
      emptyList<ContentValues>() to emptyList<ContentValues>()
    }

    // Snapshot prior values of every SharedPreferences key touched in Phase 2 so Phase 3 SQLite failure rolls back cleanly.
    val prevPrefStrings = LinkedHashMap<String, String?>(pendingPrefStrings.size)
    for (key in pendingPrefStrings.keys) {
      prevPrefStrings[key] = prefs.getString(key, null)
    }
    val prevLegacyJson = prefs.getString(SettingsStore.KEY_SETTINGS_LEGACY_JSON, null)
    val prevDefaultSeeded: Boolean? = if (prefs.contains(KEY_DEFAULT_MEMORIES_SEEDED)) {
      prefs.getBoolean(KEY_DEFAULT_MEMORIES_SEEDED, false)
    } else {
      null
    }

    // Phase 2: Atomic single-commit SharedPreferences batch write (with checked commit() return value).
    val editor = prefs.edit()
    for ((key, encValue) in pendingPrefStrings) {
      editor.putString(key, encValue)
    }
    editor.remove(SettingsStore.KEY_SETTINGS_LEGACY_JSON)
    if (willCommitSqlite) {
      editor.putBoolean(KEY_DEFAULT_MEMORIES_SEEDED, true)
    }
    if (!editor.commit()) {
      throw java.io.IOException("Failed to atomically commit SharedPreferences batch during sync apply")
    }

    // Phase 3: Coordinated atomic SQLite commit across companion_memory.db + rag_study_vault.db;
    // rollback SharedPreferences (and primary/secondary DBs) on any failure.
    try {
      if (testCrossDbDriver != null) {
        executeCoordinatedCrossDbCommit(
          snapshotSecondary = { testCrossDbDriver.snapshotSecondary() },
          beginPrimary = { testCrossDbDriver.beginPrimary() },
          writePrimary = {
            testCrossDbDriver.writePrimary(encryptedPinnedFacts, encodedChatRows, encodedRemRows, encodedNoteRows)
          },
          commitSecondary = { testCrossDbDriver.commitSecondary() },
          markPrimarySuccessful = { testCrossDbDriver.markPrimarySuccessful() },
          endPrimary = { testCrossDbDriver.endPrimary() },
          restoreSecondary = { snap -> testCrossDbDriver.restoreSecondary(snap) }
        )
      } else if (testCommitHook != null) {
        testCommitHook(encryptedPinnedFacts, encodedChatRows, encodedRemRows, encodedNoteRows)
      } else if (db != null) {
        val now = System.currentTimeMillis()
        executeCoordinatedCrossDbCommit(
          snapshotSecondary = {
            if (preparedRagSqliteSync != null) ragStoreManager.snapshotSqliteSyncOrNull() else null
          },
          beginPrimary = { db.beginTransaction() },
          writePrimary = {
            db.delete("pinned_memories", null, null)
            for (encFact in encryptedPinnedFacts) {
              val cv = ContentValues().apply {
                put("fact", encFact)
                put("created_at", now)
              }
              db.insertWithOnConflict("pinned_memories", null, cv, SQLiteDatabase.CONFLICT_IGNORE)
            }
            // Non-destructive upsert preserves multi-year encrypted chat history older than the LAN sync window.
            for (cv in encodedChatRows) {
              db.insertWithOnConflict("chat_messages", null, cv, SQLiteDatabase.CONFLICT_REPLACE)
            }
            if (preparedAssistantVault != null) {
              db.delete("assistant_reminders", null, null)
              for (cv in encodedRemRows) {
                db.insertWithOnConflict("assistant_reminders", null, cv, SQLiteDatabase.CONFLICT_REPLACE)
              }
              db.delete("assistant_notes", null, null)
              for (cv in encodedNoteRows) {
                db.insertWithOnConflict("assistant_notes", null, cv, SQLiteDatabase.CONFLICT_REPLACE)
              }
            }
          },
          commitSecondary = {
            // C-3 / BP-08: Commit rag_study_vault.db BEFORE marking companion_memory.db successful so a
            // second-DB failure natively rolls back companion_memory.db (zero split-brain).
            ragStoreManager.commitSqliteSyncIfPrepared(preparedRagSqliteSync)
          },
          markPrimarySuccessful = { db.setTransactionSuccessful() },
          endPrimary = { db.endTransaction() },
          restoreSecondary = { snap -> ragStoreManager.restoreSqliteSyncSnapshot(snap) }
        )
      }
    } catch (t: Throwable) {
      val rollbackEditor = prefs.edit()
      for ((key, prevVal) in prevPrefStrings) {
        if (prevVal == null) {
          rollbackEditor.remove(key)
        } else {
          rollbackEditor.putString(key, prevVal)
        }
      }
      if (prevLegacyJson == null) {
        rollbackEditor.remove(SettingsStore.KEY_SETTINGS_LEGACY_JSON)
      } else {
        rollbackEditor.putString(SettingsStore.KEY_SETTINGS_LEGACY_JSON, prevLegacyJson)
      }
      if (prevDefaultSeeded == null) {
        rollbackEditor.remove(KEY_DEFAULT_MEMORIES_SEEDED)
      } else {
        rollbackEditor.putBoolean(KEY_DEFAULT_MEMORIES_SEEDED, prevDefaultSeeded)
      }
      runCatching { rollbackEditor.commit() }
      throw t
    }
  }

  private class CompanionDatabaseHelper(context: Context) :
    SQLiteOpenHelper(context, DATABASE_NAME, null, DATABASE_VERSION) {

    private val closeCount = AtomicInteger(0)

    internal fun closeCountForTest(): Int = closeCount.get()

    override fun close() {
      closeCount.incrementAndGet()
      runCatching { super.close() }
    }

    override fun onConfigure(db: SQLiteDatabase) {
      super.onConfigure(db)
      runCatching {
        RagVaultDatabaseHelper.configureWalPragmas(
          enableWal = { db.enableWriteAheadLogging() },
          execSql = { sql -> db.execSQL(sql) },
          queryAndStep = { sql -> db.rawQuery(sql, null).use { it.moveToFirst() } }
        )
      }.onFailure { err ->
        val msg = err.message.orEmpty()
        if (!msg.contains("not mocked", ignoreCase = true)) {
          safeRepoLogW(TAG, "SQLite WAL configuration warning", err)
        }
      }
    }

    override fun onCreate(db: SQLiteDatabase) {
      db.execSQL(
        """
        CREATE TABLE IF NOT EXISTS chat_messages (
          id TEXT PRIMARY KEY,
          role TEXT NOT NULL,
          text TEXT NOT NULL,
          emotion TEXT NOT NULL,
          gesture TEXT NOT NULL,
          timestamp_ms INTEGER NOT NULL,
          tokens_per_sec REAL
        )
        """.trimIndent()
      )
      db.execSQL(
        """
        CREATE TABLE IF NOT EXISTS pinned_memories (
          id INTEGER PRIMARY KEY AUTOINCREMENT,
          fact TEXT UNIQUE NOT NULL,
          created_at INTEGER NOT NULL
        )
        """.trimIndent()
      )
      db.execSQL("CREATE INDEX IF NOT EXISTS idx_chat_messages_timestamp ON chat_messages(timestamp_ms DESC);")
      createAssistantVaultTables(db)
    }

    override fun onUpgrade(db: SQLiteDatabase, oldVersion: Int, newVersion: Int) {
      if (oldVersion < 2) {
        db.execSQL("CREATE INDEX IF NOT EXISTS idx_chat_messages_timestamp ON chat_messages(timestamp_ms DESC);")
      }
      if (oldVersion < 3) {
        createAssistantVaultTables(db)
      }
    }

    private fun createAssistantVaultTables(db: SQLiteDatabase) {
      db.execSQL(
        """
        CREATE TABLE IF NOT EXISTS assistant_reminders (
          id TEXT PRIMARY KEY,
          payload TEXT NOT NULL,
          due_at_ms INTEGER NOT NULL,
          updated_at_ms INTEGER NOT NULL,
          deleted INTEGER NOT NULL DEFAULT 0
        )
        """.trimIndent()
      )
      db.execSQL("CREATE INDEX IF NOT EXISTS idx_assistant_reminders_due ON assistant_reminders(deleted, due_at_ms ASC);")
      db.execSQL(
        """
        CREATE TABLE IF NOT EXISTS assistant_notes (
          id TEXT PRIMARY KEY,
          payload TEXT NOT NULL,
          updated_at_ms INTEGER NOT NULL,
          deleted INTEGER NOT NULL DEFAULT 0
        )
        """.trimIndent()
      )
      db.execSQL("CREATE INDEX IF NOT EXISTS idx_assistant_notes_updated ON assistant_notes(deleted, updated_at_ms DESC);")
    }

    override fun onDowngrade(db: SQLiteDatabase, oldVersion: Int, newVersion: Int) {
      // Safe, non-destructive downgrade. Never drop tables.
    }
  }
}

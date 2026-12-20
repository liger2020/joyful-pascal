package com.joyfulpascal.companion.data

import android.content.ContentValues
import android.content.Context
import android.content.SharedPreferences
import android.database.sqlite.SQLiteDatabase
import android.database.sqlite.SQLiteOpenHelper
import androidx.core.content.edit
import androidx.core.database.sqlite.transaction
import com.joyfulpascal.companion.sync.LanSyncMergeEngine
import java.util.UUID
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
  private val creatorPackStoreManager: CreatorPackStoreManager,
  private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO
) {

  companion object {
    private const val TAG = "ChatAndMemoryStore"
    private const val DATABASE_NAME = "companion_memory.db"
    private const val DATABASE_VERSION = 2
    private const val KEY_DEFAULT_MEMORIES_SEEDED = "default_memories_seeded"
    private const val KEY_MEMORY_BLOCKS_ENCRYPTED = "memory_blocks_encrypted"
    private const val MAX_MEMORY_BLOCKS = 80
    private const val MAX_PINNED_MEMORIES = 50
    private const val MAX_CHAT_HISTORY = 200
    private const val INITIAL_WELCOME_MESSAGE_ID = "initial_welcome_msg"
    private const val CORRUPTED_MESSAGE_PLACEHOLDER = "[Encrypted message could not be restored]"
  }

  private val dbHelper = CompanionDatabaseHelper(context)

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

  suspend fun loadChatHistory(limit: Int = 60): List<ChatMessage> = withContext(ioDispatcher) {
    synchronized(repoLock) {
      loadChatHistoryLocked(limit)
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

  private fun loadMemoryBlocksLocked(): List<MemoryBlock> {
    val encrypted = prefs.getString(KEY_MEMORY_BLOCKS_ENCRYPTED, null)
    if (encrypted != null) {
      val decoded = runCatching {
        val rawJson = cryptoManager.decrypt(encrypted)
        json.decodeFromString<List<MemoryBlock>>(rawJson)
      }.onFailure { err ->
        safeRepoLogW(TAG, "Failed decoding encrypted memory blocks; falling back to migration", err)
      }.getOrNull()
      if (decoded != null) {
        return decoded.take(MAX_MEMORY_BLOCKS)
      }
    }

    val db = openWritableDbOrNull("sqliteAccess")
    val legacyPinned = if (db != null) readAndMigratePinnedMemoriesLocked(db) else emptyList()
    val now = System.currentTimeMillis()
    val migrated = legacyPinned.take(MAX_MEMORY_BLOCKS).map { text ->
      MemoryBlock(
        id = UUID.randomUUID().toString(),
        category = DataRepository.inferMemoryCategory(text),
        content = text,
        confidence = 1.0f,
        createdAtMs = now,
        updatedAtMs = now,
        sourceSessionId = "migrated",
        isPinned = true
      )
    }
    if (migrated.isNotEmpty() || encrypted == null) {
      saveMemoryBlocksPrefsLocked(migrated)
    }
    return migrated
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
    val current = loadMemoryBlocksLocked().toMutableList()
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
          id = UUID.randomUUID().toString(),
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
      creatorPacks = exportedPacks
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

    val hasLocalUpdates = newMessages.isNotEmpty() ||
      newBlocks.isNotEmpty() ||
      newPins.isNotEmpty() ||
      newFocus.isNotEmpty() ||
      newArcs.isNotEmpty() ||
      rosterChanged ||
      newRagDocs.isNotEmpty() ||
      newPhotos.isNotEmpty() ||
      newCreatorPacks.isNotEmpty()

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
        creatorPacks = newCreatorPacks
      )
      LanSyncMergeEngine.mergeBundles(merged, catchupDelta).first
    } else {
      merged
    }

    applyMergedSyncBundleLocked(finalBundle)
    finalBundle
  }

  private fun applyMergedSyncBundleLocked(merged: CompanionSyncBundle) {
    settingsStore.saveSettingsLocked(merged.settings)
    merged.characterRoster?.let { rosterStore.saveRosterStoreLocked(it) }

    val safeBlocks = merged.memoryBlocks.filter { it.content.isNotBlank() }.take(MAX_MEMORY_BLOCKS)
    saveMemoryBlocksPrefsLocked(safeBlocks)
    syncPinnedMemoriesTableFromBlocksLocked(safeBlocks)

    settingsStore.saveDailyFocusHistoryLocked(merged.resolveDailyFocusHistory())
    if (merged.storyArcs.isNotEmpty()) {
      settingsStore.saveStoryArcProgressLocked(merged.storyArcs)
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
    ragStoreManager.saveStoreLocked(currentRag.copy(syncedRemoteSummaries = remoteOnlySummaries))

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
    photoDiaryStoreManager.saveStoreLocked(currentPhotos.copy(syncedRemoteSummaries = remoteOnlyPhotos))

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
    creatorPackStoreManager.saveStoreLocked(currentPacks.copy(syncedRemotePacks = remoteOnlyPacks))

    val db = openWritableDbOrNull("sqliteAccess")
    if (db != null) {
      val safeChat = merged.chatHistory
        .filter { it.text.isNotBlank() }
        .sortedBy { it.timestampMs }
        .takeLast(MAX_CHAT_HISTORY)
        .map { DataRepository.sanitizeImportedChatMessage(it) }
      val encodedRows = safeChat.mapNotNull { msg -> buildMessageContentValues(msg) }
      if (encodedRows.size == safeChat.size) {
        db.transaction {
          delete("chat_messages", null, null)
          for (cv in encodedRows) {
            insertWithOnConflict("chat_messages", null, cv, SQLiteDatabase.CONFLICT_REPLACE)
          }
        }
      } else {
        safeRepoLogW(TAG, "Refusing to persist merged chat history: encryption unavailable")
      }
    }
  }

  private class CompanionDatabaseHelper(context: Context) :
    SQLiteOpenHelper(context, DATABASE_NAME, null, DATABASE_VERSION) {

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
    }

    override fun onUpgrade(db: SQLiteDatabase, oldVersion: Int, newVersion: Int) {
      if (oldVersion < 2) {
        db.execSQL("CREATE INDEX IF NOT EXISTS idx_chat_messages_timestamp ON chat_messages(timestamp_ms DESC);")
      }
    }

    override fun onDowngrade(db: SQLiteDatabase, oldVersion: Int, newVersion: Int) {
      // Safe, non-destructive downgrade. Never drop tables.
    }
  }
}

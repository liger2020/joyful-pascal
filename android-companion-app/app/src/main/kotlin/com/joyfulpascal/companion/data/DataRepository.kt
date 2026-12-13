package com.joyfulpascal.companion.data

import android.content.ContentValues
import android.content.Context
import android.database.sqlite.SQLiteDatabase
import android.database.sqlite.SQLiteOpenHelper
import android.net.Uri
import android.provider.OpenableColumns
import android.util.Log
import androidx.core.content.edit
import androidx.core.database.sqlite.transaction
import java.io.File
import java.io.InputStream
import java.io.OutputStream
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.util.UUID
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json

/**
 * Data repository for Miyuki Companion app.
 *
 * Provides hardened SQLite storage with index optimizations and non-destructive migrations,
 * AES-256-GCM authenticated encryption for sensitive chat transcripts, pinned memories,
 * and encrypted settings, alongside validated and atomic 3D custom model imports.
 */
class DataRepository(
  private val context: Context,
  private val cryptoManager: CryptoManager = CryptoManager(context)
) {

  companion object {
    private const val TAG = "DataRepository"
    private const val DATABASE_NAME = "companion_memory.db"
    private const val DATABASE_VERSION = 2
    private const val GLTF_MAGIC_LE = 0x46546C67 // "glTF" in ASCII, little-endian uint32
    internal const val MAX_MODEL_BYTES = 100L * 1024L * 1024L // 100MB maximum
    private const val MAX_MODEL_SIZE_BYTES = MAX_MODEL_BYTES
    private const val PREFS_NAME = "miyuki_companion_prefs"
    private const val KEY_SETTINGS_ENCRYPTED = "companion_settings_encrypted"
    private const val KEY_SETTINGS_LEGACY_JSON = "companion_settings_json"
    private const val KEY_DEFAULT_MEMORIES_SEEDED = "default_memories_seeded"
    private const val KEY_MEMORY_BLOCKS_ENCRYPTED = "memory_blocks_encrypted"
    private const val KEY_DAILY_FOCUS_HISTORY_ENCRYPTED = "daily_focus_history_encrypted"
    private const val KEY_STORY_ARC_PROGRESS_ENCRYPTED = "story_arc_progress_encrypted"
    private const val KEY_SOUNDSCAPE_SETTINGS_ENCRYPTED = "soundscape_settings_encrypted"
    private const val KEY_IMPORTED_VRMA_DANCES_ENCRYPTED = "imported_vrma_dances_encrypted"
    private const val MAX_MEMORY_BLOCKS = 80
    private const val MAX_PINNED_MEMORIES = 50
    private const val MAX_CHAT_HISTORY = 200
    private const val MAX_DAILY_FOCUS_DAYS = 28
    private const val INITIAL_WELCOME_MESSAGE_ID = "initial_welcome_msg"
    private const val CORRUPTED_MESSAGE_PLACEHOLDER = "[Encrypted message could not be restored]"
    internal const val DEFAULT_BUNDLED_MODEL = "shiba_miyuki.vrm"
    internal const val MOBILE_V2_BUNDLED_MODEL = "shiba_miyuki_v2_mobile.vrm"

    internal fun normalizeWeatherPreset(raw: String): String {
      val norm = raw.trim().replace(" ", "").replace("-", "").replace("_", "").lowercase()
      return when {
        norm.contains("rain") -> "LightRain"
        norm.contains("snow") -> "Snowflakes"
        norm.contains("cherry") || norm.contains("sakura") || norm.contains("blossom") -> "CherryBlossoms"
        norm.contains("star") || norm.contains("meteor") -> "ShootingStars"
        norm.contains("firework") -> "Fireworks"
        else -> "Clear"
      }
    }

    internal fun normalizeWorkPeriod(raw: String): String {
      return when (raw.trim().replace(" ", "").replace("-", "").replace("_", "").lowercase()) {
        "morning" -> "Morning"
        "noon", "day", "daylight" -> "Noon"
        "sunset", "evening", "dusk" -> "Sunset"
        "night", "midnight" -> "Night"
        else -> "Auto"
      }
    }

    internal fun normalizeBackdropPreset(raw: String): String {
      val n = raw.trim().replace("_", " ").replace("-", " ").lowercase()
      return when {
        n.contains("loft") -> "Modern Loft"
        n.contains("cafe") || n.contains("bistro") -> "Cafe Window"
        n.contains("stage") || n.contains("minimal") || n.contains("webgl") -> "Studio Stage"
        n.contains("anime") || n.contains("2.5d") || n == "room" -> "Anime Room"
        else -> "Cozy Study Desk"
      }
    }

    internal fun sanitizeRoomRealismBlend(value: Float): Float {
      return if (value.isFinite()) value.coerceIn(0.0f, 1.0f) else 0.0f
    }

    internal fun sanitizeImportedChatMessage(msg: ChatMessage): ChatMessage {
      val safeTps = msg.tokensPerSec?.takeIf { it.isFinite() && it > 0f }
      return msg.copy(
        isStreaming = false,
        tokensPerSec = safeTps
      )
    }

    internal fun inferMemoryCategory(text: String): MemoryCategory {
      val lower = text.trim().lowercase()
      return when {
        lower.contains("my name") || lower.contains("call me") || lower.contains("i am a ") ||
          lower.contains("i'm a ") || lower.contains("live in") || lower.contains("timezone") ||
          lower.contains("pixel") || lower.contains("miyuki") -> MemoryCategory.Identity
        lower.contains("finished") || lower.contains("shipped") || lower.contains("completed") ||
          lower.contains("graduated") || lower.contains("milestone") || lower.contains("achieved") ||
          lower.contains("unlocked") -> MemoryCategory.Milestones
        lower.contains("working on") || lower.contains("project") || lower.contains("building") ||
          lower.contains("repo") || lower.contains("studying") || lower.contains("developing") ||
          lower.contains("research") -> MemoryCategory.Projects
        else -> MemoryCategory.Preferences
      }
    }

    internal fun resolveModelLoadTarget(
      activeModelSource: String,
      customModelsDir: File?
    ): Pair<String, String>? {
      if (activeModelSource.isBlank() || activeModelSource == DEFAULT_BUNDLED_MODEL) {
        return null
      }
      if (activeModelSource == MOBILE_V2_BUNDLED_MODEL) {
        return Pair(
          "https://appassets.androidplatform.net/assets/models/$MOBILE_V2_BUNDLED_MODEL",
          MOBILE_V2_BUNDLED_MODEL
        )
      }
      if (customModelsDir == null) {
        return null
      }
      val preferredExt = if (activeModelSource.lowercase().endsWith(".glb")) "glb" else "vrm"
      val file = File(customModelsDir, "user_loaded_model.$preferredExt")
      return if (file.exists()) {
        Pair(
          "https://appassets.androidplatform.net/custom-models/user_loaded_model.$preferredExt?t=${file.lastModified()}",
          activeModelSource
        )
      } else {
        null
      }
    }

    /**
     * Validates a glTF/VRM binary stream against the 4-byte little-endian "glTF" magic header
     * and the 100MB maximum size limit.
     */
    internal fun validateModelStream(inputStream: InputStream): Pair<Boolean, Long> =
      copyAndValidateModelStream(inputStream, outputStream = null)

    internal fun copyAndValidateModelStream(
      inputStream: InputStream,
      outputStream: OutputStream?
    ): Pair<Boolean, Long> {
      val magicBuffer = ByteArray(4)
      var magicBytesRead = 0
      while (magicBytesRead < 4) {
        val count = inputStream.read(magicBuffer, magicBytesRead, 4 - magicBytesRead)
        if (count == -1) break
        magicBytesRead += count
      }

      if (magicBytesRead < 4) {
        return Pair(false, magicBytesRead.toLong())
      }

      val magic = ByteBuffer.wrap(magicBuffer).order(ByteOrder.LITTLE_ENDIAN).int
      if (magic != GLTF_MAGIC_LE) {
        return Pair(false, 4L)
      }

      outputStream?.write(magicBuffer, 0, 4)
      var totalBytes = 4L
      val buffer = ByteArray(8192)
      while (true) {
        val read = inputStream.read(buffer)
        if (read == -1) break
        totalBytes += read
        if (totalBytes > MAX_MODEL_BYTES) {
          return Pair(false, totalBytes)
        }
        outputStream?.write(buffer, 0, read)
      }
      outputStream?.flush()
      return Pair(true, totalBytes)
    }
  }

  private val json = Json {
    ignoreUnknownKeys = true
    encodeDefaults = true
  }

  private val prefs = context.getSharedPreferences(PREFS_NAME, Context.MODE_PRIVATE)
  private val dbHelper = CompanionDatabaseHelper(context)
  private val repoLock = Any()

  /**
   * Loads companion settings with backward compatibility for unencrypted legacy JSON.
   * If legacy unencrypted settings are encountered, they are automatically migrated
   * to encrypted storage.
   */
  fun loadSettings(): CompanionSettings = synchronized(repoLock) {
    // 1. Try reading AES-256-GCM encrypted settings
    val encrypted = prefs.getString(KEY_SETTINGS_ENCRYPTED, null)
    if (encrypted != null) {
      return@synchronized try {
        val decrypted = cryptoManager.decrypt(encrypted)
        val decoded = json.decodeFromString<CompanionSettings>(decrypted)
        decoded.copy(
          workPeriod = normalizeWorkPeriod(decoded.workPeriod),
          weatherPreset = normalizeWeatherPreset(decoded.weatherPreset),
          backdropPreset = normalizeBackdropPreset(decoded.backdropPreset),
          roomRealismBlend = sanitizeRoomRealismBlend(decoded.roomRealismBlend)
        )
      } catch (e: Exception) {
        safeLogW(TAG, "Failed to decode encrypted companion settings, falling back to defaults", e)
        CompanionSettings()
      }
    }

    // 2. Backward compatibility: read legacy unencrypted settings and migrate
    val legacyRaw = prefs.getString(KEY_SETTINGS_LEGACY_JSON, null)
    if (legacyRaw != null) {
      return@synchronized try {
        val jsonStr = if (cryptoManager.isEncrypted(legacyRaw)) {
          cryptoManager.decrypt(legacyRaw)
        } else {
          legacyRaw
        }
        val settings = json.decodeFromString<CompanionSettings>(jsonStr)
        val normalized = settings.copy(
          workPeriod = normalizeWorkPeriod(settings.workPeriod),
          weatherPreset = normalizeWeatherPreset(settings.weatherPreset),
          backdropPreset = normalizeBackdropPreset(settings.backdropPreset),
          roomRealismBlend = sanitizeRoomRealismBlend(settings.roomRealismBlend)
        )
        // Automatically migrate to encrypted storage
        saveSettingsLocked(normalized)
        normalized
      } catch (e: Exception) {
        safeLogW(TAG, "Failed to decode legacy companion settings", e)
        CompanionSettings()
      }
    }

    CompanionSettings()
  }

  /**
   * Saves companion settings encrypted with AES-256-GCM authenticated encryption.
   * Cleans up legacy plaintext preferences.
   */
  fun saveSettings(settings: CompanionSettings) = synchronized(repoLock) {
    saveSettingsLocked(settings)
  }

  private fun saveSettingsLocked(settings: CompanionSettings) {
    val normalized = settings.copy(
      workPeriod = normalizeWorkPeriod(settings.workPeriod),
      weatherPreset = normalizeWeatherPreset(settings.weatherPreset),
      backdropPreset = normalizeBackdropPreset(settings.backdropPreset),
      roomRealismBlend = sanitizeRoomRealismBlend(settings.roomRealismBlend)
    )
    val jsonString = json.encodeToString(normalized)
    val encrypted = cryptoManager.encrypt(jsonString)
    prefs.edit {
      putString(KEY_SETTINGS_ENCRYPTED, encrypted)
      remove(KEY_SETTINGS_LEGACY_JSON)
    }
  }

  private fun buildMessageContentValues(msg: ChatMessage): ContentValues {
    val safeMsg = sanitizeImportedChatMessage(msg)
    val encryptedText = cryptoManager.encrypt(safeMsg.text)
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

  /**
   * Loads conversation history ordered chronologically.
   * Chat text is decrypted from AES-256-GCM authenticated storage.
   */
  suspend fun loadChatHistory(limit: Int = 60): List<ChatMessage> = withContext(Dispatchers.IO) {
    synchronized(repoLock) {
      loadChatHistoryLocked(limit)
    }
  }

  private fun loadChatHistoryLocked(limit: Int = 60): List<ChatMessage> {
    val db = runCatching { dbHelper.writableDatabase }.getOrNull() ?: return emptyList()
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
          val encrypted = cryptoManager.encrypt(rawText)
          if (cryptoManager.isEncrypted(encrypted)) {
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
        val role = runCatching { MessageRole.valueOf(roleStr) }.getOrDefault(MessageRole.ASSISTANT)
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
          val cv = ContentValues().apply {
            put("text", encryptedText)
          }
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
      db.insertWithOnConflict("chat_messages", null, buildMessageContentValues(welcome), SQLiteDatabase.CONFLICT_IGNORE)
      listOf(welcome)
    } else {
      list.reversed()
    }
  }

  /**
   * Inserts or updates a chat message with AES-256-GCM encrypted message body.
   */
  suspend fun insertOrUpdateMessage(msg: ChatMessage) = withContext(Dispatchers.IO) {
    synchronized(repoLock) {
      val db = runCatching { dbHelper.writableDatabase }.getOrNull() ?: return@synchronized
      db.insertWithOnConflict("chat_messages", null, buildMessageContentValues(msg), SQLiteDatabase.CONFLICT_REPLACE)
    }
  }

  /**
   * Atomically clears chat history and writes a fresh greeting within a single database transaction.
   */
  suspend fun clearChatHistory(): List<ChatMessage> = withContext(Dispatchers.IO) {
    synchronized(repoLock) {
      val fresh = ChatMessage(
        id = UUID.randomUUID().toString(),
        role = MessageRole.ASSISTANT,
        text = "Our conversation log has been cleared. How may I assist you today?",
        emotion = "relaxed",
        gesture = "Bow",
        timestampMs = System.currentTimeMillis()
      )
      val db = runCatching { dbHelper.writableDatabase }.getOrNull()
      if (db != null) {
        val cv = buildMessageContentValues(fresh)
        db.transaction {
          delete("chat_messages", null, null)
          insertWithOnConflict("chat_messages", null, cv, SQLiteDatabase.CONFLICT_REPLACE)
        }
      }
      listOf(fresh)
    }
  }

  private fun readAndMigratePinnedMemoriesLocked(db: SQLiteDatabase): MutableList<String> {
    val facts = mutableListOf<String>()
    val legacyMigrations = mutableListOf<Pair<Long, String>>()
    db.query(
      "pinned_memories",
      arrayOf("id", "fact"),
      null,
      null,
      null,
      null,
      "id ASC"
    ).use { cursor ->
      while (cursor.moveToNext()) {
        val id = cursor.getLong(0)
        val raw = cursor.getString(1)
        if (!cryptoManager.isEncrypted(raw)) {
          val encrypted = cryptoManager.encrypt(raw)
          if (cryptoManager.isEncrypted(encrypted)) {
            legacyMigrations.add(id to encrypted)
          }
          facts.add(raw)
        } else {
          val decrypted = cryptoManager.decrypt(raw)
          if (!cryptoManager.isEncrypted(decrypted)) {
            facts.add(decrypted)
          } else {
            safeLogW(TAG, "Skipping corrupted pinned memory row id=$id")
          }
        }
      }
    }

    if (legacyMigrations.isNotEmpty()) {
      db.transaction {
        for ((id, encryptedFact) in legacyMigrations) {
          val cv = ContentValues().apply {
            put("fact", encryptedFact)
          }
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
      db.transaction {
        for (defaultFact in defaults) {
          val cv = ContentValues().apply {
            put("fact", cryptoManager.encrypt(defaultFact))
            put("created_at", now)
          }
          insertWithOnConflict("pinned_memories", null, cv, SQLiteDatabase.CONFLICT_IGNORE)
        }
      }
      prefs.edit { putBoolean(KEY_DEFAULT_MEMORIES_SEEDED, true) }
      facts.addAll(defaults)
    }

    return facts
  }

  /**
   * Loads pinned memory facts, decrypting each entry from AES-256-GCM storage.
   */
  suspend fun loadPinnedMemories(): List<String> = withContext(Dispatchers.IO) {
    synchronized(repoLock) {
      val db = runCatching { dbHelper.writableDatabase }.getOrNull()
      if (db != null) {
        readAndMigratePinnedMemoriesLocked(db)
      } else {
        loadMemoryBlocksLocked().filter { it.isPinned }.map { it.content }
      }
    }
  }

  /**
   * Adds a pinned memory fact encrypted with AES-256-GCM.
   */
  suspend fun addPinnedMemory(fact: String): List<String> = withContext(Dispatchers.IO) {
    synchronized(repoLock) {
      val trimmed = fact.trim()
      val db = runCatching { dbHelper.writableDatabase }.getOrNull()
      val updatedPinned = if (db != null) {
        val existing = readAndMigratePinnedMemoriesLocked(db)
        if (trimmed.isNotEmpty() && !existing.contains(trimmed)) {
          val cv = ContentValues().apply {
            put("fact", cryptoManager.encrypt(trimmed))
            put("created_at", System.currentTimeMillis())
          }
          db.insertWithOnConflict("pinned_memories", null, cv, SQLiteDatabase.CONFLICT_IGNORE)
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

  /**
   * Removes a pinned memory fact, matching both encrypted and legacy plaintext entries,
   * safely executed within a database transaction.
   */
  suspend fun removePinnedMemory(fact: String): List<String> = withContext(Dispatchers.IO) {
    synchronized(repoLock) {
      val db = runCatching { dbHelper.writableDatabase }.getOrNull()
      val remaining = if (db != null) {
        val idsToDelete = mutableListOf<Long>()
        db.query(
          "pinned_memories",
          arrayOf("id", "fact"),
          null,
          null,
          null,
          null,
          null
        ).use { cursor ->
          while (cursor.moveToNext()) {
            val id = cursor.getLong(0)
            val rawFact = cursor.getString(1)
            val decrypted = cryptoManager.decrypt(rawFact)
            if (decrypted == fact || rawFact == fact) {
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
        loadMemoryBlocksLocked().filter { it.isPinned && it.content != fact }.map { it.content }
      }
      syncPinnedFactIntoMemoryBlocksLocked(fact.trim(), isPinned = false)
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
      }.getOrNull()
      if (decoded != null) {
        return decoded.take(MAX_MEMORY_BLOCKS)
      }
    }

    val db = runCatching { dbHelper.writableDatabase }.getOrNull()
    val legacyPinned = if (db != null) readAndMigratePinnedMemoriesLocked(db) else emptyList()
    val now = System.currentTimeMillis()
    val migrated = legacyPinned.take(MAX_MEMORY_BLOCKS).map { text ->
      MemoryBlock(
        id = UUID.randomUUID().toString(),
        category = inferMemoryCategory(text),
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
    val encrypted = cryptoManager.encrypt(jsonString)
    prefs.edit { putString(KEY_MEMORY_BLOCKS_ENCRYPTED, encrypted) }
  }

  private fun syncPinnedFactIntoMemoryBlocksLocked(fact: String, isPinned: Boolean) {
    if (fact.isBlank()) return
    val current = loadMemoryBlocksLocked().toMutableList()
    val now = System.currentTimeMillis()
    val idx = current.indexOfFirst { it.content.equals(fact, ignoreCase = true) }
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
          category = inferMemoryCategory(fact),
          content = fact,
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
    val db = runCatching { dbHelper.writableDatabase }.getOrNull() ?: return
    val pinned = blocks.filter { it.isPinned }.map { it.content.trim() }.distinct().take(MAX_PINNED_MEMORIES)
    val now = System.currentTimeMillis()
    db.transaction {
      delete("pinned_memories", null, null)
      for (fact in pinned) {
        val cv = ContentValues().apply {
          put("fact", cryptoManager.encrypt(fact))
          put("created_at", now)
        }
        insertWithOnConflict("pinned_memories", null, cv, SQLiteDatabase.CONFLICT_IGNORE)
      }
    }
    prefs.edit { putBoolean(KEY_DEFAULT_MEMORIES_SEEDED, true) }
  }

  fun loadDailyFocusHistory(): List<DailyFocusBucket> = synchronized(repoLock) {
    val encrypted = prefs.getString(KEY_DAILY_FOCUS_HISTORY_ENCRYPTED, null) ?: return@synchronized emptyList()
    runCatching {
      val raw = cryptoManager.decrypt(encrypted)
      json.decodeFromString<List<DailyFocusBucket>>(raw)
        .sortedBy { it.dateIso }
        .takeLast(MAX_DAILY_FOCUS_DAYS)
    }.getOrDefault(emptyList())
  }

  fun saveDailyFocusHistory(history: List<DailyFocusBucket>) = synchronized(repoLock) {
    val safe = history
      .filter { it.dateIso.isNotBlank() }
      .associateBy { it.dateIso }
      .values
      .sortedBy { it.dateIso }
      .takeLast(MAX_DAILY_FOCUS_DAYS)
    val encrypted = cryptoManager.encrypt(json.encodeToString(safe))
    prefs.edit { putString(KEY_DAILY_FOCUS_HISTORY_ENCRYPTED, encrypted) }
  }

  fun loadStoryArcProgress(): List<StoryArcProgress> = synchronized(repoLock) {
    val encrypted = prefs.getString(KEY_STORY_ARC_PROGRESS_ENCRYPTED, null) ?: return@synchronized emptyList()
    runCatching {
      val raw = cryptoManager.decrypt(encrypted)
      json.decodeFromString<List<StoryArcProgress>>(raw)
    }.getOrDefault(emptyList())
  }

  fun saveStoryArcProgress(arcs: List<StoryArcProgress>) = synchronized(repoLock) {
    val encrypted = cryptoManager.encrypt(json.encodeToString(arcs))
    prefs.edit { putString(KEY_STORY_ARC_PROGRESS_ENCRYPTED, encrypted) }
  }

  fun loadSoundscapeSettings(): SoundscapeSettings = synchronized(repoLock) {
    val encrypted = prefs.getString(KEY_SOUNDSCAPE_SETTINGS_ENCRYPTED, null) ?: return@synchronized SoundscapeSettings()
    runCatching {
      val raw = cryptoManager.decrypt(encrypted)
      json.decodeFromString<SoundscapeSettings>(raw)
    }.getOrDefault(SoundscapeSettings())
  }

  fun saveSoundscapeSettings(settings: SoundscapeSettings) = synchronized(repoLock) {
    val clamped = settings.copy(
      masterVolume = settings.masterVolume.coerceIn(0f, 1f),
      rainVolume = settings.rainVolume.coerceIn(0f, 1f),
      snowWindVolume = settings.snowWindVolume.coerceIn(0f, 1f),
      windChimesVolume = settings.windChimesVolume.coerceIn(0f, 1f),
      nightAmbienceVolume = settings.nightAmbienceVolume.coerceIn(0f, 1f)
    )
    val encrypted = cryptoManager.encrypt(json.encodeToString(clamped))
    prefs.edit { putString(KEY_SOUNDSCAPE_SETTINGS_ENCRYPTED, encrypted) }
  }

  fun exportSyncBundle(nowMs: Long = System.currentTimeMillis()): CompanionSyncBundle = synchronized(repoLock) {
    val settings = loadSettings()
    val blocks = loadMemoryBlocksLocked()
    val db = runCatching { dbHelper.writableDatabase }.getOrNull()
    val pinned = if (db != null) {
      readAndMigratePinnedMemoriesLocked(db)
    } else {
      blocks.filter { it.isPinned }.map { it.content }
    }
    val chat = loadChatHistoryLocked(MAX_CHAT_HISTORY).map { sanitizeImportedChatMessage(it) }
    val focus = loadDailyFocusHistory()
    val arcs = loadStoryArcProgress()

    CompanionSyncBundle(
      schemaVersion = 2,
      exportedAtMs = nowMs,
      settings = settings,
      pinnedMemories = pinned.take(MAX_PINNED_MEMORIES),
      memoryBlocks = blocks.take(MAX_MEMORY_BLOCKS),
      chatHistory = chat.takeLast(MAX_CHAT_HISTORY),
      dailyFocusHistory = focus.takeLast(MAX_DAILY_FOCUS_DAYS),
      storyArcs = arcs
    )
  }

  fun applyMergedSyncBundle(merged: CompanionSyncBundle) = synchronized(repoLock) {
    val normalizedSettings = merged.settings.copy(
      workPeriod = normalizeWorkPeriod(merged.settings.workPeriod),
      weatherPreset = normalizeWeatherPreset(merged.settings.weatherPreset),
      backdropPreset = normalizeBackdropPreset(merged.settings.backdropPreset),
      roomRealismBlend = sanitizeRoomRealismBlend(merged.settings.roomRealismBlend)
    )
    saveSettingsLocked(normalizedSettings)

    val safeBlocks = merged.memoryBlocks.filter { it.content.isNotBlank() }.take(MAX_MEMORY_BLOCKS)
    saveMemoryBlocksPrefsLocked(safeBlocks)
    syncPinnedMemoriesTableFromBlocksLocked(safeBlocks)

    val safeFocus = merged.resolveDailyFocusHistory()
      .filter { it.dateIso.isNotBlank() }
      .sortedBy { it.dateIso }
      .takeLast(MAX_DAILY_FOCUS_DAYS)
    val focusEncrypted = cryptoManager.encrypt(json.encodeToString(safeFocus))
    prefs.edit { putString(KEY_DAILY_FOCUS_HISTORY_ENCRYPTED, focusEncrypted) }

    if (merged.storyArcs.isNotEmpty()) {
      val arcsEncrypted = cryptoManager.encrypt(json.encodeToString(merged.storyArcs))
      prefs.edit { putString(KEY_STORY_ARC_PROGRESS_ENCRYPTED, arcsEncrypted) }
    }

    val db = runCatching { dbHelper.writableDatabase }.getOrNull()
    if (db != null) {
      val safeChat = merged.chatHistory
        .filter { it.text.isNotBlank() }
        .sortedBy { it.timestampMs }
        .takeLast(MAX_CHAT_HISTORY)
        .map { sanitizeImportedChatMessage(it) }
      db.transaction {
        delete("chat_messages", null, null)
        for (msg in safeChat) {
          insertWithOnConflict("chat_messages", null, buildMessageContentValues(msg), SQLiteDatabase.CONFLICT_REPLACE)
        }
      }
    }
  }

  /**
   * Resolves the WebView asset-loader URL and display label for bundled alternate models
   * (such as shiba_miyuki_v2_mobile.vrm) or a previously imported custom model,
   * or returns null if the locked default bundled model (shiba_miyuki.vrm) should load at boot.
   */
  fun resolveModelLoadTarget(activeModelSource: String): Pair<String, String>? {
    val dir = context.filesDir?.let { File(it, "custom_models") }
    return resolveModelLoadTarget(activeModelSource, dir)
  }

  /**
   * Validates and imports a custom glTF/VRM 3D model:
   * - Enforces 100MB maximum file size limit.
   * - Validates binary magic bytes (0x46546C67 / "glTF" in little-endian).
   * - Atomically writes via temporary file before renaming to target.
   * - Safe logging with Log.w instead of raw stack traces.
   */
  suspend fun importCustomModelUri(uri: Uri): Pair<String, String>? = importCustomModel(uri)

  suspend fun importCustomModel(uri: Uri): Pair<String, String>? = withContext(Dispatchers.IO) {
    try {
      var displayName = "custom_avatar.vrm"
      context.contentResolver.query(uri, null, null, null, null)?.use { cursor ->
        val nameIndex = cursor.getColumnIndex(OpenableColumns.DISPLAY_NAME)
        if (nameIndex >= 0 && cursor.moveToFirst()) {
          val n = cursor.getString(nameIndex)
          if (!n.isNullOrBlank()) displayName = n
        }
      }

      val ext = if (displayName.lowercase().endsWith(".glb")) "glb" else "vrm"
      val safeFileName = "user_loaded_model.$ext"
      val dir = File(context.filesDir, "custom_models").apply { mkdirs() }
      val destFile = File(dir, safeFileName)
      val tempFile = File(dir, "import_${System.currentTimeMillis()}_${UUID.randomUUID()}.tmp")

      val inputStream = context.contentResolver.openInputStream(uri)
      if (inputStream == null) {
        safeLogW(TAG, "Cannot open input stream for URI: $uri")
        return@withContext null
      }

      try {
        val (accepted, totalBytes) = inputStream.use { input ->
          tempFile.outputStream().use { output ->
            copyAndValidateModelStream(input, output)
          }
        }

        if (!accepted) {
          safeLogW(
            TAG,
            "Aborting model import: invalid glTF magic header or size ($totalBytes bytes) exceeds limit ($MAX_MODEL_SIZE_BYTES bytes)"
          )
          return@withContext null
        }

        // Remove both extensions before rename so switching .vrm <-> .glb never orphans a 100MB file
        File(dir, "user_loaded_model.vrm").delete()
        File(dir, "user_loaded_model.glb").delete()

        val renamed = tempFile.renameTo(destFile)
        if (!renamed) {
          // Fallback copy if rename fails across file systems
          tempFile.copyTo(destFile, overwrite = true)
        }
      } finally {
        if (tempFile.exists()) {
          tempFile.delete()
        }
      }

      val webUrl = "https://appassets.androidplatform.net/custom-models/$safeFileName?t=${System.currentTimeMillis()}"
      Pair(webUrl, displayName)
    } catch (e: Exception) {
      safeLogW(TAG, "Failed to import custom model from URI: $uri", e)
      null
    }
  }

  fun customDancesDirectory(): File = File(context.filesDir, "custom_dances").apply { mkdirs() }

  fun buildCustomDanceUrl(fileName: String): String {
    val cleanFileName = File(fileName).name
    return "https://appassets.androidplatform.net/custom-dances/$cleanFileName"
  }

  fun loadImportedVrmaDances(): List<ImportedVrmaDance> = synchronized(repoLock) {
    val encrypted = prefs.getString(KEY_IMPORTED_VRMA_DANCES_ENCRYPTED, null) ?: return@synchronized emptyList()
    val decrypted = cryptoManager.decrypt(encrypted)
    if (decrypted.isBlank()) return@synchronized emptyList()
    return@synchronized runCatching {
      json.decodeFromString<List<ImportedVrmaDance>>(decrypted)
        .filter { it.id.isNotBlank() && it.fileName.endsWith(".vrma", ignoreCase = true) }
        .sortedByDescending { it.importedAtMs }
    }.getOrElse { emptyList() }
  }

  private fun saveImportedVrmaDancesLocked(dances: List<ImportedVrmaDance>) {
    val encrypted = cryptoManager.encrypt(json.encodeToString(dances.take(24)))
    prefs.edit { putString(KEY_IMPORTED_VRMA_DANCES_ENCRYPTED, encrypted) }
  }

  suspend fun importVrmaDance(uri: Uri): Pair<ImportedVrmaDance, String>? = withContext(Dispatchers.IO) {
    try {
      var rawName = "custom_dance.vrma"
      context.contentResolver.query(uri, null, null, null, null)?.use { cursor ->
        val nameIndex = cursor.getColumnIndex(OpenableColumns.DISPLAY_NAME)
        if (nameIndex >= 0 && cursor.moveToFirst()) {
          val n = cursor.getString(nameIndex)
          if (!n.isNullOrBlank()) rawName = n
        }
      }

      val baseLabel = rawName.substringBeforeLast('.').trim().ifEmpty { "Custom Dance" }
      val slug = baseLabel.lowercase()
        .replace(Regex("[^a-z0-9]+"), "_")
        .trim('_')
        .take(32)
        .ifEmpty { "custom_dance" }
      val nowMs = System.currentTimeMillis()
      val safeFileName = "dance_${nowMs}_$slug.vrma"
      val dir = customDancesDirectory()
      val destFile = File(dir, safeFileName)
      val tempFile = File(dir, "vrma_${nowMs}_${UUID.randomUUID()}.tmp")

      val inputStream = context.contentResolver.openInputStream(uri) ?: return@withContext null
      var validatedBytes = 0L
      try {
        val result = inputStream.use { input ->
          tempFile.outputStream().use { output ->
            VrmaDanceValidator.validateVrmaStream(input, output)
          }
        }
        if (!result.isValid) {
          safeLogW(TAG, "Aborting VRMA import: ${result.errorMessage}")
          return@withContext null
        }
        validatedBytes = result.totalBytes
        if (!tempFile.renameTo(destFile)) {
          tempFile.copyTo(destFile, overwrite = true)
        }
      } finally {
        if (tempFile.exists()) {
          tempFile.delete()
        }
      }

      val entry = ImportedVrmaDance(
        id = UUID.randomUUID().toString(),
        displayName = baseLabel,
        fileName = safeFileName,
        fileBytes = validatedBytes,
        importedAtMs = nowMs
      )

      synchronized(repoLock) {
        val updated = (listOf(entry) + loadImportedVrmaDances()).distinctBy { it.fileName }
        saveImportedVrmaDancesLocked(updated)
      }

      Pair(entry, buildCustomDanceUrl(safeFileName))
    } catch (e: Exception) {
      safeLogW(TAG, "Failed to import VRMA dance from URI: $uri", e)
      null
    }
  }

  fun deleteImportedVrmaDance(danceId: String) = synchronized(repoLock) {
    val existing = loadImportedVrmaDances()
    val target = existing.firstOrNull { it.id == danceId } ?: return@synchronized
    val file = File(customDancesDirectory(), File(target.fileName).name)
    if (file.exists()) {
      file.delete()
    }
    saveImportedVrmaDancesLocked(existing.filterNot { it.id == danceId })
  }

  private fun safeLogW(tag: String, message: String, throwable: Throwable? = null) {
    try {
      if (throwable != null) {
        Log.w(tag, message, throwable)
      } else {
        Log.w(tag, message)
      }
    } catch (_: Throwable) {
      System.err.println("[$tag] WARN: $message ${throwable?.message ?: ""}")
    }
  }

  /**
   * SQLite helper managing companion conversation memory and pinned facts.
   *
   * Database version 2 introduces non-destructive schema migrations, safe downgrades,
   * and chronological index optimization on chat_messages(timestamp_ms).
   */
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
      // Safe, non-destructive migration. Never drop tables.
      if (oldVersion < 2) {
        db.execSQL("CREATE INDEX IF NOT EXISTS idx_chat_messages_timestamp ON chat_messages(timestamp_ms DESC);")
      }
    }

    override fun onDowngrade(db: SQLiteDatabase, oldVersion: Int, newVersion: Int) {
      // Safe, non-destructive downgrade. Never drop tables.
    }
  }
}

object VrmaDanceValidator {
  const val MAX_VRMA_BYTES: Long = 32L * 1024L * 1024L
  const val GLTF_MAGIC_LE: Int = 0x46546C67
  const val GLB_VERSION: Int = 2
  const val JSON_CHUNK_TYPE_LE: Int = 0x4E4F534A
  private const val MAX_JSON_CHUNK_BYTES: Int = 8 * 1024 * 1024

  data class ValidationResult(
    val isValid: Boolean,
    val totalBytes: Long,
    val errorMessage: String = ""
  )

  fun validateVrmaStream(
    input: InputStream,
    output: OutputStream,
    maxBytes: Long = MAX_VRMA_BYTES
  ): ValidationResult {
    val header = ByteArray(20)
    var headerRead = 0
    while (headerRead < 20) {
      val n = input.read(header, headerRead, 20 - headerRead)
      if (n < 0) break
      headerRead += n
    }
    if (headerRead < 20) {
      return ValidationResult(false, headerRead.toLong(), "VRMA file is smaller than 20-byte GLB header.")
    }

    val bb = ByteBuffer.wrap(header).order(ByteOrder.LITTLE_ENDIAN)
    val magic = bb.int
    val version = bb.int
    val declaredLength = bb.int.toLong() and 0xFFFFFFFFL
    val jsonChunkLen = bb.int
    val jsonChunkType = bb.int

    if (magic != GLTF_MAGIC_LE || version != GLB_VERSION) {
      return ValidationResult(false, 20L, "Invalid glTF binary magic or version.")
    }
    if (declaredLength > maxBytes) {
      return ValidationResult(false, 20L, "VRMA declared size ($declaredLength bytes) exceeds $maxBytes limit.")
    }
    if (jsonChunkType != JSON_CHUNK_TYPE_LE || jsonChunkLen <= 0 || jsonChunkLen > MAX_JSON_CHUNK_BYTES) {
      return ValidationResult(false, 20L, "Missing or oversized glTF JSON chunk.")
    }
    if (20L + jsonChunkLen.toLong() > maxBytes) {
      return ValidationResult(false, 20L, "VRMA JSON chunk exceeds size cap.")
    }

    val jsonBytes = ByteArray(jsonChunkLen)
    var jsonRead = 0
    while (jsonRead < jsonChunkLen) {
      val n = input.read(jsonBytes, jsonRead, jsonChunkLen - jsonRead)
      if (n < 0) break
      jsonRead += n
    }
    if (jsonRead < jsonChunkLen) {
      return ValidationResult(false, 20L + jsonRead, "Truncated VRMA JSON chunk.")
    }

    val jsonText = String(jsonBytes, Charsets.UTF_8)
    if (!jsonText.contains("VRMC_vrm_animation")) {
      return ValidationResult(false, 20L + jsonRead, "GLB does not contain VRMC_vrm_animation extension.")
    }

    output.write(header, 0, 20)
    output.write(jsonBytes, 0, jsonChunkLen)
    var totalBytes = 20L + jsonChunkLen.toLong()

    val buffer = ByteArray(8192)
    while (true) {
      val read = input.read(buffer)
      if (read < 0) break
      totalBytes += read
      if (totalBytes > maxBytes) {
        return ValidationResult(false, totalBytes, "VRMA stream exceeds $maxBytes byte cap.")
      }
      output.write(buffer, 0, read)
    }

    return ValidationResult(true, totalBytes)
  }
}

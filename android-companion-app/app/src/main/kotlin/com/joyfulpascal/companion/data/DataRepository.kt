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
    private const val INITIAL_WELCOME_MESSAGE_ID = "initial_welcome_msg"
    private const val CORRUPTED_MESSAGE_PLACEHOLDER = "[Encrypted message could not be restored]"
    internal const val DEFAULT_BUNDLED_MODEL = "shiba_miyuki.vrm"
    internal const val MOBILE_V2_BUNDLED_MODEL = "shiba_miyuki_v2_mobile.vrm"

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
  fun loadSettings(): CompanionSettings {
    // 1. Try reading AES-256-GCM encrypted settings
    val encrypted = prefs.getString(KEY_SETTINGS_ENCRYPTED, null)
    if (encrypted != null) {
      return try {
        val decrypted = cryptoManager.decrypt(encrypted)
        json.decodeFromString<CompanionSettings>(decrypted)
      } catch (e: Exception) {
        safeLogW(TAG, "Failed to decode encrypted companion settings, falling back to defaults", e)
        CompanionSettings()
      }
    }

    // 2. Backward compatibility: read legacy unencrypted settings and migrate
    val legacyRaw = prefs.getString(KEY_SETTINGS_LEGACY_JSON, null)
    if (legacyRaw != null) {
      return try {
        val jsonStr = if (cryptoManager.isEncrypted(legacyRaw)) {
          cryptoManager.decrypt(legacyRaw)
        } else {
          legacyRaw
        }
        val settings = json.decodeFromString<CompanionSettings>(jsonStr)
        // Automatically migrate to encrypted storage
        saveSettings(settings)
        settings
      } catch (e: Exception) {
        safeLogW(TAG, "Failed to decode legacy companion settings", e)
        CompanionSettings()
      }
    }

    return CompanionSettings()
  }

  /**
   * Saves companion settings encrypted with AES-256-GCM authenticated encryption.
   * Cleans up legacy plaintext preferences.
   */
  fun saveSettings(settings: CompanionSettings) {
    val jsonString = json.encodeToString(settings)
    val encrypted = cryptoManager.encrypt(jsonString)
    prefs.edit {
      putString(KEY_SETTINGS_ENCRYPTED, encrypted)
      remove(KEY_SETTINGS_LEGACY_JSON)
    }
  }

  private fun buildMessageContentValues(msg: ChatMessage): ContentValues {
    val encryptedText = cryptoManager.encrypt(msg.text)
    return ContentValues().apply {
      put("id", msg.id)
      put("role", msg.role.name)
      put("text", encryptedText)
      put("emotion", msg.emotion)
      put("gesture", msg.gesture)
      put("timestamp_ms", msg.timestampMs)
      if (msg.tokensPerSec != null) {
        put("tokens_per_sec", msg.tokensPerSec)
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
      val db = dbHelper.writableDatabase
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
          val tps = if (cursor.isNull(6)) null else cursor.getFloat(6)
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

      if (list.isEmpty()) {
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
  }

  /**
   * Inserts or updates a chat message with AES-256-GCM encrypted message body.
   */
  suspend fun insertOrUpdateMessage(msg: ChatMessage) = withContext(Dispatchers.IO) {
    val db = dbHelper.writableDatabase
    db.insertWithOnConflict("chat_messages", null, buildMessageContentValues(msg), SQLiteDatabase.CONFLICT_REPLACE)
  }

  /**
   * Atomically clears chat history and writes a fresh greeting within a single database transaction.
   */
  suspend fun clearChatHistory(): List<ChatMessage> = withContext(Dispatchers.IO) {
    val db = dbHelper.writableDatabase
    val fresh = ChatMessage(
      id = UUID.randomUUID().toString(),
      role = MessageRole.ASSISTANT,
      text = "Our conversation log has been cleared. How may I assist you today?",
      emotion = "relaxed",
      gesture = "Bow",
      timestampMs = System.currentTimeMillis()
    )
    val cv = buildMessageContentValues(fresh)

    db.transaction {
      delete("chat_messages", null, null)
      insertWithOnConflict("chat_messages", null, cv, SQLiteDatabase.CONFLICT_REPLACE)
    }
    listOf(fresh)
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
      readAndMigratePinnedMemoriesLocked(dbHelper.writableDatabase)
    }
  }

  /**
   * Adds a pinned memory fact encrypted with AES-256-GCM.
   */
  suspend fun addPinnedMemory(fact: String): List<String> = withContext(Dispatchers.IO) {
    synchronized(repoLock) {
      val db = dbHelper.writableDatabase
      val existing = readAndMigratePinnedMemoriesLocked(db)
      val trimmed = fact.trim()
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
    }
  }

  /**
   * Removes a pinned memory fact, matching both encrypted and legacy plaintext entries,
   * safely executed within a database transaction.
   */
  suspend fun removePinnedMemory(fact: String): List<String> = withContext(Dispatchers.IO) {
    synchronized(repoLock) {
      val db = dbHelper.writableDatabase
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

package com.joyfulpascal.companion.data

import android.content.Context
import android.net.Uri
import java.io.File
import java.io.InputStream
import java.io.OutputStream
import java.nio.ByteBuffer
import java.nio.ByteOrder
import kotlinx.serialization.json.Json

/**
 * Data repository facade for Miyuki Companion app.
 *
 * Delegates persistence across [SettingsStore], [ChatAndMemoryStore], and [MediaImportStore]
 * while sharing a single synchronization lock, encrypted preferences, and AES-256-GCM crypto manager.
 */
class DataRepository(
  private val context: Context,
  private val cryptoManager: CryptoManager = CryptoManager(context)
) {

  companion object {
    private const val GLTF_MAGIC_LE = 0x46546C67 // "glTF" in ASCII, little-endian uint32
    internal const val MAX_MODEL_BYTES = 100L * 1024L * 1024L // 100MB maximum
    private const val PREFS_NAME = "miyuki_companion_prefs"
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
  private val repoLock = Any()

  private val settingsStore = SettingsStore(prefs, json, cryptoManager, repoLock)
  private val chatAndMemoryStore = ChatAndMemoryStore(context, prefs, json, cryptoManager, repoLock, settingsStore)
  private val mediaImportStore = MediaImportStore(context, prefs, json, cryptoManager, repoLock)

  fun loadSettings(): CompanionSettings = settingsStore.loadSettings()

  fun saveSettings(settings: CompanionSettings) = settingsStore.saveSettings(settings)

  suspend fun loadChatHistory(limit: Int = 60): List<ChatMessage> = chatAndMemoryStore.loadChatHistory(limit)

  suspend fun insertOrUpdateMessage(msg: ChatMessage) = chatAndMemoryStore.insertOrUpdateMessage(msg)

  suspend fun clearChatHistory(): List<ChatMessage> = chatAndMemoryStore.clearChatHistory()

  suspend fun loadPinnedMemories(): List<String> = chatAndMemoryStore.loadPinnedMemories()

  suspend fun addPinnedMemory(fact: String): List<String> = chatAndMemoryStore.addPinnedMemory(fact)

  suspend fun removePinnedMemory(fact: String): List<String> = chatAndMemoryStore.removePinnedMemory(fact)

  fun loadMemoryBlocks(): List<MemoryBlock> = chatAndMemoryStore.loadMemoryBlocks()

  fun saveMemoryBlocks(blocks: List<MemoryBlock>) = chatAndMemoryStore.saveMemoryBlocks(blocks)

  fun loadDailyFocusHistory(): List<DailyFocusBucket> = settingsStore.loadDailyFocusHistory()

  fun saveDailyFocusHistory(history: List<DailyFocusBucket>) = settingsStore.saveDailyFocusHistory(history)

  fun loadStoryArcProgress(): List<StoryArcProgress> = settingsStore.loadStoryArcProgress()

  fun saveStoryArcProgress(arcs: List<StoryArcProgress>) = settingsStore.saveStoryArcProgress(arcs)

  fun loadSoundscapeSettings(): SoundscapeSettings = settingsStore.loadSoundscapeSettings()

  fun saveSoundscapeSettings(settings: SoundscapeSettings) = settingsStore.saveSoundscapeSettings(settings)

  fun exportSyncBundle(nowMs: Long = System.currentTimeMillis()): CompanionSyncBundle =
    chatAndMemoryStore.exportSyncBundle(nowMs)

  fun applyMergedSyncBundle(merged: CompanionSyncBundle) = chatAndMemoryStore.applyMergedSyncBundle(merged)

  fun resolveModelLoadTarget(activeModelSource: String): Pair<String, String>? =
    mediaImportStore.resolveModelLoadTarget(activeModelSource)

  suspend fun importCustomModelUri(uri: Uri): Pair<String, String>? = mediaImportStore.importCustomModel(uri)

  suspend fun importCustomModel(uri: Uri): Pair<String, String>? = mediaImportStore.importCustomModel(uri)

  fun customDancesDirectory(): File = mediaImportStore.customDancesDirectory()

  fun buildCustomDanceUrl(fileName: String): String = mediaImportStore.buildCustomDanceUrl(fileName)

  fun loadImportedVrmaDances(): List<ImportedVrmaDance> = mediaImportStore.loadImportedVrmaDances()

  suspend fun importVrmaDance(uri: Uri): Pair<ImportedVrmaDance, String>? = mediaImportStore.importVrmaDance(uri)

  fun deleteImportedVrmaDance(danceId: String) = mediaImportStore.deleteImportedVrmaDance(danceId)
}

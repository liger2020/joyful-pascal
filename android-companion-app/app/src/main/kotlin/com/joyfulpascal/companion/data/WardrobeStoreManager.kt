package com.joyfulpascal.companion.data

import android.content.Context
import android.content.SharedPreferences
import android.net.Uri
import android.provider.OpenableColumns
import androidx.core.content.edit
import java.io.ByteArrayOutputStream
import java.io.File
import java.io.FileOutputStream
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.nio.file.Files
import java.nio.file.StandardCopyOption
import java.util.Locale
import java.util.UUID
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.serialization.Serializable
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive

@Serializable
internal data class CustomAccessorySlotRecord(
  val fileName: String,
  val displayLabel: String = ""
)

/**
 * Fail-closed AES-256-GCM encrypted store for Wardrobe 2.0 & Live Fabric Studio state
 * plus strictly validated atomic `.glb` modular accessory import into `filesDir/custom_accessories/`.
 */
internal class WardrobeStoreManager(
  private val context: Context,
  private val prefs: SharedPreferences,
  private val json: Json,
  private val cryptoManager: CryptoManager,
  private val repoLock: Any,
  private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO
) {

  companion object {
    private const val TAG = "WardrobeStoreManager"
    const val KEY_WARDROBE_STUDIO_STATE_ENCRYPTED = "wardrobe_studio_state_encrypted"
    const val KEY_CUSTOM_ACCESSORY_SLOTS_ENCRYPTED = "wardrobe_custom_accessory_slots_encrypted"
    const val CUSTOM_ACCESSORIES_DIR_NAME = "custom_accessories"
    const val CUSTOM_ACCESSORY_URL_PREFIX = "https://appassets.androidplatform.net/custom-accessories/"

    const val GLB_MAGIC_LE = 0x46546C67 // "glTF"
    const val GLB_VERSION = 2
    const val GLB_CHUNK_JSON = 0x4E4F534A // "JSON"
    const val GLB_CHUNK_BIN = 0x004E4942 // "BIN\0"
    const val MAX_GLB_BYTES = 16 * 1024 * 1024 // 16 MB security limit
    const val MAX_JSON_DEPTH = 64

    val VALID_SLOTS = setOf("Eyewear", "Headwear", "Neckwear", "Shoulders")
    private val SAFE_ACCESSORY_FILENAME_REGEX = Regex("^[A-Za-z0-9][A-Za-z0-9._-]{0,127}\\.glb$", RegexOption.IGNORE_CASE)
    private val astJson = Json { ignoreUnknownKeys = true }

    fun normalizeSlot(raw: String?): String? {
      val token = raw?.trim()?.replace("_", "")?.replace("-", "")?.replace(" ", "")?.lowercase(Locale.ROOT).orEmpty()
      return when (token) {
        "eyewear", "glasses", "visor" -> "Eyewear"
        "headwear", "hat", "bow", "beret" -> "Headwear"
        "neckwear", "neck", "scarf", "choker" -> "Neckwear"
        "shoulders", "shoulder", "capelet", "cape" -> "Shoulders"
        else -> null
      }
    }

    fun isSafeGlbPathOrName(raw: String?): Boolean {
      if (raw.isNullOrBlank()) return false
      val trimmed = raw.trim()
      if (trimmed.startsWith("\\\\") || trimmed.startsWith("//")) return false
      if (trimmed.contains("..") || trimmed.contains('\u0000')) return false
      return trimmed.endsWith(".glb", ignoreCase = true)
    }

    /**
     * Validates binary glTF 2.0 (.glb) header, version, length, chunk alignment, and strictly rejects
     * any external or non-lowercase `data:` URIs anywhere in the GLB JSON chunk AST.
     */
    fun validateGlbBytes(bytes: ByteArray): Result<Unit> {
      if (bytes.size < 20) {
        return Result.failure(IllegalArgumentException("GLB file is too small (${bytes.size} bytes)."))
      }
      if (bytes.size > MAX_GLB_BYTES) {
        return Result.failure(IllegalArgumentException("GLB file exceeds 16 MB limit (${bytes.size} bytes)."))
      }

      val header = ByteBuffer.wrap(bytes, 0, 12).order(ByteOrder.LITTLE_ENDIAN)
      val magic = header.int
      val version = header.int
      val declaredLength = header.int
      if (magic != GLB_MAGIC_LE) {
        return Result.failure(IllegalArgumentException("Invalid GLB magic header."))
      }
      if (version != GLB_VERSION) {
        return Result.failure(IllegalArgumentException("Unsupported GLB version $version (expected 2)."))
      }
      if (declaredLength != bytes.size) {
        return Result.failure(IllegalArgumentException("GLB length mismatch (header=$declaredLength, actual=${bytes.size})."))
      }

      var offset = 12
      var chunkIndex = 0
      var jsonChunkText: String? = null
      while (offset < bytes.size) {
        if (offset + 8 > bytes.size) {
          return Result.failure(IllegalArgumentException("Truncated GLB chunk header at offset $offset."))
        }
        val chBuf = ByteBuffer.wrap(bytes, offset, 8).order(ByteOrder.LITTLE_ENDIAN)
        val chunkLen = chBuf.int
        val chunkType = chBuf.int
        offset += 8
        if (chunkLen < 0 || chunkLen > bytes.size - offset || (chunkLen % 4) != 0) {
          return Result.failure(IllegalArgumentException("Invalid GLB chunk length $chunkLen at offset $offset."))
        }
        if (chunkIndex == 0) {
          if (chunkType != GLB_CHUNK_JSON) {
            return Result.failure(IllegalArgumentException("First GLB chunk must be JSON."))
          }
          jsonChunkText = String(bytes, offset, chunkLen, Charsets.UTF_8).trimEnd('\u0000', ' ', '\t', '\r', '\n')
        } else if (chunkIndex == 1) {
          if (chunkType != GLB_CHUNK_BIN) {
            return Result.failure(IllegalArgumentException("Second GLB chunk must be BIN (duplicate JSON/unknown chunks forbidden)."))
          }
        } else {
          return Result.failure(IllegalArgumentException("Unexpected extra GLB chunk at index $chunkIndex."))
        }
        offset += chunkLen
        chunkIndex++
      }

      val jsonText = jsonChunkText
        ?: return Result.failure(IllegalArgumentException("GLB missing JSON chunk."))

      return validateGlbJsonText(jsonText)
    }

    /**
     * Shared GLB JSON security validator (SEC-05): guards pre-parse nesting depth (<= 64) to block
     * UniJSON/parser stack overflow payloads, validates JSON object structure, and strictly rejects
     * any non-`data:` external URI reference anywhere in the AST.
     */
    internal fun validateGlbJsonText(jsonText: String): Result<Unit> {
      // Guard pre-parse bracket/brace nesting depth so crafted JSON never triggers StackOverflowError inside Json parser
      if (exceedsJsonNestingDepth(jsonText, MAX_JSON_DEPTH)) {
        return Result.failure(IllegalArgumentException("GLB JSON exceeds maximum nesting depth ($MAX_JSON_DEPTH)."))
      }

      val rootElement = try {
        astJson.parseToJsonElement(jsonText)
      } catch (t: Throwable) {
        return Result.failure(IllegalArgumentException("GLB JSON chunk is malformed: ${t.message}"))
      }
      if (rootElement !is JsonObject) {
        return Result.failure(IllegalArgumentException("GLB JSON root must be an object."))
      }

      val uriCheck = try {
        validateJsonTreeHasNoExternalUris(rootElement, depth = 0)
      } catch (t: Throwable) {
        Result.failure(IllegalArgumentException("GLB JSON traversal failed: ${t.message}"))
      }
      if (uriCheck.isFailure) return uriCheck
      return Result.success(Unit)
    }

    private fun exceedsJsonNestingDepth(rawJson: String, maxDepth: Int): Boolean {
      var depth = 0
      var inString = false
      var escaped = false
      for (ch in rawJson) {
        if (inString) {
          if (escaped) {
            escaped = false
          } else if (ch == '\\') {
            escaped = true
          } else if (ch == '"') {
            inString = false
          }
          continue
        }
        when (ch) {
          '"' -> inString = true
          '{', '[' -> {
            depth++
            if (depth > maxDepth) return true
          }
          '}', ']' -> {
            if (depth > 0) depth--
          }
        }
      }
      return false
    }

    private fun validateJsonTreeHasNoExternalUris(element: JsonElement, depth: Int): Result<Unit> {
      if (depth > MAX_JSON_DEPTH) {
        return Result.failure(IllegalArgumentException("GLB JSON exceeds maximum nesting depth ($MAX_JSON_DEPTH)."))
      }
      when (element) {
        is JsonObject -> {
          for ((key, value) in element) {
            if (key.equals("uri", ignoreCase = true)) {
              val prim = value as? JsonPrimitive
              if (prim == null || !prim.isString) {
                return Result.failure(IllegalArgumentException("GLB contains non-string uri property."))
              }
              val uriVal = prim.content
              if (!uriVal.startsWith("data:") || !uriVal.contains(',')) {
                return Result.failure(IllegalArgumentException("GLB external or invalid URI rejected: external references are forbidden."))
              }
            } else {
              val childRes = validateJsonTreeHasNoExternalUris(value, depth + 1)
              if (childRes.isFailure) return childRes
            }
          }
        }
        is JsonArray -> {
          for (item in element) {
            val childRes = validateJsonTreeHasNoExternalUris(item, depth + 1)
            if (childRes.isFailure) return childRes
          }
        }
        else -> Unit
      }
      return Result.success(Unit)
    }
  }

  internal fun customAccessoriesDir(): File =
    File(context.filesDir, CUSTOM_ACCESSORIES_DIR_NAME).apply { mkdirs() }

  private fun resolveSafeAccessoryFile(fileName: String): File? {
    val clean = File(fileName).name
    if (!SAFE_ACCESSORY_FILENAME_REGEX.matches(clean)) return null
    val dir = customAccessoriesDir()
    val candidate = File(dir, clean)
    return runCatching {
      val dirCanon = dir.canonicalPath
      val fileCanon = candidate.canonicalPath
      if (fileCanon.startsWith(dirCanon + File.separator)) candidate else null
    }.getOrNull()
  }

  fun loadState(): WardrobeStudioState = synchronized(repoLock) { loadStateLocked() }

  internal fun loadStateLocked(): WardrobeStudioState {
    val encrypted = prefs.getString(KEY_WARDROBE_STUDIO_STATE_ENCRYPTED, null)
      ?: return WardrobeStudioState.createDefault()
    return runCatching {
      val decrypted = cryptoManager.decrypt(encrypted)
      if (cryptoManager.isEncrypted(decrypted) || decrypted.isBlank()) {
        WardrobeStudioState.createDefault()
      } else {
        WardrobeStudioState.sanitize(json.decodeFromString<WardrobeStudioState>(decrypted))
      }
    }.getOrElse { e ->
      safeRepoLogW(TAG, "Failed decoding WardrobeStudioState; returning defaults", e)
      WardrobeStudioState.createDefault()
    }
  }

  fun saveState(state: WardrobeStudioState): WardrobeStudioState = synchronized(repoLock) {
    saveStateLocked(state)
  }

  internal fun encryptStateOrThrow(state: WardrobeStudioState): Pair<WardrobeStudioState, String> {
    val safe = WardrobeStudioState.sanitize(state)
    val encrypted = cryptoManager.encryptOrNull(json.encodeToString(safe))
      ?: throw IllegalStateException("Fail-closed encryption failed for WardrobeStudioState")
    return safe to encrypted
  }

  internal fun saveStateLocked(state: WardrobeStudioState): WardrobeStudioState {
    val safe = WardrobeStudioState.sanitize(state)
    val encrypted = cryptoManager.encryptOrNull(json.encodeToString(safe))
      ?: throw IllegalStateException("Fail-closed encryption failed for WardrobeStudioState")
    prefs.edit { putString(KEY_WARDROBE_STUDIO_STATE_ENCRYPTED, encrypted) }
    return safe
  }

  private fun loadCustomSlotFilesLocked(): MutableMap<String, CustomAccessorySlotRecord> {
    val encrypted = prefs.getString(KEY_CUSTOM_ACCESSORY_SLOTS_ENCRYPTED, null) ?: return mutableMapOf()
    val decrypted = cryptoManager.decrypt(encrypted)
    if (cryptoManager.isEncrypted(decrypted) || decrypted.isBlank()) {
      return mutableMapOf()
    }
    val structured = runCatching {
      val raw = json.decodeFromString<Map<String, CustomAccessorySlotRecord>>(decrypted)
      val clean = mutableMapOf<String, CustomAccessorySlotRecord>()
      for ((k, rec) in raw) {
        val slot = normalizeSlot(k) ?: continue
        val name = File(rec.fileName).name
        if (SAFE_ACCESSORY_FILENAME_REGEX.matches(name)) {
          clean[slot] = CustomAccessorySlotRecord(
            fileName = name,
            displayLabel = rec.displayLabel.trim().take(48)
          )
        }
      }
      clean
    }.getOrNull()
    if (structured != null) return structured

    // Backward-compatible fallback for legacy Map<String, String> entries
    return runCatching {
      val raw = json.decodeFromString<Map<String, String>>(decrypted)
      val clean = mutableMapOf<String, CustomAccessorySlotRecord>()
      for ((k, v) in raw) {
        val slot = normalizeSlot(k) ?: continue
        val name = File(v).name
        if (SAFE_ACCESSORY_FILENAME_REGEX.matches(name)) {
          clean[slot] = CustomAccessorySlotRecord(fileName = name, displayLabel = "")
        }
      }
      clean
    }.getOrElse { mutableMapOf() }
  }

  private fun saveCustomSlotFilesLocked(map: Map<String, CustomAccessorySlotRecord>) {
    val encrypted = cryptoManager.encryptOrNull(json.encodeToString(map))
      ?: throw IllegalStateException("Fail-closed encryption failed for custom accessory index")
    prefs.edit { putString(KEY_CUSTOM_ACCESSORY_SLOTS_ENCRYPTED, encrypted) }
  }

  /**
   * Returns a map of `slot -> (webViewUrl, displayLabel)` for currently persisted device-local `.glb` layers.
   */
  fun loadCustomAccessorySlotUrls(): Map<String, Pair<String, String>> = synchronized(repoLock) {
    val slotMap = loadCustomSlotFilesLocked()
    val result = LinkedHashMap<String, Pair<String, String>>()
    for ((slot, rec) in slotMap) {
      val file = resolveSafeAccessoryFile(rec.fileName) ?: continue
      if (file.isFile) {
        val url = "${CUSTOM_ACCESSORY_URL_PREFIX}${file.name}?t=${file.lastModified().coerceAtLeast(1L)}"
        val label = rec.displayLabel.ifBlank { file.nameWithoutExtension }
        result[slot] = Pair(url, label)
      }
    }
    result
  }

  fun clearCustomAccessoryGlb(slot: String) = synchronized(repoLock) {
    val cleanSlot = normalizeSlot(slot) ?: return@synchronized
    val slotMap = loadCustomSlotFilesLocked()
    val prevRec = slotMap.remove(cleanSlot)
    if (prevRec != null) {
      resolveSafeAccessoryFile(prevRec.fileName)?.let { f -> runCatching { f.delete() } }
      runCatching { saveCustomSlotFilesLocked(slotMap) }
    }
  }

  suspend fun importCustomAccessoryGlb(slot: String, uri: Uri): Result<Pair<String, String>> = withContext(ioDispatcher) {
    val cleanSlot = normalizeSlot(slot)
      ?: return@withContext Result.failure(IllegalArgumentException("Unsupported wardrobe slot: $slot"))

    val rawDisplayName = runCatching {
      var found = "custom_accessory.glb"
      context.contentResolver.query(uri, null, null, null, null)?.use { cursor ->
        val idx = cursor.getColumnIndex(OpenableColumns.DISPLAY_NAME)
        if (idx >= 0 && cursor.moveToFirst()) {
          val n = cursor.getString(idx)
          if (!n.isNullOrBlank()) found = n
        }
      }
      found
    }.getOrDefault("custom_accessory.glb")

    if (!isSafeGlbPathOrName(rawDisplayName)) {
      return@withContext Result.failure(IllegalArgumentException("Only .glb binary accessories are supported."))
    }

    val inputStream = runCatching { context.contentResolver.openInputStream(uri) }.getOrNull()
      ?: return@withContext Result.failure(IllegalArgumentException("Could not open selected .glb file."))

    val bytes = inputStream.use { stream ->
      val out = ByteArrayOutputStream()
      val buf = ByteArray(16384)
      var total = 0
      while (true) {
        val read = stream.read(buf)
        if (read == -1) break
        total += read
        if (total > MAX_GLB_BYTES) {
          return@withContext Result.failure(IllegalArgumentException("Modular .glb exceeds 16 MB security limit."))
        }
        out.write(buf, 0, read)
      }
      out.toByteArray()
    }

    val validation = validateGlbBytes(bytes)
    if (validation.isFailure) {
      return@withContext Result.failure(validation.exceptionOrNull() ?: IllegalArgumentException("Invalid GLB file."))
    }

    synchronized(repoLock) {
      val dir = customAccessoriesDir()
      val token = UUID.randomUUID().toString().replace("-", "").take(8)
      val safeFileName = "slot_${cleanSlot.lowercase(Locale.ROOT)}_${token}.glb"
      val destFile = resolveSafeAccessoryFile(safeFileName)
        ?: return@synchronized Result.failure(IllegalStateException("Could not resolve safe accessory target file."))
      val tmpFile = File(dir, "$safeFileName.tmp.$token")

      val writeRes = runCatching {
        FileOutputStream(tmpFile).use { fos ->
          fos.write(bytes)
          fos.flush()
        }
        runCatching {
          Files.move(tmpFile.toPath(), destFile.toPath(), StandardCopyOption.REPLACE_EXISTING, StandardCopyOption.ATOMIC_MOVE)
        }.getOrElse {
          if (!tmpFile.renameTo(destFile)) {
            Files.move(tmpFile.toPath(), destFile.toPath(), StandardCopyOption.REPLACE_EXISTING)
          }
        }
      }
      if (writeRes.isFailure) {
        runCatching { tmpFile.delete() }
        return@synchronized Result.failure(writeRes.exceptionOrNull() ?: IllegalStateException("Atomic write failed."))
      }

      val cleanLabel = rawDisplayName
        .substringAfterLast('/')
        .substringAfterLast('\\')
        .removeSuffix(".glb")
        .removeSuffix(".GLB")
        .trim()
        .take(48)
        .ifEmpty { cleanSlot }

      val slotMap = loadCustomSlotFilesLocked()
      val oldRec = slotMap[cleanSlot]
      slotMap[cleanSlot] = CustomAccessorySlotRecord(fileName = safeFileName, displayLabel = cleanLabel)
      val indexRes = runCatching { saveCustomSlotFilesLocked(slotMap) }
      if (indexRes.isFailure) {
        runCatching { destFile.delete() }
        return@synchronized Result.failure(indexRes.exceptionOrNull() ?: IllegalStateException("Index encryption failed."))
      }
      if (oldRec != null && oldRec.fileName != safeFileName) {
        resolveSafeAccessoryFile(oldRec.fileName)?.let { prev -> runCatching { prev.delete() } }
      }

      val ts = System.currentTimeMillis()
      val url = "${CUSTOM_ACCESSORY_URL_PREFIX}${safeFileName}?t=${ts}"
      Result.success(Pair(url, cleanLabel))
    }
  }
}

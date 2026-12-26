package com.joyfulpascal.companion.data

import android.content.Context
import android.content.SharedPreferences
import androidx.core.content.edit
import java.io.File
import java.io.FileOutputStream
import java.nio.file.Files
import java.nio.file.StandardCopyOption
import java.security.MessageDigest
import java.util.UUID
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json

/**
 * Fail-closed AES-256-GCM encrypted store for Photo Diary metadata and private JPEGs
 * under `filesDir/photo_diary` (excluded from backups and never exposed via WebViewAssetLoader).
 */
internal class PhotoDiaryStoreManager(
  private val context: Context,
  private val prefs: SharedPreferences,
  private val json: Json,
  private val cryptoManager: CryptoManager,
  private val repoLock: Any
) {

  companion object {
    private const val TAG = "PhotoDiaryStoreManager"
    const val KEY_PHOTO_DIARY_STORE_ENCRYPTED = "photo_diary_store_encrypted"
    const val KEY_PHOTO_WALL_STATE_ENCRYPTED = "photo_wall_state_encrypted"
    const val PHOTO_DIARY_DIR_NAME = "photo_diary"
    const val MAX_PHOTO_DIARY_ENTRIES = 32
    const val MAX_IMAGE_BYTES = 8 * 1024 * 1024
    val VALID_ENTRY_ID_REGEX = Regex("^[A-Za-z0-9_-]{1,64}$")
    val VALID_KEEPSAKE_SLOTS = setOf(
      "CrystalSnowflake",
      "SakuraPrism",
      "StarlightOrrery",
      "AcademyCrest",
      "MilestoneLantern",
      "MemoryHourglass"
    )
    val VALID_TEACUP_STYLES = setOf(
      "PorcelainSnowflake",
      "SakuraBlush",
      "MidnightGold",
      "MatchaCeramic",
      "AuroraGlaze",
      "KintsugiGold"
    )

    fun normalizeKeepsakeSlot(raw: String): String {
      val n = raw.trim().lowercase(java.util.Locale.ROOT).replace("_", "").replace("-", "").replace(" ", "")
      return when {
        "lantern" in n -> "MilestoneLantern"
        "hourglass" in n -> "MemoryHourglass"
        "sakura" in n || "prism" in n -> "SakuraPrism"
        "starlight" in n || "orrery" in n -> "StarlightOrrery"
        "academy" in n || "crest" in n -> "AcademyCrest"
        else -> "CrystalSnowflake"
      }
    }

    fun normalizeTeacupStyle(raw: String): String {
      val n = raw.trim().lowercase(java.util.Locale.ROOT).replace("_", "").replace("-", "").replace(" ", "")
      return when {
        "aurora" in n -> "AuroraGlaze"
        "kintsugi" in n -> "KintsugiGold"
        "sakura" in n || "blush" in n -> "SakuraBlush"
        "midnight" in n || "gold" in n -> "MidnightGold"
        "matcha" in n || "ceramic" in n -> "MatchaCeramic"
        else -> "PorcelainSnowflake"
      }
    }

    fun sanitizePhotoWallState(input: PhotoWallState?): PhotoWallState {
      val src = input ?: return PhotoWallState.createDefault()
      val framedEntry = sanitizeEntryId(src.framedPhotoEntryId).orEmpty()
      val framedMemId = cleanString(src.framedMemoryBlockId, "", 64, allowNewlines = false)
      val framedQuote = cleanString(src.framedMemoryQuote, "", 240, allowNewlines = false)
      val activeKeepsake = normalizeKeepsakeSlot(src.activeKeepsakeSlot)
      val activeTeacup = normalizeTeacupStyle(src.activeTeacupStyle)

      val keepsakeSet = LinkedHashSet<String>(PhotoWallState.DEFAULT_UNLOCKED_KEEPSAKES)
      for (rawId in src.unlockedKeepsakeIds) {
        if (rawId.isNotBlank()) keepsakeSet.add(normalizeKeepsakeSlot(rawId))
      }
      keepsakeSet.add(activeKeepsake)
      val cleanKeepsakes = keepsakeSet.sorted().take(16)

      val teacupSet = LinkedHashSet<String>(PhotoWallState.DEFAULT_UNLOCKED_TEACUPS)
      for (rawId in src.unlockedTeacupIds) {
        if (rawId.isNotBlank()) teacupSet.add(normalizeTeacupStyle(rawId))
      }
      teacupSet.add(activeTeacup)
      val cleanTeacups = teacupSet.sorted().take(16)

      val seenSet = LinkedHashSet<String>()
      for (rawId in src.seenMilestoneMemoryIds) {
        val cleanId = cleanString(rawId, "", 64, allowNewlines = false)
        if (cleanId.isNotEmpty()) seenSet.add(cleanId)
      }
      val cleanSeen = seenSet.sorted().take(64)

      return PhotoWallState(
        framedPhotoEntryId = framedEntry,
        framedMemoryBlockId = framedMemId,
        framedMemoryQuote = framedQuote,
        activeKeepsakeSlot = activeKeepsake,
        activeTeacupStyle = activeTeacup,
        unlockedKeepsakeIds = cleanKeepsakes,
        unlockedTeacupIds = cleanTeacups,
        seenMilestoneMemoryIds = cleanSeen,
        pendingOfferMemoryId = cleanString(src.pendingOfferMemoryId, "", 64, allowNewlines = false),
        recollectionCount = src.recollectionCount.coerceIn(0, 1_000_000),
        updatedAtUtcMs = src.updatedAtUtcMs.coerceAtLeast(0L)
      )
    }

    internal fun cleanString(raw: String, fallback: String, maxLen: Int, allowNewlines: Boolean): String {
      if (raw.isEmpty()) return fallback
      val sb = StringBuilder(minOf(raw.length, maxLen))
      var i = 0
      while (i < raw.length && sb.length < maxLen) {
        val ch = raw[i]
        if (ch == '\r') {
          if (allowNewlines) {
            if (i + 1 < raw.length && raw[i + 1] == '\n') i++
            sb.append('\n')
          }
          i++
          continue
        }
        if ((ch == '\n' || ch == '\t') && allowNewlines) {
          sb.append(ch)
          i++
          continue
        }
        if (ch.code >= 0x20 && ch.code != 0x7F) {
          sb.append(ch)
        }
        i++
      }
      val trimmed = sb.toString().trim()
      return trimmed.ifEmpty { fallback }
    }

    fun sanitizeEntryId(raw: String): String? {
      val clean = cleanString(raw, "", 64, allowNewlines = false)
      return if (clean.isNotEmpty() && VALID_ENTRY_ID_REGEX.matches(clean)) clean else null
    }

    fun sanitizeSummary(raw: PhotoDiaryEntrySummary, defaultSourceDevice: String = "Android"): PhotoDiaryEntrySummary? {
      val entryId = sanitizeEntryId(raw.entryId) ?: return null
      return PhotoDiaryEntrySummary(
        entryId = entryId,
        title = cleanString(raw.title, "Photo Moment", 120, allowNewlines = false),
        caption = cleanString(raw.caption, "", 400, allowNewlines = true),
        mood = cleanString(raw.mood, "neutral", 32, allowNewlines = false),
        stagePreset = cleanString(raw.stagePreset, "Cozy Study Desk", 64, allowNewlines = false),
        weather = cleanString(raw.weather, "Clear", 32, allowNewlines = false),
        characterNames = cleanString(raw.characterNames, "Shiba Miyuki", 200, allowNewlines = false),
        contentHash = cleanString(raw.contentHash, "", 128, allowNewlines = false),
        capturedAtMs = raw.capturedAtMs.coerceAtLeast(0L),
        sourceDevice = cleanString(raw.sourceDevice, defaultSourceDevice, 64, allowNewlines = false)
      )
    }

    fun sanitizeStore(input: PhotoDiaryStore): PhotoDiaryStore {
      val seenIds = HashSet<String>()
      val seenHashes = HashSet<String>()
      val cleanEntries = ArrayList<PhotoDiaryEntrySummary>(input.entries.size)
      for (raw in input.entries) {
        val clean = sanitizeSummary(raw, defaultSourceDevice = "Android") ?: continue
        if (!seenIds.add(clean.entryId.lowercase())) continue
        val hashKey = clean.contentHash.trim().lowercase()
        if (hashKey.isNotEmpty()) seenHashes.add(hashKey)
        cleanEntries.add(clean)
      }
      val sortedEntries = cleanEntries
        .sortedWith(compareByDescending<PhotoDiaryEntrySummary> { it.capturedAtMs }.thenBy { it.entryId.lowercase() })
        .take(MAX_PHOTO_DIARY_ENTRIES)

      val activeIds = sortedEntries.mapTo(HashSet()) { it.entryId.lowercase() }
      val activeHashes = sortedEntries.mapNotNullTo(HashSet()) {
        it.contentHash.trim().lowercase().takeIf(String::isNotEmpty)
      }

      val seenRemoteIds = HashSet<String>()
      val cleanRemote = ArrayList<PhotoDiaryEntrySummary>(input.syncedRemoteSummaries.size)
      for (raw in input.syncedRemoteSummaries) {
        val clean = sanitizeSummary(raw, defaultSourceDevice = "Desktop") ?: continue
        val idKey = clean.entryId.lowercase()
        val hashKey = clean.contentHash.trim().lowercase()
        if (idKey in activeIds || (hashKey.isNotEmpty() && hashKey in activeHashes)) continue
        if (!seenRemoteIds.add(idKey)) continue
        cleanRemote.add(clean)
      }
      val sortedRemote = cleanRemote
        .sortedWith(compareByDescending<PhotoDiaryEntrySummary> { it.capturedAtMs }.thenBy { it.entryId.lowercase() })
        .take(MAX_PHOTO_DIARY_ENTRIES)

      return PhotoDiaryStore(
        version = input.version.coerceAtLeast(1),
        entries = sortedEntries,
        syncedRemoteSummaries = sortedRemote
      )
    }

    fun computeSha256Hex(bytes: ByteArray): String {
      val digest = MessageDigest.getInstance("SHA-256").digest(bytes)
      return digest.joinToString("") { "%02x".format(it) }
    }
  }

  internal fun photoDiaryDir(): File = File(context.filesDir, PHOTO_DIARY_DIR_NAME).apply { mkdirs() }

  private fun resolveSafeEntryFile(entryId: String): File? {
    val safeId = sanitizeEntryId(entryId) ?: return null
    val dir = photoDiaryDir()
    val candidate = File(dir, "$safeId.enc")
    return runCatching {
      val dirCanon = dir.canonicalPath
      val fileCanon = candidate.canonicalPath
      if (fileCanon.startsWith(dirCanon + File.separator)) candidate else null
    }.getOrNull()
  }

  fun loadStore(): PhotoDiaryStore = synchronized(repoLock) { loadStoreLocked() }

  internal fun loadStoreLocked(): PhotoDiaryStore {
    val encrypted = prefs.getString(KEY_PHOTO_DIARY_STORE_ENCRYPTED, null) ?: return PhotoDiaryStore()
    return runCatching {
      val decrypted = cryptoManager.decrypt(encrypted)
      if (cryptoManager.isEncrypted(decrypted)) {
        PhotoDiaryStore()
      } else {
        sanitizeStore(json.decodeFromString<PhotoDiaryStore>(decrypted))
      }
    }.getOrElse { e ->
      safeRepoLogW(TAG, "Failed to decode encrypted Photo Diary store; returning empty store", e)
      PhotoDiaryStore()
    }
  }

  fun saveStore(store: PhotoDiaryStore): PhotoDiaryStore = synchronized(repoLock) {
    saveStoreLocked(store)
  }

  internal fun encryptStoreOrThrow(store: PhotoDiaryStore): Pair<PhotoDiaryStore, String> {
    val safe = sanitizeStore(store)
    val encrypted = cryptoManager.encryptOrNull(json.encodeToString(safe))
      ?: throw IllegalStateException("Fail-closed metadata encryption failed for Photo Diary")
    return safe to encrypted
  }

  internal fun saveStoreLocked(store: PhotoDiaryStore): PhotoDiaryStore {
    val safe = sanitizeStore(store)
    val encrypted = cryptoManager.encryptOrNull(json.encodeToString(safe))
      ?: throw IllegalStateException("Fail-closed metadata encryption failed for Photo Diary")
    prefs.edit { putString(KEY_PHOTO_DIARY_STORE_ENCRYPTED, encrypted) }
    return safe
  }

  fun savePhotoEntry(
    entry: PhotoDiaryEntrySummary,
    jpegBytes: ByteArray
  ): Result<PhotoDiaryEntrySummary> = synchronized(repoLock) {
    if (jpegBytes.isEmpty() || jpegBytes.size > MAX_IMAGE_BYTES) {
      return@synchronized Result.failure(IllegalArgumentException("Invalid photo byte size: ${jpegBytes.size}"))
    }

    val safeId = if (entry.entryId.isBlank()) {
      "pd_${entry.capturedAtMs.coerceAtLeast(0L)}_${UUID.randomUUID().toString().take(8)}"
    } else {
      sanitizeEntryId(entry.entryId)
        ?: return@synchronized Result.failure(IllegalArgumentException("Unsafe photo entryId"))
    }

    val targetFile = resolveSafeEntryFile(safeId)
      ?: return@synchronized Result.failure(IllegalArgumentException("Could not resolve safe photo file"))

    val cipherBytes = cryptoManager.encryptBytes(jpegBytes)
      ?: return@synchronized Result.failure(IllegalStateException("Fail-closed encryption failed"))

    val dir = targetFile.parentFile ?: photoDiaryDir()
    val tmpFile = File(dir, "$safeId.enc.tmp.${UUID.randomUUID().toString().take(6)}")
    val writeRes = runCatching {
      FileOutputStream(tmpFile).use { fos ->
        fos.write(cipherBytes)
        fos.flush()
      }
      runCatching {
        Files.move(
          tmpFile.toPath(),
          targetFile.toPath(),
          StandardCopyOption.REPLACE_EXISTING,
          StandardCopyOption.ATOMIC_MOVE
        )
      }.getOrElse {
        if (!tmpFile.renameTo(targetFile)) {
          Files.move(tmpFile.toPath(), targetFile.toPath(), StandardCopyOption.REPLACE_EXISTING)
        }
      }
    }
    if (writeRes.isFailure) {
      runCatching { tmpFile.delete() }
      return@synchronized Result.failure(writeRes.exceptionOrNull() ?: IllegalStateException("Atomic write failed"))
    }

    val computedHash = computeSha256Hex(jpegBytes)
    val sanitizedEntry = sanitizeSummary(
      entry.copy(
        entryId = safeId,
        contentHash = computedHash,
        sourceDevice = entry.sourceDevice.ifBlank { "Android" }
      ),
      defaultSourceDevice = "Android"
    ) ?: return@synchronized Result.failure(IllegalStateException("Sanitization failed"))

    val current = loadStoreLocked()
    val previousIds = current.entries.map { it.entryId.lowercase() }.toSet()
    val combined = listOf(sanitizedEntry) + current.entries.filterNot { it.entryId.equals(safeId, ignoreCase = true) }
    val saveResult = runCatching {
      saveStoreLocked(current.copy(entries = combined))
    }
    if (saveResult.isFailure) {
      runCatching { targetFile.delete() }
      return@synchronized Result.failure(saveResult.exceptionOrNull() ?: IllegalStateException("Metadata save failed"))
    }

    val savedStore = saveResult.getOrThrow()
    val retainedIds = savedStore.entries.mapTo(HashSet()) { it.entryId.lowercase() }
    for (oldId in previousIds) {
      if (oldId !in retainedIds) {
        resolveSafeEntryFile(oldId)?.let { evicted -> runCatching { evicted.delete() } }
      }
    }

    Result.success(sanitizedEntry)
  }

  fun loadPhotoBytes(entryId: String): ByteArray? = synchronized(repoLock) {
    val file = resolveSafeEntryFile(entryId) ?: return@synchronized null
    if (!file.isFile) return@synchronized null
    val cipherBytes = runCatching { file.readBytes() }.getOrNull() ?: return@synchronized null
    cryptoManager.decryptBytes(cipherBytes)
  }

  fun deletePhotoEntry(entryId: String): PhotoDiaryStore = synchronized(repoLock) {
    val safeId = sanitizeEntryId(entryId) ?: return@synchronized loadStoreLocked()
    resolveSafeEntryFile(safeId)?.let { file -> runCatching { file.delete() } }
    val current = loadStoreLocked()
    val updated = current.copy(
      entries = current.entries.filterNot { it.entryId.equals(safeId, ignoreCase = true) },
      syncedRemoteSummaries = current.syncedRemoteSummaries.filterNot { it.entryId.equals(safeId, ignoreCase = true) }
    )
    saveStoreLocked(updated)
  }

  fun loadPhotoWallState(): PhotoWallState = synchronized(repoLock) { loadPhotoWallStateLocked() }

  internal fun loadPhotoWallStateLocked(): PhotoWallState {
    val encrypted = prefs.getString(KEY_PHOTO_WALL_STATE_ENCRYPTED, null) ?: return PhotoWallState.createDefault()
    return runCatching {
      val decrypted = cryptoManager.decrypt(encrypted)
      if (cryptoManager.isEncrypted(decrypted)) {
        PhotoWallState.createDefault()
      } else {
        sanitizePhotoWallState(json.decodeFromString<PhotoWallState>(decrypted))
      }
    }.getOrElse { e ->
      safeRepoLogW(TAG, "Failed to decode encrypted PhotoWallState; returning default", e)
      PhotoWallState.createDefault()
    }
  }

  fun savePhotoWallState(state: PhotoWallState): PhotoWallState = synchronized(repoLock) {
    savePhotoWallStateLocked(state)
  }

  internal fun encryptPhotoWallStateOrThrow(state: PhotoWallState): Pair<PhotoWallState, String> {
    val safe = sanitizePhotoWallState(state)
    val encrypted = cryptoManager.encryptOrNull(json.encodeToString(safe))
      ?: throw IllegalStateException("Fail-closed metadata encryption failed for PhotoWallState")
    return safe to encrypted
  }

  internal fun savePhotoWallStateLocked(state: PhotoWallState): PhotoWallState {
    val safe = sanitizePhotoWallState(state)
    val encrypted = cryptoManager.encryptOrNull(json.encodeToString(safe))
      ?: throw IllegalStateException("Fail-closed metadata encryption failed for PhotoWallState")
    prefs.edit { putString(KEY_PHOTO_WALL_STATE_ENCRYPTED, encrypted) }
    return safe
  }
}

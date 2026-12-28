package com.joyfulpascal.companion.data

import android.content.Context
import android.content.SharedPreferences
import android.net.Uri
import android.provider.OpenableColumns
import androidx.core.content.edit
import com.joyfulpascal.companion.ui.components.MiyukiBridgeScriptBuilder
import java.io.BufferedInputStream
import java.io.ByteArrayOutputStream
import java.io.File
import java.io.FileOutputStream
import java.io.InputStream
import java.nio.file.Files
import java.nio.file.StandardCopyOption
import java.security.MessageDigest
import java.util.UUID
import java.util.zip.ZipInputStream
import kotlinx.coroutines.CancellationException
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json

/**
 * Security-hardened sandboxed Creator Mod Pack & custom Gaussian Splat store.
 *
 * Security invariants:
 * - Encrypted metadata index under `creator_packs_store_encrypted`.
 * - Archive extraction strictly confined inside `filesDir/creator_packs/{packId}/` via canonical path checks.
 * - Rejects zip-slip (`..`, absolute paths, drive letters), >64 MB decompressed payload, >256 entries,
 *   and any extension outside [ALLOWED_EXTENSIONS].
 * - Atomic `.splat`/`.ply` import into isolated `filesDir/custom_splats/` (only dir mounted on `/custom-splats/`).
 */
internal class CreatorPackStoreManager(
  private val context: Context,
  private val prefs: SharedPreferences,
  private val json: Json,
  private val cryptoManager: CryptoManager,
  private val repoLock: Any
) {

  companion object {
    private const val TAG = "CreatorPackStoreManager"
    const val KEY_CREATOR_PACKS_STORE_ENCRYPTED = "creator_packs_store_encrypted"
    const val CREATOR_PACKS_DIR_NAME = "creator_packs"
    const val CUSTOM_SPLATS_DIR_NAME = "custom_splats"
    const val MAX_INSTALLED_PACKS = 32
    const val MAX_ARCHIVE_BYTES = 64L * 1024L * 1024L
    const val MAX_ENTRIES = 256
    const val MAX_MANIFEST_BYTES = 2 * 1024 * 1024
    const val MAX_SPLAT_BYTES = 64L * 1024L * 1024L
    const val SPLAT_RECORD_BYTES = 32
    const val SPZ_MAGIC_NGSP = 0x5053474E
    const val MAX_SPZ_POINTS = 250_000

    val VALID_PACK_ID_REGEX = Regex("^[A-Za-z0-9_-]{1,64}$")
    val VALID_KINDS = setOf("VoicePack", "SplatRoom", "DancePack", "AvatarPack", "Bundle")
    val ALLOWED_EXTENSIONS = setOf(
      ".json", ".wav", ".ogg", ".mp3", ".vrm", ".vrma", ".vmd", ".splat", ".ply", ".spz", ".png", ".jpg", ".lrc"
    )

    /**
     * Validates a gzipped Niantic Labs .spz Gaussian Splat stream with strict <= 64 MiB decompression-bomb cap,
     * gzip magic (0x1F 0x8B), NGSP magic (0x5053474E), version 2..3, and point count <= 250,000.
     */
    fun validateSpzBytes(gzBytes: ByteArray): Result<Int> {
      if (gzBytes.size < 18 || gzBytes.size.toLong() > MAX_SPLAT_BYTES) {
        return Result.failure(IllegalArgumentException(".spz payload size out of bounds"))
      }
      return validateSpzStream(java.io.ByteArrayInputStream(gzBytes), gzBytes.size.toLong())
    }

    /**
     * M3: Streaming .spz validation without loading up to 64 MB into heap RAM.
     */
    fun validateSpzStream(inputStream: InputStream, compressedLength: Long): Result<Int> {
      if (compressedLength < 18L || compressedLength > MAX_SPLAT_BYTES) {
        return Result.failure(IllegalArgumentException(".spz payload size out of bounds"))
      }
      return runCatching {
        val bis = java.io.BufferedInputStream(inputStream, 16384)
        bis.mark(4)
        val b0 = bis.read()
        val b1 = bis.read()
        if (b0 != 0x1F || b1 != 0x8B) {
          throw IllegalArgumentException(".spz missing gzip magic header")
        }
        bis.reset()
        java.util.zip.GZIPInputStream(bis).use { gz ->
          val header = ByteArray(16)
          var headerRead = 0
          var totalOut = 0L
          val buf = ByteArray(16384)
          while (true) {
            val n = gz.read(buf)
            if (n <= 0) break
            totalOut += n
            if (totalOut > MAX_SPLAT_BYTES) {
              throw IllegalArgumentException(".spz decompressed stream exceeded 64 MB decompression-bomb cap")
            }
            if (headerRead < 16) {
              val take = minOf(n, 16 - headerRead)
              System.arraycopy(buf, 0, header, headerRead, take)
              headerRead += take
            }
          }
          if (headerRead < 16) throw IllegalArgumentException(".spz header truncated")
          val magic = (header[0].toInt() and 0xFF) or
            ((header[1].toInt() and 0xFF) shl 8) or
            ((header[2].toInt() and 0xFF) shl 16) or
            ((header[3].toInt() and 0xFF) shl 24)
          if (magic != SPZ_MAGIC_NGSP) throw IllegalArgumentException("Invalid .spz NGSP magic")
          val version = (header[4].toInt() and 0xFF) or
            ((header[5].toInt() and 0xFF) shl 8) or
            ((header[6].toInt() and 0xFF) shl 16) or
            ((header[7].toInt() and 0xFF) shl 24)
          if (version != 2 && version != 3) throw IllegalArgumentException("Unsupported .spz version $version")
          val numPoints = (header[8].toInt() and 0xFF) or
            ((header[9].toInt() and 0xFF) shl 8) or
            ((header[10].toInt() and 0xFF) shl 16) or
            ((header[11].toInt() and 0xFF) shl 24)
          if (numPoints <= 0 || numPoints > MAX_SPZ_POINTS) {
            throw IllegalArgumentException(".spz point count $numPoints out of bounds [1..$MAX_SPZ_POINTS]")
          }
          val shDegree = header[12].toInt() and 0xFF
          val fracBits = header[13].toInt() and 0xFF
          if (shDegree > 3 || fracBits > 24) {
            throw IllegalArgumentException(".spz invalid shDegree=$shDegree or fractionalBits=$fracBits")
          }
          val rotPerPt = if (version == 3) 4 else 3
          val shPerChan = when (shDegree) { 1 -> 3; 2 -> 8; 3 -> 15; else -> 0 }
          val minExpected = 16L + numPoints.toLong() * (9 + 1 + 3 + 3 + rotPerPt + shPerChan * 3)
          if (totalOut < minExpected) {
            throw IllegalArgumentException(".spz payload truncated ($totalOut < $minExpected)")
          }
          numPoints
        }
      }
    }

    fun validateSpzFile(file: File): Result<Int> {
      if (!file.isFile || file.length() < 18L || file.length() > MAX_SPLAT_BYTES) {
        return Result.failure(IllegalArgumentException(".spz file length out of bounds"))
      }
      return file.inputStream().use { fis -> validateSpzStream(fis, file.length()) }
    }

    fun normalizeKind(raw: String): String {
      return when (raw.trim().lowercase().replace("_", "").replace("-", "").replace(" ", "")) {
        "voicepack", "voice" -> "VoicePack"
        "splatroom", "splat", "gaussiansplat", "room" -> "SplatRoom"
        "dancepack", "dance" -> "DancePack"
        "avatarpack", "avatar", "vrm" -> "AvatarPack"
        else -> "Bundle"
      }
    }

    fun sanitizePackId(raw: String): String? {
      val clean = PhotoDiaryStoreManager.cleanString(raw, "", 64, allowNewlines = false)
      return if (clean.isNotEmpty() && VALID_PACK_ID_REGEX.matches(clean)) clean else null
    }

    fun deriveSafePackId(sourceName: String): String {
      val stem = sourceName
        .substringAfterLast('/')
        .substringAfterLast('\\')
        .substringBeforeLast('.')
        .replace(Regex("[^A-Za-z0-9_-]"), "_")
        .trim('_')
        .take(48)
      val base = if (stem.isNotEmpty()) stem else "pack"
      return sanitizePackId(base) ?: "pack_${UUID.randomUUID().toString().take(8)}"
    }

    fun sanitizeSummary(raw: ModPackSummary): ModPackSummary? {
      val packId = sanitizePackId(raw.packId) ?: return null
      val cleanVoiceId = PhotoDiaryStoreManager.cleanString(raw.voicePresetId, "", 64, allowNewlines = false)
        .takeIf { it.isNotEmpty() && VALID_PACK_ID_REGEX.matches(it) }
        .orEmpty()
      return ModPackSummary(
        packId = packId,
        name = PhotoDiaryStoreManager.cleanString(raw.name, packId, 120, allowNewlines = false),
        author = PhotoDiaryStoreManager.cleanString(raw.author, "Community Creator", 80, allowNewlines = false),
        version = PhotoDiaryStoreManager.cleanString(raw.version, "1.0.0", 32, allowNewlines = false),
        kind = normalizeKind(raw.kind),
        voicePresetId = cleanVoiceId,
        entryCount = raw.entryCount.coerceIn(0, MAX_ENTRIES),
        contentHash = PhotoDiaryStoreManager.cleanString(raw.contentHash, "", 128, allowNewlines = false),
        installedAtMs = raw.installedAtMs.coerceAtLeast(0L)
      )
    }

    fun sanitizeStore(input: ModPackStore): ModPackStore {
      val seenLocalIds = HashSet<String>()
      val localPacks = ArrayList<ModPackSummary>(input.packs.size)
      for (raw in input.packs) {
        val clean = sanitizeSummary(raw) ?: continue
        if (!seenLocalIds.add(clean.packId.lowercase())) continue
        localPacks.add(clean)
      }
      val sortedLocal = localPacks
        .sortedWith(compareByDescending<ModPackSummary> { it.installedAtMs }.thenBy { it.packId.lowercase() })
        .take(MAX_INSTALLED_PACKS)

      val localIds = sortedLocal.mapTo(HashSet()) { it.packId.lowercase() }
      val localHashes = sortedLocal.mapNotNullTo(HashSet()) {
        it.contentHash.trim().lowercase().takeIf(String::isNotEmpty)
      }

      val seenRemoteIds = HashSet<String>()
      val remotePacks = ArrayList<ModPackSummary>(input.syncedRemotePacks.size)
      for (raw in input.syncedRemotePacks) {
        val clean = sanitizeSummary(raw) ?: continue
        val idKey = clean.packId.lowercase()
        val hashKey = clean.contentHash.trim().lowercase()
        if (idKey in localIds || (hashKey.isNotEmpty() && hashKey in localHashes)) continue
        if (!seenRemoteIds.add(idKey)) continue
        remotePacks.add(clean)
      }
      val sortedRemote = remotePacks
        .sortedWith(compareByDescending<ModPackSummary> { it.installedAtMs }.thenBy { it.packId.lowercase() })
        .take(MAX_INSTALLED_PACKS)

      val safeVoice = sanitizePackId(input.activeVoicePackId) ?: "miyuki_graceful"
      val safeSplatFile = input.activeSplatFileName.trim().let { fn ->
        val valid = fn.isNotEmpty() &&
          !fn.contains('/') && !fn.contains('\\') && !fn.contains("..") &&
          (fn.endsWith(".splat", ignoreCase = true) || fn.endsWith(".ply", ignoreCase = true) || fn.endsWith(".spz", ignoreCase = true))
        if (valid) fn else ""
      }

      return ModPackStore(
        version = input.version.coerceAtLeast(1),
        activeVoicePackId = safeVoice,
        activeSplatFileName = safeSplatFile,
        packs = sortedLocal,
        syncedRemotePacks = sortedRemote
      )
    }

    /**
     * Validates an archive entry path against zip-slip, traversal, control characters, and strict extension allowlist.
     * Returns the canonical target [File] inside [targetRoot], or null if rejected.
     */
    fun isSafeArchiveEntryPath(targetRoot: File, entryName: String): File? {
      if (entryName.isBlank()) return null
      if (entryName.any { it.code < 0x20 || it.code == 0x7F }) return null
      val normalized = entryName.replace('\\', '/')
      if (normalized.startsWith("/") || normalized.contains(':')) return null
      val segments = normalized.split('/')
      if (segments.any { it == ".." || it == "." || it.isEmpty() }) return null

      val leaf = segments.last()
      val dotIdx = leaf.lastIndexOf('.')
      if (dotIdx <= 0 || dotIdx == leaf.lastIndex) return null
      val ext = leaf.substring(dotIdx).lowercase()
      if (ext !in ALLOWED_EXTENSIONS) return null

      return runCatching {
        val rootCanon = targetRoot.canonicalFile
        val candidate = File(rootCanon, normalized).canonicalFile
        val rootPrefix = rootCanon.path + File.separator
        if (candidate.path.startsWith(rootPrefix)) candidate else null
      }.getOrNull()
    }

    private fun ownedSplatFileNames(safePackId: String): Set<String> = setOf(
      "${safePackId}_room.splat",
      "${safePackId}_room.ply",
      "${safePackId}_room.spz"
    )

    fun isSafeDirectoryEntryName(entryName: String): Boolean {
      if (entryName.isBlank()) return false
      if (entryName.any { it.code < 0x20 || it.code == 0x7F }) return false
      val normalized = entryName.replace('\\', '/').trimEnd('/')
      if (normalized.isEmpty() || normalized.startsWith("/") || normalized.contains(':')) return false
      return normalized.split('/').none { it == ".." || it == "." || it.isEmpty() }
    }

    fun isValidPlyHeaderBytes(headerBytes: ByteArray, length: Int): Boolean {
      val text = String(headerBytes, 0, length.coerceAtMost(headerBytes.size), Charsets.US_ASCII)
      val lines = text.split('\n').map { it.trimEnd('\r').trim() }
      if (lines.isEmpty() || lines[0] != "ply") return false
      val hasBinaryLE = lines.any { it.startsWith("format binary_little_endian") }
      val hasEnd = lines.any { it == "end_header" }
      return hasBinaryLE && hasEnd
    }

    fun computeSha256Hex(bytes: ByteArray): String {
      val digest = MessageDigest.getInstance("SHA-256").digest(bytes)
      return digest.joinToString("") { "%02x".format(it) }
    }
  }

  internal fun creatorPacksDir(): File = File(context.filesDir, CREATOR_PACKS_DIR_NAME).apply { mkdirs() }

  internal fun customSplatsDir(): File = File(context.filesDir, CUSTOM_SPLATS_DIR_NAME).apply { mkdirs() }

  private fun resolvePackDir(packId: String): File? {
    val safeId = sanitizePackId(packId) ?: return null
    val root = creatorPacksDir()
    val candidate = File(root, safeId)
    return runCatching {
      val rootCanon = root.canonicalPath
      val dirCanon = candidate.canonicalPath
      if (dirCanon.startsWith(rootCanon + File.separator)) candidate else null
    }.getOrNull()
  }

  fun loadStore(): ModPackStore = synchronized(repoLock) { loadStoreLocked() }

  internal fun loadStoreLocked(): ModPackStore {
    val encrypted = prefs.getString(KEY_CREATOR_PACKS_STORE_ENCRYPTED, null) ?: return ModPackStore()
    return runCatching {
      val decrypted = cryptoManager.decrypt(encrypted)
      if (cryptoManager.isEncrypted(decrypted)) {
        ModPackStore()
      } else {
        sanitizeStore(json.decodeFromString<ModPackStore>(decrypted))
      }
    }.getOrElse { e ->
      safeRepoLogW(TAG, "Failed to decode encrypted Creator Mod Pack store; returning empty store", e)
      ModPackStore()
    }
  }

  fun saveStore(store: ModPackStore): ModPackStore = synchronized(repoLock) { saveStoreLocked(store) }

  internal fun encryptStoreOrThrow(store: ModPackStore): Pair<ModPackStore, String> {
    val safe = sanitizeStore(store)
    val encrypted = cryptoManager.encryptOrNull(json.encodeToString(safe))
      ?: throw IllegalStateException("Fail-closed AES-256-GCM encryption failed for CreatorPackStoreManager")
    return safe to encrypted
  }

  internal fun saveStoreLocked(store: ModPackStore): ModPackStore {
    val safe = sanitizeStore(store)
    val encrypted = cryptoManager.encryptOrNull(json.encodeToString(safe))
    if (encrypted == null) {
      safeRepoLogW(TAG, "Refusing to persist plaintext Creator Mod Pack store: encryption unavailable")
      return safe
    }
    prefs.edit { putString(KEY_CREATOR_PACKS_STORE_ENCRYPTED, encrypted) }
    return safe
  }

  fun setActiveVoicePack(voicePresetId: String): ModPackStore = synchronized(repoLock) {
    val safeId = sanitizePackId(voicePresetId) ?: "miyuki_graceful"
    val current = loadStoreLocked()
    saveStoreLocked(current.copy(activeVoicePackId = safeId))
  }

  fun setActiveSplatFileName(fileName: String): ModPackStore = synchronized(repoLock) {
    val current = loadStoreLocked()
    saveStoreLocked(current.copy(activeSplatFileName = fileName.trim()))
  }

  private fun deleteOwnedPackSplatsLocked(safePackId: String) {
    val ownedNames = ownedSplatFileNames(safePackId)
    customSplatsDir().listFiles()?.forEach { f ->
      if (f.isFile && ownedNames.any { it.equals(f.name, ignoreCase = true) }) {
        runCatching { f.delete() }
      }
    }
  }

  fun resolveActiveSplatUrl(): String? = synchronized(repoLock) {
    val fileName = loadStoreLocked().activeSplatFileName
    if (fileName.isBlank()) return@synchronized null
    val file = File(customSplatsDir(), fileName)
    if (!file.isFile) return@synchronized null
    val url = "${MiyukiBridgeScriptBuilder.CUSTOM_SPLAT_URL_PREFIX}$fileName"
    if (MiyukiBridgeScriptBuilder.isValidCustomSplatUrl(url)) url else null
  }

  fun resolvePackManifest(packId: String): ModPackManifest? = synchronized(repoLock) {
    val dir = resolvePackDir(packId) ?: return@synchronized null
    val manifestFile = File(dir, "pack.json")
    if (!manifestFile.isFile || manifestFile.length() > MAX_MANIFEST_BYTES) return@synchronized null
    runCatching {
      json.decodeFromString<ModPackManifest>(manifestFile.readText(Charsets.UTF_8))
    }.getOrNull()
  }

  fun resolvePackSplatFileName(packId: String): String? = synchronized(repoLock) {
    val safeId = sanitizePackId(packId) ?: return@synchronized null
    val ownedNames = ownedSplatFileNames(safeId)
    val match = customSplatsDir().listFiles()?.firstOrNull { f ->
      f.isFile && ownedNames.any { it.equals(f.name, ignoreCase = true) }
    } ?: return@synchronized null
    val url = "${MiyukiBridgeScriptBuilder.CUSTOM_SPLAT_URL_PREFIX}${match.name}"
    if (MiyukiBridgeScriptBuilder.isValidCustomSplatUrl(url)) match.name else null
  }

  fun resolvePackSplatUrl(packId: String): String? = synchronized(repoLock) {
    val fileName = resolvePackSplatFileName(packId) ?: return@synchronized null
    val url = "${MiyukiBridgeScriptBuilder.CUSTOM_SPLAT_URL_PREFIX}$fileName"
    if (MiyukiBridgeScriptBuilder.isValidCustomSplatUrl(url)) url else null
  }

  private fun queryDisplayName(uri: Uri, fallback: String): String {
    var name = fallback
    runCatching {
      context.contentResolver.query(uri, null, null, null, null)?.use { cursor ->
        val idx = cursor.getColumnIndex(OpenableColumns.DISPLAY_NAME)
        if (idx >= 0 && cursor.moveToFirst()) {
          val n = cursor.getString(idx)
          if (!n.isNullOrBlank()) name = n
        }
      }
    }
    return name
  }

  fun importPackUri(uri: Uri, nowMs: Long = System.currentTimeMillis()): Result<ModPackSummary> {
    val displayName = queryDisplayName(uri, "creator_pack.miyukipack")
    val input = runCatching { context.contentResolver.openInputStream(uri) }.getOrNull()
      ?: return Result.failure(IllegalArgumentException("Cannot open selected pack URI"))
    return input.use { stream ->
      val buffered = BufferedInputStream(stream, 8192)
      buffered.mark(4)
      val header = ByteArray(2)
      val read = buffered.read(header)
      buffered.reset()
      val isZipMagic = read == 2 && header[0] == 0x50.toByte() && header[1] == 0x4B.toByte()
      if (displayName.endsWith(".json", ignoreCase = true) && !isZipMagic) {
        importStandaloneManifestStream(buffered, displayName, nowMs)
      } else {
        importArchiveStream(buffered, displayName, nowMs)
      }
    }
  }

  fun importStandaloneManifestStream(
    inputStream: InputStream,
    sourceDisplayName: String = "pack.json",
    nowMs: Long = System.currentTimeMillis()
  ): Result<ModPackSummary> {
    // Stream, parse, validate, SHA-256 hash, and stage manifest OUTSIDE repoLock (prevents ANR).
    val rootDir = creatorPacksDir()
    val stagedManifestTmp = File(rootDir, "_stage_manifest_${UUID.randomUUID().toString().take(8)}.tmp")
    try {
      val rawBytes = readBoundedBytes(inputStream, MAX_MANIFEST_BYTES)
        ?: return Result.failure(IllegalArgumentException("Manifest exceeds 2 MB limit"))
      if (rawBytes.isEmpty()) {
        return Result.failure(IllegalArgumentException("Manifest JSON is empty"))
      }
      val manifest = runCatching {
        json.decodeFromString<ModPackManifest>(String(rawBytes, Charsets.UTF_8))
      }.getOrElse {
        return Result.failure(IllegalArgumentException("Invalid pack.json manifest: ${it.message}"))
      }
      if (manifest.packId.isNotBlank() && sanitizePackId(manifest.packId) == null) {
        return Result.failure(IllegalArgumentException("Invalid packId '${manifest.packId}' in pack.json"))
      }
      val packId = sanitizePackId(manifest.packId) ?: deriveSafePackId(manifest.name.ifBlank { sourceDisplayName })
      val destDir = resolvePackDir(packId)
        ?: return Result.failure(IllegalArgumentException("Invalid packId"))

      val summary = sanitizeSummary(
        ModPackSummary(
          packId = packId,
          name = manifest.name.ifBlank { packId },
          author = manifest.author.ifBlank { "Community Creator" },
          version = manifest.version.ifBlank { "1.0.0" },
          kind = normalizeKind(manifest.kind),
          voicePresetId = manifest.voicePresetId,
          entryCount = 1,
          contentHash = computeSha256Hex(rawBytes),
          installedAtMs = nowMs.coerceAtLeast(0L)
        )
      ) ?: return Result.failure(IllegalStateException("Pack summary sanitization failed"))

      stagedManifestTmp.writeBytes(rawBytes)

      // Acquire repoLock ONLY for atomic rename + index persist.
      synchronized(repoLock) {
        destDir.mkdirs()
        val manifestDest = File(destDir, "pack.json")
        moveFileAtomically(stagedManifestTmp, manifestDest)
        persistInstalledPackLocked(summary)
      }
      return Result.success(summary)
    } catch (e: CancellationException) {
      throw e
    } catch (e: Exception) {
      return Result.failure(e)
    } finally {
      if (stagedManifestTmp.exists()) {
        runCatching { stagedManifestTmp.delete() }
      }
    }
  }

  fun importArchiveStream(
    inputStream: InputStream,
    sourceDisplayName: String = "pack.miyukipack",
    nowMs: Long = System.currentTimeMillis()
  ): Result<ModPackSummary> {
    // Stream, decompress, validate, and SHA-256 hash into temp staging OUTSIDE repoLock (prevents ANR).
    val rootDir = creatorPacksDir()
    val stagingDir = File(rootDir, "_stage_${UUID.randomUUID().toString().take(8)}").apply { mkdirs() }
    val digest = MessageDigest.getInstance("SHA-256")
    var entryCount = 0
    var totalBytes = 0L
    var manifestBytes: ByteArray? = null
    val splatRelPaths = mutableListOf<String>()
    val seenRelPaths = HashSet<String>()
    val buf = ByteArray(8192)
    var stagedSplatTmp: File? = null

    try {
      ZipInputStream(inputStream).use { zis ->
        while (true) {
          val entry = zis.nextEntry ?: break
          if (entry.isDirectory) {
            if (!isSafeDirectoryEntryName(entry.name)) {
              return Result.failure(
                SecurityException("Rejected unsafe directory entry in pack: ${entry.name}")
              )
            }
            zis.closeEntry()
            continue
          }
          entryCount++
          if (entryCount > MAX_ENTRIES) {
            return Result.failure(IllegalArgumentException("Pack exceeds maximum $MAX_ENTRIES entries"))
          }
          val safeFile = isSafeArchiveEntryPath(stagingDir, entry.name)
            ?: return Result.failure(
              SecurityException("Rejected unsafe or disallowed pack entry: ${entry.name}")
            )
          val normName = entry.name.replace('\\', '/')
          if (!seenRelPaths.add(normName.lowercase())) {
            return Result.failure(
              SecurityException("Rejected duplicate pack entry: ${entry.name}")
            )
          }
          safeFile.parentFile?.mkdirs()

          digest.update(normName.toByteArray(Charsets.UTF_8))
          val isPackJson = normName.equals("pack.json", ignoreCase = true)
          val manifestCapture = if (isPackJson) ByteArrayOutputStream() else null

          FileOutputStream(safeFile).use { fos ->
            while (true) {
              val read = zis.read(buf)
              if (read <= 0) break
              totalBytes += read
              if (totalBytes > MAX_ARCHIVE_BYTES) {
                return Result.failure(
                  IllegalArgumentException("Pack decompressed size exceeds ${MAX_ARCHIVE_BYTES / (1024 * 1024)} MB limit")
                )
              }
              fos.write(buf, 0, read)
              digest.update(buf, 0, read)
              if (manifestCapture != null) {
                if (manifestCapture.size() + read <= MAX_MANIFEST_BYTES) {
                  manifestCapture.write(buf, 0, read)
                } else {
                  return Result.failure(IllegalArgumentException("pack.json exceeds 2 MB limit"))
                }
              }
            }
            fos.flush()
          }

          if (manifestCapture != null) {
            manifestBytes = manifestCapture.toByteArray()
          }
          val lowerLeaf = safeFile.name.lowercase()
          if (lowerLeaf.endsWith(".splat") || lowerLeaf.endsWith(".ply") || lowerLeaf.endsWith(".spz")) {
            if (lowerLeaf.endsWith(".spz")) {
              val spzCheck = validateSpzFile(safeFile)
              if (spzCheck.isFailure) {
                return Result.failure(spzCheck.exceptionOrNull() ?: IllegalArgumentException("Invalid .spz in pack"))
              }
            }
            splatRelPaths.add(normName)
          }
          zis.closeEntry()
        }
      }

      if (entryCount == 0) {
        return Result.failure(IllegalArgumentException("Archive contains no valid files"))
      }

      val manifest = if (manifestBytes != null) {
        runCatching { json.decodeFromString<ModPackManifest>(String(manifestBytes, Charsets.UTF_8)) }
          .getOrElse {
            return Result.failure(IllegalArgumentException("Invalid pack.json manifest: ${it.message}"))
          }
      } else {
        null
      }

      if (manifest != null && manifest.packId.isNotBlank() && sanitizePackId(manifest.packId) == null) {
        return Result.failure(IllegalArgumentException("Invalid packId '${manifest.packId}' in pack.json"))
      }

      val packId = sanitizePackId(manifest?.packId.orEmpty())
        ?: deriveSafePackId(manifest?.name?.ifBlank { sourceDisplayName } ?: sourceDisplayName)
      val finalDir = resolvePackDir(packId)
        ?: return Result.failure(IllegalArgumentException("Unsafe resolved packId"))

      // Validate and stage any bundled .splat/.ply file outside repoLock before atomic commit.
      val preferredSplatRel = manifest?.splatRoomFile?.trim().orEmpty()
      val chosenSplatSource = if (preferredSplatRel.isNotEmpty()) {
        isSafeArchiveEntryPath(stagingDir, preferredSplatRel)?.takeIf { it.isFile }
      } else {
        null
      } ?: splatRelPaths.firstOrNull()?.let { rel ->
        isSafeArchiveEntryPath(stagingDir, rel)?.takeIf { it.isFile }
      }

      var copiedSplatName = ""
      var destSplatFile: File? = null
      if (chosenSplatSource != null && chosenSplatSource.isFile && chosenSplatSource.length() in 1L..MAX_SPLAT_BYTES) {
        val isPly = chosenSplatSource.name.endsWith(".ply", ignoreCase = true)
        val isSpz = chosenSplatSource.name.endsWith(".spz", ignoreCase = true)
        val validSplat = when {
          isSpz -> true // Already validated during streaming extraction above
          isPly -> {
            val head = ByteArray(4096)
            val n = chosenSplatSource.inputStream().use { it.read(head) }.coerceAtLeast(0)
            isValidPlyHeaderBytes(head, n)
          }
          else -> chosenSplatSource.length() >= SPLAT_RECORD_BYTES && (chosenSplatSource.length() % SPLAT_RECORD_BYTES) == 0L
        }
        if (validSplat) {
          val ext = when {
            isSpz -> ".spz"
            isPly -> ".ply"
            else -> ".splat"
          }
          val safeLeaf = "${packId}_room$ext"
          val splatsDir = customSplatsDir()
          val tmpSplat = File(splatsDir, "$safeLeaf.tmp.${UUID.randomUUID().toString().take(6)}")
          stagedSplatTmp = tmpSplat
          chosenSplatSource.inputStream().use { input ->
            FileOutputStream(tmpSplat).use { fos ->
              input.copyTo(fos, 8192)
              fos.flush()
            }
          }
          copiedSplatName = safeLeaf
          destSplatFile = File(splatsDir, safeLeaf)
        }
      }

      val inferredKind = when {
        manifest != null && manifest.kind.isNotBlank() -> normalizeKind(manifest.kind)
        copiedSplatName.isNotEmpty() -> "SplatRoom"
        manifest != null && manifest.voicePresetId.isNotBlank() -> "VoicePack"
        else -> "Bundle"
      }

      val contentHash = digest.digest().joinToString("") { "%02x".format(it) }
      val summary = sanitizeSummary(
        ModPackSummary(
          packId = packId,
          name = manifest?.name?.ifBlank { packId } ?: sourceDisplayName.substringBeforeLast('.'),
          author = manifest?.author?.ifBlank { "Community Creator" } ?: "Community Creator",
          version = manifest?.version?.ifBlank { "1.0.0" } ?: "1.0.0",
          kind = inferredKind,
          voicePresetId = manifest?.voicePresetId.orEmpty(),
          entryCount = entryCount,
          contentHash = contentHash,
          installedAtMs = nowMs.coerceAtLeast(0L)
        )
      ) ?: return Result.failure(IllegalStateException("Pack summary sanitization failed"))

      // Acquire repoLock ONLY for atomic rename + index persist (never run recursive delete/copy under repoLock!).
      var trashDir: File? = null
      try {
        synchronized(repoLock) {
          if (finalDir.exists()) {
            val candidateTrash = File(rootDir, "_trash_${UUID.randomUUID().toString().take(8)}")
            if (!finalDir.renameTo(candidateTrash)) {
              return Result.failure(java.io.IOException("Could not atomically swap existing creator pack directory"))
            }
            trashDir = candidateTrash
          }
          if (!stagingDir.renameTo(finalDir)) {
            // Roll back old pack directory if atomic rename failed
            trashDir?.let { oldDir ->
              if (oldDir.exists() && !finalDir.exists()) {
                runCatching { oldDir.renameTo(finalDir) }
              }
            }
            trashDir = null
            return Result.failure(java.io.IOException("Could not atomically promote staged creator pack directory"))
          }

          deleteOwnedPackSplatsLocked(packId)
          val tmpSplat = stagedSplatTmp
          val destSplat = destSplatFile
          if (tmpSplat != null && destSplat != null && tmpSplat.exists()) {
            moveFileAtomically(tmpSplat, destSplat)
            stagedSplatTmp = null
          }

          persistInstalledPackLocked(summary, activeSplatNameOverride = copiedSplatName.ifEmpty { null })
        }
      } finally {
        // Recursively delete replaced pack directory strictly OUTSIDE repoLock.
        trashDir?.let { oldDir ->
          if (oldDir.exists()) {
            runCatching { oldDir.deleteRecursively() }
          }
        }
      }
      return Result.success(summary)
    } catch (e: CancellationException) {
      throw e
    } catch (e: Exception) {
      return Result.failure(e)
    } finally {
      stagedSplatTmp?.let { if (it.exists()) runCatching { it.delete() } }
      if (stagingDir.exists()) {
        runCatching { stagingDir.deleteRecursively() }
      }
    }
  }

  fun importCustomSplatUri(uri: Uri): Result<Pair<String, String>> {
    val displayName = queryDisplayName(uri, "custom_room.splat")
    val input = runCatching { context.contentResolver.openInputStream(uri) }.getOrNull()
      ?: return Result.failure(IllegalArgumentException("Cannot open selected .splat/.ply URI"))
    return input.use { stream ->
      importCustomSplatStream(stream, displayName)
    }
  }

  fun importCustomSplatStream(inputStream: InputStream, fileName: String): Result<Pair<String, String>> {
    val cleanDisplay = PhotoDiaryStoreManager.cleanString(
      fileName.substringAfterLast('/').substringAfterLast('\\'),
      "custom_room.splat",
      120,
      allowNewlines = false
    )
    val isPly = cleanDisplay.endsWith(".ply", ignoreCase = true)
    val isSplat = cleanDisplay.endsWith(".splat", ignoreCase = true)
    val isSpz = cleanDisplay.endsWith(".spz", ignoreCase = true)
    if (!isPly && !isSplat && !isSpz) {
      return Result.failure(IllegalArgumentException("Only .splat, .spz, or binary little-endian .ply files are supported"))
    }

    val splatDir = customSplatsDir()
    val ext = when {
      isSpz -> "spz"
      isPly -> "ply"
      else -> "splat"
    }
    val safeFileName = "splat_${System.currentTimeMillis()}_${UUID.randomUUID().toString().take(8)}.$ext"
    val destFile = File(splatDir, safeFileName)
    val tmpFile = File(splatDir, "$safeFileName.tmp")

    try {
      // Stream and validate up to 64 MB splat payload OUTSIDE repoLock (prevents ANR).
      var totalBytes = 0L
      val headerSample = ByteArray(4096)
      var headerSampleLen = 0
      val buf = ByteArray(8192)
      FileOutputStream(tmpFile).use { fos ->
        while (true) {
          val read = inputStream.read(buf)
          if (read <= 0) break
          totalBytes += read
          if (totalBytes > MAX_SPLAT_BYTES) {
            return Result.failure(IllegalArgumentException("Splat file exceeds 64 MB limit"))
          }
          if (headerSampleLen < headerSample.size) {
            val take = minOf(read, headerSample.size - headerSampleLen)
            System.arraycopy(buf, 0, headerSample, headerSampleLen, take)
            headerSampleLen += take
          }
          fos.write(buf, 0, read)
        }
        fos.flush()
      }

      if (totalBytes <= 0L) {
        return Result.failure(IllegalArgumentException("Selected splat file is empty"))
      }
      if (isSplat && (totalBytes < SPLAT_RECORD_BYTES || (totalBytes % SPLAT_RECORD_BYTES) != 0L)) {
        return Result.failure(IllegalArgumentException("Invalid .splat file (length must be multiple of 32 bytes)"))
      }
      if (isPly && !isValidPlyHeaderBytes(headerSample, headerSampleLen)) {
        return Result.failure(IllegalArgumentException("Invalid .ply file (expected binary_little_endian 3DGS header)"))
      }
      if (isSpz) {
        val spzRes = validateSpzFile(tmpFile)
        if (spzRes.isFailure) {
          return Result.failure(spzRes.exceptionOrNull() ?: IllegalArgumentException("Invalid .spz file"))
        }
      }

      // Acquire repoLock ONLY for atomic rename + index persist.
      synchronized(repoLock) {
        moveFileAtomically(tmpFile, destFile)

        val current = loadStoreLocked()
        val prevFileName = current.activeSplatFileName
        if (prevFileName.startsWith("splat_") && prevFileName != safeFileName) {
          runCatching { File(splatDir, prevFileName).delete() }
        }
        saveStoreLocked(current.copy(activeSplatFileName = safeFileName))
      }

      val url = "${MiyukiBridgeScriptBuilder.CUSTOM_SPLAT_URL_PREFIX}$safeFileName"
      return Result.success(url to cleanDisplay)
    } catch (e: CancellationException) {
      throw e
    } catch (e: Exception) {
      return Result.failure(e)
    } finally {
      if (tmpFile.exists()) {
        runCatching { tmpFile.delete() }
      }
    }
  }

  fun removePack(packId: String): ModPackStore = synchronized(repoLock) {
    val safeId = sanitizePackId(packId) ?: return@synchronized loadStoreLocked()
    resolvePackDir(safeId)?.let { dir -> runCatching { dir.deleteRecursively() } }
    val ownedNames = ownedSplatFileNames(safeId)
    deleteOwnedPackSplatsLocked(safeId)
    val current = loadStoreLocked()
    val removedPack = current.packs.firstOrNull { it.packId.equals(safeId, ignoreCase = true) }
    val nextVoice = if (removedPack != null &&
      removedPack.voicePresetId.isNotBlank() &&
      current.activeVoicePackId.equals(removedPack.voicePresetId, ignoreCase = true)
    ) {
      "miyuki_graceful"
    } else {
      current.activeVoicePackId
    }
    val nextSplat = if (ownedNames.any { it.equals(current.activeSplatFileName, ignoreCase = true) }) {
      ""
    } else {
      current.activeSplatFileName
    }
    saveStoreLocked(
      current.copy(
        activeVoicePackId = nextVoice,
        activeSplatFileName = nextSplat,
        packs = current.packs.filterNot { it.packId.equals(safeId, ignoreCase = true) },
        syncedRemotePacks = current.syncedRemotePacks.filterNot { it.packId.equals(safeId, ignoreCase = true) }
      )
    )
  }

  private fun persistInstalledPackLocked(summary: ModPackSummary, activeSplatNameOverride: String? = null) {
    val current = loadStoreLocked()
    val prevIds = current.packs.map { it.packId.lowercase() }.toSet()
    val combined = listOf(summary) + current.packs.filterNot { it.packId.equals(summary.packId, ignoreCase = true) }
    val saved = saveStoreLocked(
      current.copy(
        packs = combined,
        activeSplatFileName = activeSplatNameOverride ?: current.activeSplatFileName
      )
    )
    val retainedIds = saved.packs.mapTo(HashSet()) { it.packId.lowercase() }
    for (oldId in prevIds) {
      if (oldId !in retainedIds) {
        resolvePackDir(oldId)?.let { evicted -> runCatching { evicted.deleteRecursively() } }
        deleteOwnedPackSplatsLocked(oldId)
      }
    }
  }

  private fun readBoundedBytes(inputStream: InputStream, maxBytes: Int): ByteArray? {
    val out = ByteArrayOutputStream()
    val buf = ByteArray(4096)
    var total = 0
    while (true) {
      val read = inputStream.read(buf)
      if (read <= 0) break
      total += read
      if (total > maxBytes) return null
      out.write(buf, 0, read)
    }
    return out.toByteArray()
  }

  private fun writeBytesAtomically(destFile: File, bytes: ByteArray) {
    destFile.parentFile?.mkdirs()
    val tmp = File(destFile.parentFile, "${destFile.name}.tmp.${UUID.randomUUID().toString().take(6)}")
    try {
      FileOutputStream(tmp).use { fos ->
        fos.write(bytes)
        fos.flush()
      }
      moveFileAtomically(tmp, destFile)
    } finally {
      if (tmp.exists()) {
        runCatching { tmp.delete() }
      }
    }
  }

  private fun moveFileAtomically(tmpFile: File, destFile: File) {
    runCatching {
      Files.move(
        tmpFile.toPath(),
        destFile.toPath(),
        StandardCopyOption.REPLACE_EXISTING,
        StandardCopyOption.ATOMIC_MOVE
      )
    }.getOrElse {
      if (!tmpFile.renameTo(destFile)) {
        Files.move(tmpFile.toPath(), destFile.toPath(), StandardCopyOption.REPLACE_EXISTING)
      }
    }
  }
}

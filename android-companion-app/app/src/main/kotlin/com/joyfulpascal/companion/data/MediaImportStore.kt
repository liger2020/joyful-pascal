package com.joyfulpascal.companion.data

import android.content.Context
import android.content.SharedPreferences
import android.net.Uri
import android.provider.OpenableColumns
import androidx.core.content.edit
import java.io.File
import java.io.InputStream
import java.io.OutputStream
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.util.UUID
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.withContext
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json

/**
 * Validated atomic importer & storage manager for custom `.vrm` / `.glb` models and `.vrma` dances.
 */
internal class MediaImportStore(
  private val context: Context,
  private val prefs: SharedPreferences,
  private val json: Json,
  private val cryptoManager: CryptoManager,
  private val repoLock: Any,
  private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO
) {

  companion object {
    private const val TAG = "MediaImportStore"
    private const val KEY_IMPORTED_VRMA_DANCES_ENCRYPTED = "imported_vrma_dances_encrypted"
  }

  fun resolveModelLoadTarget(activeModelSource: String): Pair<String, String>? = synchronized(repoLock) {
    val dir = context.filesDir?.let { File(it, "custom_models") }
    DataRepository.resolveModelLoadTarget(activeModelSource, dir)
  }

  suspend fun importCustomModel(uri: Uri): Pair<String, String>? = withContext(ioDispatcher) {
    val dir = File(context.filesDir, "custom_models").apply { mkdirs() }
    val tempFile = File(dir, "import_${System.currentTimeMillis()}_${UUID.randomUUID()}.tmp")
    try {
      ensureActive()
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
      val destFile = File(dir, safeFileName)

      val inputStream = context.contentResolver.openInputStream(uri)
      if (inputStream == null) {
        safeRepoLogW(TAG, "Cannot open input stream for URI: $uri")
        return@withContext null
      }

      // Stream & validate up to 100 MB SAF payload into temp staging OUTSIDE repoLock (prevents ANR).
      val (accepted, totalBytes) = inputStream.use { input ->
        tempFile.outputStream().use { output ->
          DataRepository.copyAndValidateModelStream(input, output)
        }
      }

      ensureActive()

      if (!accepted) {
        safeRepoLogW(
          TAG,
          "Aborting model import: invalid glTF magic header or size ($totalBytes bytes) exceeds limit (${DataRepository.MAX_MODEL_BYTES} bytes)"
        )
        return@withContext null
      }

      // Lock ONLY for the brief atomic swap into final storage.
      synchronized(repoLock) {
        File(dir, "user_loaded_model.vrm").delete()
        File(dir, "user_loaded_model.glb").delete()

        if (!tempFile.renameTo(destFile)) {
          tempFile.copyTo(destFile, overwrite = true)
        }
      }

      val webUrl = "https://appassets.androidplatform.net/custom-models/$safeFileName?t=${System.currentTimeMillis()}"
      Pair(webUrl, displayName)
    } catch (e: CancellationException) {
      throw e
    } catch (e: Exception) {
      safeRepoLogW(TAG, "Failed to import custom model from URI: $uri", e)
      null
    } finally {
      if (tempFile.exists()) {
        runCatching { tempFile.delete() }
      }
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

  internal fun saveImportedVrmaDancesLocked(dances: List<ImportedVrmaDance>) = synchronized(repoLock) {
    val kept = dances.take(24)
    val keptFileNames = kept.map { File(it.fileName).name }.toSet()
    val evicted = dances.drop(24)
    if (evicted.isNotEmpty()) {
      val dir = customDancesDirectory()
      for (oldDance in evicted) {
        val cleanName = File(oldDance.fileName).name
        if (cleanName.isNotEmpty() && cleanName !in keptFileNames) {
          val file = File(dir, cleanName)
          if (file.exists()) {
            file.delete()
          }
        }
      }
    }
    val encrypted = cryptoManager.encryptOrNull(json.encodeToString(kept))
    if (encrypted == null) {
      safeRepoLogW(TAG, "Refusing to persist plaintext imported VRMA dance index: encryption unavailable")
      return@synchronized
    }
    prefs.edit { putString(KEY_IMPORTED_VRMA_DANCES_ENCRYPTED, encrypted) }
  }

  suspend fun importVrmaDance(uri: Uri): Pair<ImportedVrmaDance, String>? = withContext(ioDispatcher) {
    val dir = customDancesDirectory()
    val nowMs = System.currentTimeMillis()
    val tempFile = File(dir, "vrma_${nowMs}_${UUID.randomUUID()}.tmp")
    try {
      ensureActive()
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
      val shortUuid = UUID.randomUUID().toString().take(8)
      val safeFileName = "dance_${nowMs}_${slug}_$shortUuid.vrma"
      val destFile = File(dir, safeFileName)

      val inputStream = context.contentResolver.openInputStream(uri) ?: return@withContext null
      val result = inputStream.use { input ->
        tempFile.outputStream().use { output ->
          VrmaDanceValidator.validateVrmaStream(input, output)
        }
      }
      ensureActive()

      if (!result.isValid) {
        safeRepoLogW(TAG, "Aborting VRMA import: ${result.errorMessage}")
        return@withContext null
      }

      val entry = ImportedVrmaDance(
        id = UUID.randomUUID().toString(),
        displayName = baseLabel,
        fileName = safeFileName,
        fileBytes = result.totalBytes,
        importedAtMs = nowMs
      )

      synchronized(repoLock) {
        if (!tempFile.renameTo(destFile)) {
          tempFile.copyTo(destFile, overwrite = true)
        }
        val updated = (listOf(entry) + loadImportedVrmaDances()).distinctBy { it.fileName }
        saveImportedVrmaDancesLocked(updated)
      }

      Pair(entry, buildCustomDanceUrl(safeFileName))
    } catch (e: CancellationException) {
      throw e
    } catch (e: Exception) {
      safeRepoLogW(TAG, "Failed to import VRMA dance from URI: $uri", e)
      null
    } finally {
      if (tempFile.exists()) {
        runCatching { tempFile.delete() }
      }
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

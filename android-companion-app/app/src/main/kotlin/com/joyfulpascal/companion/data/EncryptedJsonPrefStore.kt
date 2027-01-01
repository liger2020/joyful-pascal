package com.joyfulpascal.companion.data

import android.content.SharedPreferences
import androidx.core.content.edit
import kotlinx.serialization.KSerializer
import kotlinx.serialization.json.Json

/**
 * Shared fail-closed AES-256-GCM encrypted JSON SharedPreferences store.
 *
 * Enforces the strictest security invariant uniformly across all sidecar preference stores:
 * - Zero plaintext writes: refuses write and throws [IllegalStateException] if encryption fails.
 * - Fail-closed overwrite-guard: refuses to overwrite any existing unencrypted or undecryptable
 *   entry (both on fresh store instances before load and after transient decrypt failure) so
 *   AndroidKeyStore errors or tampered plaintext never silently erase user state.
 * - Consistent [safeRepoLogW] warning on decode/decrypt fallback.
 */
class EncryptedJsonPrefStore<T>(
  private val prefs: SharedPreferences,
  private val json: Json,
  private val cryptoManager: CryptoManager,
  private val repoLock: Any,
  private val prefKey: String,
  private val serializer: KSerializer<T>,
  private val logTag: String,
  private val defaultFactory: () -> T,
  private val sanitize: (T) -> T,
  private val encryptFn: (String) -> String? = { cryptoManager.encryptOrNull(it) },
  private val decryptFn: (String) -> String? = defaultDecryptFn(cryptoManager)
) {
  companion object {
    fun defaultDecryptFn(cryptoManager: CryptoManager): (String) -> String? = { raw ->
      runCatching {
        val dec = cryptoManager.decrypt(raw)
        if (cryptoManager.isEncrypted(dec) || dec.isBlank()) null else dec
      }.getOrNull()
    }
  }

  @Volatile private var decryptBlocked: Boolean = false

  fun load(): T = synchronized(repoLock) { loadLocked() }

  internal fun loadLocked(): T {
    val raw = prefs.getString(prefKey, null)
    if (raw.isNullOrBlank()) {
      decryptBlocked = false
      return sanitize(defaultFactory())
    }
    if (!cryptoManager.isEncrypted(raw)) {
      decryptBlocked = true
      safeRepoLogW(logTag, "Refusing unencrypted entry for $prefKey; returning fail-closed defaults")
      return sanitize(defaultFactory())
    }
    val plain = decryptFn(raw)
    if (plain.isNullOrBlank() || cryptoManager.isEncrypted(plain)) {
      decryptBlocked = true
      safeRepoLogW(logTag, "Failed decrypting $prefKey; returning fail-closed defaults")
      return sanitize(defaultFactory())
    }
    decryptBlocked = false
    return runCatching {
      sanitize(json.decodeFromString(serializer, plain))
    }.getOrElse { e ->
      safeRepoLogW(logTag, "Failed decoding $prefKey; returning defaults", e)
      sanitize(defaultFactory())
    }
  }

  internal fun encryptOrThrow(value: T): Pair<T, String> {
    val safe = sanitize(value)
    val encrypted = encryptFn(json.encodeToString(serializer, safe))
      ?: throw IllegalStateException("Fail-closed AES-256-GCM encryption failed for $logTag; refusing plaintext write.")
    return safe to encrypted
  }

  fun save(value: T): T = synchronized(repoLock) { saveLocked(value) }

  internal fun saveLocked(value: T): T {
    val existing = prefs.getString(prefKey, null)
    if (!existing.isNullOrBlank()) {
      val existingPlain = if (cryptoManager.isEncrypted(existing)) decryptFn(existing) else null
      if (existingPlain.isNullOrBlank() || cryptoManager.isEncrypted(existingPlain)) {
        decryptBlocked = true
        throw IllegalStateException("Fail-closed: refusing to overwrite undecryptable or unencrypted $logTag ($prefKey).")
      }
      decryptBlocked = false
    } else if (decryptBlocked) {
      decryptBlocked = false
    }
    val (safe, encrypted) = encryptOrThrow(value)
    prefs.edit { putString(prefKey, encrypted) }
    return safe
  }

  fun mergeAndSave(mergeFn: (T) -> T): T = synchronized(repoLock) {
    val latestLocal = loadLocked()
    if (decryptBlocked) {
      throw IllegalStateException("Fail-closed: refusing to merge/overwrite $logTag after transient decrypt failure.")
    }
    saveLocked(mergeFn(latestLocal))
  }
}

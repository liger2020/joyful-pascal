package com.joyfulpascal.companion.data

import android.content.SharedPreferences
import androidx.core.content.edit
import com.joyfulpascal.companion.ai.GentleSensePreferences
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json

/**
 * Round 2 (#23 / F4): Fail-closed AES-256-GCM sidecar store for Gentle Sense opt-in preferences ONLY.
 * Strictly zero biometric samples, audio frames, or timestamps are ever persisted on disk.
 * Tracks [decryptBlocked] so transient AndroidKeyStore errors never overwrite saved preferences.
 */
internal class GentleSenseStoreManager(
  private val prefs: SharedPreferences,
  private val json: Json,
  private val cryptoManager: CryptoManager,
  private val repoLock: Any,
  private val encryptFn: (String) -> String? = cryptoManager::encryptOrNull
) {
  @Volatile private var decryptBlocked: Boolean = false

  fun loadPreferences(): GentleSensePreferences = synchronized(repoLock) {
    val encrypted = prefs.getString(KEY_GENTLE_SENSE_PREFS, null)
      ?: return@synchronized GentleSensePreferences().sanitized().also { decryptBlocked = false }
    runCatching {
      val decrypted = cryptoManager.decrypt(encrypted)
      if (cryptoManager.isEncrypted(decrypted) || decrypted.isBlank()) {
        decryptBlocked = true
        GentleSensePreferences().sanitized()
      } else {
        decryptBlocked = false
        json.decodeFromString<GentleSensePreferences>(decrypted).sanitized()
      }
    }.getOrElse { e ->
      decryptBlocked = true
      safeRepoLogW(TAG, "Failed decoding GentleSensePreferences; fail-closed read-only defaults", e)
      GentleSensePreferences().sanitized()
    }
  }

  fun savePreferences(preferences: GentleSensePreferences): GentleSensePreferences = synchronized(repoLock) {
    if (decryptBlocked) {
      throw IllegalStateException("Refusing to overwrite GentleSensePreferences after transient decrypt failure.")
    }
    val safe = preferences.sanitized()
    val encrypted = encryptFn(json.encodeToString(safe))
      ?: throw IllegalStateException("Fail-closed AES-256-GCM encryption failed for GentleSensePreferences; refusing plaintext write.")
    prefs.edit { putString(KEY_GENTLE_SENSE_PREFS, encrypted) }
    safe
  }

  companion object {
    private const val TAG = "GentleSenseStoreManager"
    const val KEY_GENTLE_SENSE_PREFS = "f4_gentle_sense_prefs_v1"
  }
}

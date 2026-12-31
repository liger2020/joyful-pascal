package com.joyfulpascal.companion.data

import android.content.SharedPreferences
import com.joyfulpascal.companion.ai.SingingV2Preferences
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json

/**
 * Fail-closed AES-256-GCM store for Feature #9 (U9) Neural SVS 2.0 & Sequential Squad Harmony.
 * STRICT PRIVACY & SAFETY INVARIANT: Persists user harmony/timbre/duet preferences ONLY —
 * zero microphone PCM, zero audio recordings, and zero third-party voice-cloning paths.
 */
class SingingV2StoreManager(
  private val prefs: SharedPreferences,
  private val json: Json,
  private val cryptoManager: CryptoManager,
  private val repoLock: Any,
  private val encryptFn: (String) -> String? = { cryptoManager.encryptOrNull(it) },
  private val decryptFn: (String) -> String? = { raw ->
    runCatching {
      val dec = cryptoManager.decrypt(raw)
      if (cryptoManager.isEncrypted(dec) || dec.isBlank()) null else dec
    }.getOrNull()
  }
) {
  companion object {
    const val KEY_SINGING_V2_PREFS = "miyuki_singing_v2_prefs_v1"
  }

  @Volatile private var decryptBlocked = false

  fun loadPreferences(): SingingV2Preferences = synchronized(repoLock) {
    val raw = prefs.getString(KEY_SINGING_V2_PREFS, null)
    if (raw.isNullOrBlank()) return@synchronized SingingV2Preferences().sanitized()
    if (!cryptoManager.isEncrypted(raw)) {
      decryptBlocked = true
      return@synchronized SingingV2Preferences().sanitized()
    }
    val plain = decryptFn(raw)
    if (plain == null) {
      decryptBlocked = true
      return@synchronized SingingV2Preferences().sanitized()
    }
    decryptBlocked = false
    runCatching { json.decodeFromString<SingingV2Preferences>(plain).sanitized() }
      .getOrElse { SingingV2Preferences().sanitized() }
  }

  fun savePreferences(preferences: SingingV2Preferences): SingingV2Preferences = synchronized(repoLock) {
    val safe = preferences.sanitized()
    // Always inspect existing persisted value fail-closed (even if loadPreferences() has not run yet)
    val existing = prefs.getString(KEY_SINGING_V2_PREFS, null)
    if (!existing.isNullOrBlank()) {
      if (!cryptoManager.isEncrypted(existing) || decryptFn(existing) == null) {
        decryptBlocked = true
        throw IllegalStateException("Fail-closed: refusing to overwrite undecryptable or unencrypted Singing V2 preferences.")
      }
      decryptBlocked = false
    }
    val payload = json.encodeToString(safe)
    val encrypted = encryptFn(payload)
      ?: throw IllegalStateException("Fail-closed: refusing plaintext write for Singing V2 preferences.")
    prefs.edit().putString(KEY_SINGING_V2_PREFS, encrypted).apply()
    safe
  }
}

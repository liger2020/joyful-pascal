package com.joyfulpascal.companion.data

import android.content.SharedPreferences
import com.joyfulpascal.companion.ai.QuietPulsePreferences
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json

/**
 * Fail-closed AES-256-GCM store for Feature #22 (F2) Quiet Pulse preferences ONLY.
 * STRICT PRIVACY INVARIANT: Zero gesture/haptic telemetry or raw input ever persisted.
 */
class QuietPulseStoreManager(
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
    const val KEY_QUIET_PULSE_PREFS = "miyuki_quiet_pulse_prefs_v1"
  }

  fun loadPreferences(): QuietPulsePreferences = synchronized(repoLock) {
    val raw = prefs.getString(KEY_QUIET_PULSE_PREFS, null)
    if (raw.isNullOrBlank()) return@synchronized QuietPulsePreferences().sanitized()
    if (!cryptoManager.isEncrypted(raw)) return@synchronized QuietPulsePreferences().sanitized()
    val plain = decryptFn(raw) ?: return@synchronized QuietPulsePreferences().sanitized()
    runCatching { json.decodeFromString<QuietPulsePreferences>(plain).sanitized() }
      .getOrElse { QuietPulsePreferences().sanitized() }
  }

  fun savePreferences(preferences: QuietPulsePreferences): QuietPulsePreferences = synchronized(repoLock) {
    val safe = preferences.sanitized()
    val existing = prefs.getString(KEY_QUIET_PULSE_PREFS, null)
    if (!existing.isNullOrBlank()) {
      val existingDec = if (cryptoManager.isEncrypted(existing)) decryptFn(existing) else null
      if (existingDec.isNullOrBlank() || cryptoManager.isEncrypted(existingDec)) {
        throw IllegalStateException("Fail-closed: refusing to overwrite undecryptable or unencrypted Quiet Pulse prefs.")
      }
    }
    val payload = json.encodeToString(safe)
    val encrypted = encryptFn(payload)
      ?: throw IllegalStateException("Fail-closed: refusing plaintext write for Quiet Pulse prefs.")
    prefs.edit().putString(KEY_QUIET_PULSE_PREFS, encrypted).apply()
    safe
  }
}

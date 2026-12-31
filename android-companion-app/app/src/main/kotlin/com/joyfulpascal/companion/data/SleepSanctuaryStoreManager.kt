package com.joyfulpascal.companion.data

import android.content.SharedPreferences
import com.joyfulpascal.companion.ai.SleepSanctuaryPreferences
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json

/**
 * Fail-closed AES-256-GCM store for Feature #17 (C6) Bio-Synchronized ASMR Sleep Sanctuary.
 * STRICT PRIVACY INVARIANT: Persists user cadence & timer preferences ONLY —
 * zero raw biometrics, zero HRV/HR samples, zero mic RMS history, and zero session logs.
 */
class SleepSanctuaryStoreManager(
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
    const val KEY_SLEEP_SANCTUARY_PREFS = "miyuki_sleep_sanctuary_prefs_v1"
  }

  @Volatile private var decryptBlocked = false

  fun loadPreferences(): SleepSanctuaryPreferences = synchronized(repoLock) {
    val raw = prefs.getString(KEY_SLEEP_SANCTUARY_PREFS, null)
    if (raw.isNullOrBlank()) return@synchronized SleepSanctuaryPreferences().sanitized()
    if (!cryptoManager.isEncrypted(raw)) {
      decryptBlocked = true
      return@synchronized SleepSanctuaryPreferences().sanitized()
    }
    val plain = decryptFn(raw)
    if (plain == null) {
      decryptBlocked = true
      return@synchronized SleepSanctuaryPreferences().sanitized()
    }
    decryptBlocked = false
    runCatching { json.decodeFromString<SleepSanctuaryPreferences>(plain).sanitized() }
      .getOrElse { SleepSanctuaryPreferences().sanitized() }
  }

  fun savePreferences(preferences: SleepSanctuaryPreferences): SleepSanctuaryPreferences = synchronized(repoLock) {
    val safe = preferences.sanitized()
    if (decryptBlocked) {
      val existing = prefs.getString(KEY_SLEEP_SANCTUARY_PREFS, null)
      if (!existing.isNullOrBlank() && cryptoManager.isEncrypted(existing) && decryptFn(existing) == null) {
        throw IllegalStateException("Fail-closed: refusing to overwrite undecryptable Sleep Sanctuary preferences.")
      }
      decryptBlocked = false
    }
    val payload = json.encodeToString(safe)
    val encrypted = encryptFn(payload)
      ?: throw IllegalStateException("Fail-closed: refusing plaintext write for Sleep Sanctuary preferences.")
    prefs.edit().putString(KEY_SLEEP_SANCTUARY_PREFS, encrypted).apply()
    safe
  }
}

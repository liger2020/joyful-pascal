package com.joyfulpascal.companion.data

import android.content.SharedPreferences
import com.joyfulpascal.companion.ai.QuietPulsePreferences
import kotlinx.serialization.json.Json

/**
 * Fail-closed AES-256-GCM store for Feature #22 (F2) Quiet Pulse preferences ONLY.
 * STRICT PRIVACY INVARIANT: Zero gesture/haptic telemetry or raw input ever persisted.
 */
class QuietPulseStoreManager(
  prefs: SharedPreferences,
  json: Json,
  cryptoManager: CryptoManager,
  repoLock: Any,
  encryptFn: (String) -> String? = { cryptoManager.encryptOrNull(it) },
  decryptFn: (String) -> String? = EncryptedJsonPrefStore.defaultDecryptFn(cryptoManager)
) {
  private val store = EncryptedJsonPrefStore(
    prefs, json, cryptoManager, repoLock, KEY_QUIET_PULSE_PREFS,
    QuietPulsePreferences.serializer(), TAG, { QuietPulsePreferences() }, { it.sanitized() },
    encryptFn, decryptFn
  )

  fun loadPreferences(): QuietPulsePreferences = store.load()
  fun savePreferences(preferences: QuietPulsePreferences): QuietPulsePreferences = store.save(preferences)

  companion object {
    private const val TAG = "QuietPulseStoreManager"
    const val KEY_QUIET_PULSE_PREFS = "miyuki_quiet_pulse_prefs_v1"
  }
}

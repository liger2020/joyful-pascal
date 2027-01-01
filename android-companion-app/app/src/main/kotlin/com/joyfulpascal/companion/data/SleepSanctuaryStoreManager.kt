package com.joyfulpascal.companion.data

import android.content.SharedPreferences
import com.joyfulpascal.companion.ai.SleepSanctuaryPreferences
import kotlinx.serialization.json.Json

/**
 * Fail-closed AES-256-GCM store for Feature #17 (C6) Bio-Synchronized ASMR Sleep Sanctuary.
 * STRICT PRIVACY INVARIANT: Persists user cadence & timer preferences ONLY —
 * zero raw biometrics, zero HRV/HR samples, zero mic RMS history, and zero session logs.
 */
class SleepSanctuaryStoreManager(
  prefs: SharedPreferences,
  json: Json,
  cryptoManager: CryptoManager,
  repoLock: Any,
  encryptFn: (String) -> String? = { cryptoManager.encryptOrNull(it) },
  decryptFn: (String) -> String? = EncryptedJsonPrefStore.defaultDecryptFn(cryptoManager)
) {
  private val store = EncryptedJsonPrefStore(
    prefs, json, cryptoManager, repoLock, KEY_SLEEP_SANCTUARY_PREFS,
    SleepSanctuaryPreferences.serializer(), TAG, { SleepSanctuaryPreferences() }, { it.sanitized() },
    encryptFn, decryptFn
  )

  fun loadPreferences(): SleepSanctuaryPreferences = store.load()
  fun savePreferences(preferences: SleepSanctuaryPreferences): SleepSanctuaryPreferences = store.save(preferences)

  companion object {
    private const val TAG = "SleepSanctuaryStoreManager"
    const val KEY_SLEEP_SANCTUARY_PREFS = "miyuki_sleep_sanctuary_prefs_v1"
  }
}

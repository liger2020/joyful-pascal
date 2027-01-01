package com.joyfulpascal.companion.data

import android.content.SharedPreferences
import com.joyfulpascal.companion.ai.SingingV2Preferences
import kotlinx.serialization.json.Json

/**
 * Fail-closed AES-256-GCM store for Feature #9 (U9) Neural SVS 2.0 & Sequential Squad Harmony.
 * STRICT PRIVACY & SAFETY INVARIANT: Persists user harmony/timbre/duet preferences ONLY —
 * zero microphone PCM, zero audio recordings, and zero third-party voice-cloning paths.
 */
class SingingV2StoreManager(
  prefs: SharedPreferences,
  json: Json,
  cryptoManager: CryptoManager,
  repoLock: Any,
  encryptFn: (String) -> String? = { cryptoManager.encryptOrNull(it) },
  decryptFn: (String) -> String? = EncryptedJsonPrefStore.defaultDecryptFn(cryptoManager)
) {
  private val store = EncryptedJsonPrefStore(
    prefs, json, cryptoManager, repoLock, KEY_SINGING_V2_PREFS,
    SingingV2Preferences.serializer(), TAG, { SingingV2Preferences() }, { it.sanitized() },
    encryptFn, decryptFn
  )

  fun loadPreferences(): SingingV2Preferences = store.load()
  fun savePreferences(preferences: SingingV2Preferences): SingingV2Preferences = store.save(preferences)

  companion object {
    private const val TAG = "SingingV2StoreManager"
    const val KEY_SINGING_V2_PREFS = "miyuki_singing_v2_prefs_v1"
  }
}

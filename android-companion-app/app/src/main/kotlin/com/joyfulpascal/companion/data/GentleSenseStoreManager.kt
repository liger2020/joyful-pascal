package com.joyfulpascal.companion.data

import android.content.SharedPreferences
import com.joyfulpascal.companion.ai.GentleSensePreferences
import kotlinx.serialization.json.Json

/**
 * Round 2 (#23 / F4): Fail-closed AES-256-GCM sidecar store for Gentle Sense opt-in preferences ONLY.
 * Strictly zero biometric samples, audio frames, or timestamps are ever persisted on disk.
 */
internal class GentleSenseStoreManager(
  prefs: SharedPreferences,
  json: Json,
  cryptoManager: CryptoManager,
  repoLock: Any,
  encryptFn: (String) -> String? = cryptoManager::encryptOrNull,
  decryptFn: (String) -> String? = EncryptedJsonPrefStore.defaultDecryptFn(cryptoManager)
) {
  private val store = EncryptedJsonPrefStore(
    prefs, json, cryptoManager, repoLock, KEY_GENTLE_SENSE_PREFS,
    GentleSensePreferences.serializer(), TAG, { GentleSensePreferences() }, { it.sanitized() },
    encryptFn, decryptFn
  )

  fun loadPreferences(): GentleSensePreferences = store.load()
  fun savePreferences(preferences: GentleSensePreferences): GentleSensePreferences = store.save(preferences)

  companion object {
    private const val TAG = "GentleSenseStoreManager"
    const val KEY_GENTLE_SENSE_PREFS = "f4_gentle_sense_prefs_v1"
  }
}

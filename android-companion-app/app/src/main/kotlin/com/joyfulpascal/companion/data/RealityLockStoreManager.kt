package com.joyfulpascal.companion.data

import android.content.SharedPreferences
import com.joyfulpascal.companion.ai.RealityLockPreferences
import kotlinx.serialization.json.Json

/**
 * Fail-closed AES-256-GCM store for Feature #16 (C5) Digital Twin Reality Lock preferences ONLY.
 * STRICT PRIVACY INVARIANT: Zero camera frames, zero audio PCM, and zero raw telemetry persisted.
 */
class RealityLockStoreManager(
  prefs: SharedPreferences,
  json: Json,
  cryptoManager: CryptoManager,
  repoLock: Any,
  encryptFn: (String) -> String? = { cryptoManager.encryptOrNull(it) },
  decryptFn: (String) -> String? = EncryptedJsonPrefStore.defaultDecryptFn(cryptoManager)
) {
  private val store = EncryptedJsonPrefStore(
    prefs, json, cryptoManager, repoLock, KEY_REALITY_LOCK_PREFS,
    RealityLockPreferences.serializer(), TAG, { RealityLockPreferences() }, { it.sanitized() },
    encryptFn, decryptFn
  )

  fun loadPreferences(): RealityLockPreferences = store.load()
  fun savePreferences(preferences: RealityLockPreferences): RealityLockPreferences = store.save(preferences)

  companion object {
    private const val TAG = "RealityLockStoreManager"
    const val KEY_REALITY_LOCK_PREFS = "miyuki_reality_lock_prefs_v1"
  }
}

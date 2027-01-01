package com.joyfulpascal.companion.data

import android.content.SharedPreferences
import com.joyfulpascal.companion.ai.DeskWindow3DPreferences
import kotlinx.serialization.json.Json

/**
 * Fail-closed AES-256-GCM store for Feature #21 (F1) Head-Tracked 3D Desk Window preferences ONLY.
 * STRICT PRIVACY INVARIANT: Zero camera frames and zero head-pose telemetry ever persisted.
 */
class DeskWindow3DStoreManager(
  prefs: SharedPreferences,
  json: Json,
  cryptoManager: CryptoManager,
  repoLock: Any,
  encryptFn: (String) -> String? = { cryptoManager.encryptOrNull(it) },
  decryptFn: (String) -> String? = EncryptedJsonPrefStore.defaultDecryptFn(cryptoManager)
) {
  private val store = EncryptedJsonPrefStore(
    prefs, json, cryptoManager, repoLock, KEY_DESK_WINDOW_3D_PREFS,
    DeskWindow3DPreferences.serializer(), TAG, { DeskWindow3DPreferences() }, { it.sanitized() },
    encryptFn, decryptFn
  )

  fun loadPreferences(): DeskWindow3DPreferences = store.load()
  fun savePreferences(preferences: DeskWindow3DPreferences): DeskWindow3DPreferences = store.save(preferences)

  companion object {
    private const val TAG = "DeskWindow3DStoreManager"
    const val KEY_DESK_WINDOW_3D_PREFS = "miyuki_desk_window_3d_prefs_v1"
  }
}

package com.joyfulpascal.companion.data

import android.content.SharedPreferences
import kotlinx.serialization.json.Json

/**
 * Round 3 (#11 / U16): Fail-closed AES-256-GCM sidecar store for Non-Linear MV Timeline 2.0
 * and Photo Studio 2.0 preferences (keeps CompanionSettings strictly at 24 fields).
 */
internal class CinemaStudioStoreManager(
  prefs: SharedPreferences,
  json: Json,
  cryptoManager: CryptoManager,
  repoLock: Any,
  encryptFn: (String) -> String? = cryptoManager::encryptOrNull,
  decryptFn: (String) -> String? = EncryptedJsonPrefStore.defaultDecryptFn(cryptoManager)
) {
  private val store = EncryptedJsonPrefStore(
    prefs, json, cryptoManager, repoLock, KEY_CINEMA_STUDIO_STATE,
    CinemaStudioPrefsState.serializer(), TAG, { CinemaStudioPrefsState() }, { it.sanitized() },
    encryptFn, decryptFn
  )

  fun loadState(): CinemaStudioPrefsState = store.load()
  fun saveState(state: CinemaStudioPrefsState): CinemaStudioPrefsState = store.save(state)

  companion object {
    private const val TAG = "CinemaStudioStoreManager"
    const val KEY_CINEMA_STUDIO_STATE = "miyuki_cinema_studio_state_v1"
  }
}

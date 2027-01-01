package com.joyfulpascal.companion.data

import android.content.SharedPreferences
import com.joyfulpascal.companion.ai.BilingualTheaterStateDto
import kotlinx.serialization.json.Json

/**
 * Fail-closed AES-256-GCM store for Feature #20 (C9) Bilingual EN-JA Roleplay & Lyric-Shadowing Theater.
 * STRICT PRIVACY INVARIANT: Persists lightweight preferences, best phrase scores, and completed scenario IDs ONLY.
 * Zero microphone PCM or audio recordings are persisted to disk.
 */
class BilingualTheaterStoreManager(
  prefs: SharedPreferences,
  json: Json,
  cryptoManager: CryptoManager,
  repoLock: Any,
  encryptFn: (String) -> String? = { cryptoManager.encryptOrNull(it) },
  decryptFn: (String) -> String? = EncryptedJsonPrefStore.defaultDecryptFn(cryptoManager)
) {
  private val store = EncryptedJsonPrefStore(
    prefs, json, cryptoManager, repoLock, KEY_BILINGUAL_THEATER_STATE,
    BilingualTheaterStateDto.serializer(), TAG, { BilingualTheaterStateDto() }, { it.sanitized() },
    encryptFn, decryptFn
  )

  fun loadState(): BilingualTheaterStateDto = store.load()
  fun saveState(state: BilingualTheaterStateDto): BilingualTheaterStateDto = store.save(state)

  companion object {
    private const val TAG = "BilingualTheaterStoreManager"
    const val KEY_BILINGUAL_THEATER_STATE = "miyuki_bilingual_theater_state_v1"
  }
}

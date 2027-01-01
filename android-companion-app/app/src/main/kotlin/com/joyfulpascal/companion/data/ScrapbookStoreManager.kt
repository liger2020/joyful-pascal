package com.joyfulpascal.companion.data

import android.content.SharedPreferences
import kotlinx.serialization.json.Json

/**
 * Fail-closed AES-256-GCM encrypted store for Roadmap #19 (C8) Living Memory Scrapbook
 * & Anniversary Episodes state (capped at 24 chapters, preserving tombstones & grow-only
 * redactedMemoryIds for LAN QR Sync).
 */
internal class ScrapbookStoreManager(
  prefs: SharedPreferences,
  json: Json,
  cryptoManager: CryptoManager,
  repoLock: Any,
  encryptFn: (String) -> String? = cryptoManager::encryptOrNull,
  decryptFn: (String) -> String? = EncryptedJsonPrefStore.defaultDecryptFn(cryptoManager)
) {
  private val store = EncryptedJsonPrefStore(
    prefs, json, cryptoManager, repoLock, KEY_SCRAPBOOK_STATE_ENCRYPTED,
    ScrapbookState.serializer(), TAG, ScrapbookState::createDefault, ScrapbookState::sanitize,
    encryptFn, decryptFn
  )

  fun loadState(): ScrapbookState = store.load()
  internal fun loadStateLocked(): ScrapbookState = store.loadLocked()
  internal fun encryptOrThrow(state: ScrapbookState): Pair<ScrapbookState, String> = store.encryptOrThrow(state)
  fun saveState(state: ScrapbookState): ScrapbookState = store.save(state)
  internal fun saveStateLocked(state: ScrapbookState): ScrapbookState = store.saveLocked(state)

  companion object {
    private const val TAG = "ScrapbookStoreManager"
    const val KEY_SCRAPBOOK_STATE_ENCRYPTED = "scrapbook_state_encrypted"
  }
}

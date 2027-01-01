package com.joyfulpascal.companion.data

import android.content.SharedPreferences
import kotlinx.serialization.json.Json

/**
 * Fail-closed AES-256-GCM encrypted store for Roadmap #5 (C1) Socratic Chalkboard Debate Team state
 * and synced takeaways (capped at 24 takeaways, preserving tombstones for LAN QR Sync).
 */
internal class SocraticDebateStoreManager(
  prefs: SharedPreferences,
  json: Json,
  cryptoManager: CryptoManager,
  repoLock: Any,
  encryptFn: (String) -> String? = cryptoManager::encryptOrNull,
  decryptFn: (String) -> String? = EncryptedJsonPrefStore.defaultDecryptFn(cryptoManager)
) {
  private val store = EncryptedJsonPrefStore(
    prefs, json, cryptoManager, repoLock, KEY_SOCRATIC_DEBATE_STATE_ENCRYPTED,
    SocraticDebateState.serializer(), TAG, SocraticDebateState::createDefault, SocraticDebateState::sanitize,
    encryptFn, decryptFn
  )

  fun loadState(): SocraticDebateState = store.load()
  internal fun loadStateLocked(): SocraticDebateState = store.loadLocked()
  internal fun encryptStateOrThrow(state: SocraticDebateState): Pair<SocraticDebateState, String> = store.encryptOrThrow(state)
  fun saveState(state: SocraticDebateState): SocraticDebateState = store.save(state)
  internal fun saveStateLocked(state: SocraticDebateState): SocraticDebateState = store.saveLocked(state)

  companion object {
    private const val TAG = "SocraticDebateStoreManager"
    const val KEY_SOCRATIC_DEBATE_STATE_ENCRYPTED = "socratic_debate_state_encrypted"
  }
}

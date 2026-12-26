package com.joyfulpascal.companion.data

import android.content.SharedPreferences
import androidx.core.content.edit
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json

/**
 * Fail-closed AES-256-GCM encrypted store for Roadmap #5 (C1) Socratic Chalkboard Debate Team state
 * and synced takeaways (capped at 24 takeaways, preserving tombstones for LAN QR Sync).
 */
internal class SocraticDebateStoreManager(
  private val prefs: SharedPreferences,
  private val json: Json,
  private val cryptoManager: CryptoManager,
  private val repoLock: Any
) {

  companion object {
    private const val TAG = "SocraticDebateStoreManager"
    const val KEY_SOCRATIC_DEBATE_STATE_ENCRYPTED = "socratic_debate_state_encrypted"
  }

  fun loadState(): SocraticDebateState = synchronized(repoLock) { loadStateLocked() }

  internal fun loadStateLocked(): SocraticDebateState {
    val encrypted = prefs.getString(KEY_SOCRATIC_DEBATE_STATE_ENCRYPTED, null)
      ?: return SocraticDebateState.createDefault()
    return runCatching {
      val decrypted = cryptoManager.decrypt(encrypted)
      if (cryptoManager.isEncrypted(decrypted) || decrypted.isBlank()) {
        SocraticDebateState.createDefault()
      } else {
        SocraticDebateState.sanitize(json.decodeFromString<SocraticDebateState>(decrypted))
      }
    }.getOrElse { e ->
      safeRepoLogW(TAG, "Failed decoding SocraticDebateState; returning defaults", e)
      SocraticDebateState.createDefault()
    }
  }

  fun saveState(state: SocraticDebateState): SocraticDebateState = synchronized(repoLock) {
    saveStateLocked(state)
  }

  internal fun encryptStateOrThrow(state: SocraticDebateState): Pair<SocraticDebateState, String> {
    val safe = SocraticDebateState.sanitize(state)
    val encrypted = cryptoManager.encryptOrNull(json.encodeToString(safe))
      ?: throw IllegalStateException("Fail-closed encryption failed for SocraticDebateState")
    return safe to encrypted
  }

  internal fun saveStateLocked(state: SocraticDebateState): SocraticDebateState {
    val safe = SocraticDebateState.sanitize(state)
    val encrypted = cryptoManager.encryptOrNull(json.encodeToString(safe))
    if (encrypted == null) {
      safeRepoLogW(TAG, "Fail-closed encryption unavailable for SocraticDebateState; refusing plaintext write.")
      return safe
    }
    prefs.edit { putString(KEY_SOCRATIC_DEBATE_STATE_ENCRYPTED, encrypted) }
    return safe
  }
}

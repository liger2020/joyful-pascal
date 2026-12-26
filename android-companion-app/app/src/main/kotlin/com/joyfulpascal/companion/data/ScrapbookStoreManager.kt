package com.joyfulpascal.companion.data

import android.content.SharedPreferences
import androidx.core.content.edit
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json

/**
 * Fail-closed AES-256-GCM encrypted store for Roadmap #19 (C8) Living Memory Scrapbook
 * & Anniversary Episodes state (capped at 24 chapters, preserving tombstones & grow-only
 * redactedMemoryIds for LAN QR Sync).
 */
internal class ScrapbookStoreManager(
  private val prefs: SharedPreferences,
  private val json: Json,
  private val cryptoManager: CryptoManager,
  private val repoLock: Any,
  private val encryptFn: (String) -> String? = cryptoManager::encryptOrNull
) {

  companion object {
    private const val TAG = "ScrapbookStoreManager"
    const val KEY_SCRAPBOOK_STATE_ENCRYPTED = "scrapbook_state_encrypted"
  }

  fun loadState(): ScrapbookState = synchronized(repoLock) { loadStateLocked() }

  internal fun loadStateLocked(): ScrapbookState {
    val encrypted = prefs.getString(KEY_SCRAPBOOK_STATE_ENCRYPTED, null)
      ?: return ScrapbookState.createDefault()
    return runCatching {
      val decrypted = cryptoManager.decrypt(encrypted)
      if (cryptoManager.isEncrypted(decrypted) || decrypted.isBlank()) {
        ScrapbookState.createDefault()
      } else {
        ScrapbookState.sanitize(json.decodeFromString<ScrapbookState>(decrypted))
      }
    }.getOrElse { e ->
      safeRepoLogW(TAG, "Failed decoding ScrapbookState; returning defaults", e)
      ScrapbookState.createDefault()
    }
  }

  internal fun encryptOrThrow(state: ScrapbookState): Pair<ScrapbookState, String> {
    val safe = ScrapbookState.sanitize(state)
    val encrypted = encryptFn(json.encodeToString(safe))
      ?: throw IllegalStateException("Fail-closed AES-256-GCM encryption failed for ScrapbookState; refusing plaintext write.")
    return safe to encrypted
  }

  fun saveState(state: ScrapbookState): ScrapbookState = synchronized(repoLock) {
    saveStateLocked(state)
  }

  internal fun saveStateLocked(state: ScrapbookState): ScrapbookState {
    val (safe, encrypted) = encryptOrThrow(state)
    prefs.edit { putString(KEY_SCRAPBOOK_STATE_ENCRYPTED, encrypted) }
    return safe
  }

  internal fun writePreEncryptedLocked(encrypted: String) {
    prefs.edit { putString(KEY_SCRAPBOOK_STATE_ENCRYPTED, encrypted) }
  }
}

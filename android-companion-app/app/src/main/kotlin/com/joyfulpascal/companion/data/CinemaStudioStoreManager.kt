package com.joyfulpascal.companion.data

import android.content.SharedPreferences
import androidx.core.content.edit
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json

/**
 * Round 3 (#11 / U16): Fail-closed AES-256-GCM sidecar store for Non-Linear MV Timeline 2.0
 * and Photo Studio 2.0 preferences (keeps CompanionSettings strictly at 24 fields).
 */
internal class CinemaStudioStoreManager(
  private val prefs: SharedPreferences,
  private val json: Json,
  private val cryptoManager: CryptoManager,
  private val repoLock: Any,
  private val encryptFn: (String) -> String? = cryptoManager::encryptOrNull
) {
  fun loadState(): CinemaStudioPrefsState = synchronized(repoLock) {
    val encrypted = prefs.getString(KEY_CINEMA_STUDIO_STATE, null) ?: return@synchronized CinemaStudioPrefsState()
    runCatching {
      val decrypted = cryptoManager.decrypt(encrypted)
      if (cryptoManager.isEncrypted(decrypted) || decrypted.isBlank()) {
        CinemaStudioPrefsState()
      } else {
        json.decodeFromString<CinemaStudioPrefsState>(decrypted).sanitized()
      }
    }.getOrElse { e ->
      safeRepoLogW(TAG, "Failed decoding CinemaStudioPrefsState; returning defaults", e)
      CinemaStudioPrefsState()
    }
  }

  fun saveState(state: CinemaStudioPrefsState): CinemaStudioPrefsState = synchronized(repoLock) {
    val safe = state.sanitized()
    val encrypted = encryptFn(json.encodeToString(safe))
      ?: throw IllegalStateException("Fail-closed AES-256-GCM encryption failed for CinemaStudioPrefsState; refusing plaintext write.")
    prefs.edit { putString(KEY_CINEMA_STUDIO_STATE, encrypted) }
    safe
  }

  companion object {
    private const val TAG = "CinemaStudioStoreManager"
    const val KEY_CINEMA_STUDIO_STATE = "miyuki_cinema_studio_state_v1"
  }
}

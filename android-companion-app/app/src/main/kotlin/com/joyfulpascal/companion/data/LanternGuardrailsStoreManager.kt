package com.joyfulpascal.companion.data

import android.content.SharedPreferences
import androidx.core.content.edit
import com.joyfulpascal.companion.ai.LanternGuardrailsSolver
import com.joyfulpascal.companion.ai.LanternGuardrailsState
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json

/**
 * Round 1 (#24 / F5): Sidecar Lantern Guardrails preferences & PII-free audit log persisted in
 * fail-closed AES-256-GCM encrypted SharedPreferences so [CompanionSettings] stays locked at 24 fields.
 * Tracks [decryptBlocked] so transient AndroidKeyStore failures never overwrite saved user state.
 */
internal class LanternGuardrailsStoreManager(
  private val prefs: SharedPreferences,
  private val json: Json,
  private val cryptoManager: CryptoManager,
  private val repoLock: Any,
  private val encryptFn: (String) -> String? = cryptoManager::encryptOrNull
) {
  @Volatile private var decryptBlocked: Boolean = false

  fun loadState(): LanternGuardrailsState = synchronized(repoLock) {
    val encrypted = prefs.getString(KEY_LANTERN_GUARDRAILS_STATE, null)
      ?: return@synchronized LanternGuardrailsState().sanitized().also { decryptBlocked = false }
    runCatching {
      val decrypted = cryptoManager.decrypt(encrypted)
      if (cryptoManager.isEncrypted(decrypted) || decrypted.isBlank()) {
        decryptBlocked = true
        LanternGuardrailsState().sanitized()
      } else {
        decryptBlocked = false
        json.decodeFromString<LanternGuardrailsState>(decrypted).sanitized()
      }
    }.getOrElse { e ->
      decryptBlocked = true
      safeRepoLogW(TAG, "Failed decoding LanternGuardrailsState; fail-closed read-only defaults", e)
      LanternGuardrailsState().sanitized()
    }
  }

  fun saveState(state: LanternGuardrailsState): LanternGuardrailsState = synchronized(repoLock) {
    if (decryptBlocked) {
      throw IllegalStateException("Refusing to overwrite LanternGuardrailsState after transient decrypt failure.")
    }
    val safe = state.sanitized()
    val encrypted = encryptFn(json.encodeToString(safe))
      ?: throw IllegalStateException("Fail-closed AES-256-GCM encryption failed for LanternGuardrailsState; refusing plaintext write.")
    prefs.edit { putString(KEY_LANTERN_GUARDRAILS_STATE, encrypted) }
    safe
  }

  fun mergeAndSaveState(remote: LanternGuardrailsState): LanternGuardrailsState = synchronized(repoLock) {
    val latestLocal = loadState()
    if (decryptBlocked) {
      throw IllegalStateException("Refusing to merge/overwrite LanternGuardrailsState after transient decrypt failure.")
    }
    val merged = LanternGuardrailsSolver.mergeState(latestLocal, remote)
    saveState(merged)
  }

  companion object {
    private const val TAG = "LanternGuardrailsStoreManager"
    const val KEY_LANTERN_GUARDRAILS_STATE = "f5_lantern_guardrails_state_v1"
  }
}

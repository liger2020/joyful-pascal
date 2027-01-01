package com.joyfulpascal.companion.data

import android.content.SharedPreferences
import com.joyfulpascal.companion.ai.LanternGuardrailsSolver
import com.joyfulpascal.companion.ai.LanternGuardrailsState
import kotlinx.serialization.json.Json

/**
 * Round 1 (#24 / F5): Sidecar Lantern Guardrails preferences & PII-free audit log persisted in
 * fail-closed AES-256-GCM encrypted SharedPreferences so [CompanionSettings] stays locked at 24 fields.
 */
internal class LanternGuardrailsStoreManager(
  prefs: SharedPreferences,
  json: Json,
  cryptoManager: CryptoManager,
  repoLock: Any,
  encryptFn: (String) -> String? = cryptoManager::encryptOrNull,
  decryptFn: (String) -> String? = EncryptedJsonPrefStore.defaultDecryptFn(cryptoManager)
) {
  private val store = EncryptedJsonPrefStore(
    prefs, json, cryptoManager, repoLock, KEY_LANTERN_GUARDRAILS_STATE,
    LanternGuardrailsState.serializer(), TAG, { LanternGuardrailsState() }, { it.sanitized() },
    encryptFn, decryptFn
  )

  fun loadState(): LanternGuardrailsState = store.load()
  fun saveState(state: LanternGuardrailsState): LanternGuardrailsState = store.save(state)
  fun mergeAndSaveState(remote: LanternGuardrailsState): LanternGuardrailsState =
    store.mergeAndSave { local -> LanternGuardrailsSolver.mergeState(local, remote) }

  companion object {
    private const val TAG = "LanternGuardrailsStoreManager"
    const val KEY_LANTERN_GUARDRAILS_STATE = "f5_lantern_guardrails_state_v1"
  }
}

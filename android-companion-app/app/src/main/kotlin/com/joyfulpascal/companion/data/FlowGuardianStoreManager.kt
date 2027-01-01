package com.joyfulpascal.companion.data

import android.content.SharedPreferences
import com.joyfulpascal.companion.ai.FlowGuardianPreferences
import com.joyfulpascal.companion.ai.FlowGuardianSolver
import com.joyfulpascal.companion.ai.FlowShieldWidgetSnapshot
import kotlinx.serialization.json.Json

/**
 * Fail-closed AES-256-GCM store for Feature #14 (C2) Deep-Work Flow Guardian preferences
 * and strictly PII-free FlowShieldWidgetSnapshot.
 * Armed flag is NEVER persisted; zero window titles, repo paths, or calendar text ever stored.
 */
class FlowGuardianStoreManager(
  prefs: SharedPreferences,
  json: Json,
  cryptoManager: CryptoManager,
  repoLock: Any,
  encryptFn: (String) -> String? = { cryptoManager.encryptOrNull(it) },
  decryptFn: (String) -> String? = EncryptedJsonPrefStore.defaultDecryptFn(cryptoManager)
) {
  private val prefsStore = EncryptedJsonPrefStore(
    prefs, json, cryptoManager, repoLock, KEY_FLOW_GUARDIAN_PREFS,
    FlowGuardianPreferences.serializer(), TAG, { FlowGuardianPreferences() }, { it.sanitized() },
    encryptFn, decryptFn
  )

  private val snapshotStore = EncryptedJsonPrefStore(
    prefs, json, cryptoManager, repoLock, KEY_FLOW_SHIELD_SNAPSHOT,
    FlowShieldWidgetSnapshot.serializer(), TAG, { FlowShieldWidgetSnapshot() }, { it.sanitized() },
    encryptFn, decryptFn
  )

  fun loadPreferences(): FlowGuardianPreferences = prefsStore.load()
  fun savePreferences(preferences: FlowGuardianPreferences): FlowGuardianPreferences = prefsStore.save(preferences)
  fun loadWidgetSnapshot(): FlowShieldWidgetSnapshot = snapshotStore.load()
  fun saveWidgetSnapshot(snapshot: FlowShieldWidgetSnapshot): FlowShieldWidgetSnapshot = snapshotStore.save(snapshot)
  fun mergeAndSaveWidgetSnapshot(remote: FlowShieldWidgetSnapshot): FlowShieldWidgetSnapshot =
    snapshotStore.mergeAndSave { local -> FlowGuardianSolver.mergeWidgetSnapshots(local, remote) }

  companion object {
    private const val TAG = "FlowGuardianStoreManager"
    const val KEY_FLOW_GUARDIAN_PREFS = "miyuki_flow_guardian_prefs_v1"
    const val KEY_FLOW_SHIELD_SNAPSHOT = "miyuki_flow_shield_snapshot_v1"
  }
}

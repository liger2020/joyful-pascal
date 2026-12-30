package com.joyfulpascal.companion.data

import android.content.SharedPreferences
import com.joyfulpascal.companion.ai.FlowGuardianPreferences
import com.joyfulpascal.companion.ai.FlowGuardianSolver
import com.joyfulpascal.companion.ai.FlowShieldWidgetSnapshot
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json

/**
 * Fail-closed AES-256-GCM store for Feature #14 (C2) Deep-Work Flow Guardian preferences
 * and strictly PII-free FlowShieldWidgetSnapshot.
 * Armed flag is NEVER persisted; zero window titles, repo paths, or calendar text ever stored.
 */
class FlowGuardianStoreManager(
  private val prefs: SharedPreferences,
  private val json: Json,
  private val cryptoManager: CryptoManager,
  private val repoLock: Any,
  private val encryptFn: (String) -> String? = { cryptoManager.encryptOrNull(it) },
  private val decryptFn: (String) -> String? = { raw ->
    runCatching {
      val dec = cryptoManager.decrypt(raw)
      if (cryptoManager.isEncrypted(dec) || dec.isBlank()) null else dec
    }.getOrNull()
  }
) {
  companion object {
    const val KEY_FLOW_GUARDIAN_PREFS = "miyuki_flow_guardian_prefs_v1"
    const val KEY_FLOW_SHIELD_SNAPSHOT = "miyuki_flow_shield_snapshot_v1"
  }

  @Volatile private var decryptBlocked = false

  fun loadPreferences(): FlowGuardianPreferences = synchronized(repoLock) {
    val raw = prefs.getString(KEY_FLOW_GUARDIAN_PREFS, null)
    if (raw.isNullOrBlank()) return@synchronized FlowGuardianPreferences().sanitized()
    if (!cryptoManager.isEncrypted(raw)) {
      decryptBlocked = true
      return@synchronized FlowGuardianPreferences().sanitized()
    }
    val plain = decryptFn(raw)
    if (plain == null) {
      decryptBlocked = true
      return@synchronized FlowGuardianPreferences().sanitized()
    }
    decryptBlocked = false
    runCatching { json.decodeFromString<FlowGuardianPreferences>(plain).sanitized() }
      .getOrElse { FlowGuardianPreferences().sanitized() }
  }

  fun savePreferences(preferences: FlowGuardianPreferences): FlowGuardianPreferences = synchronized(repoLock) {
    val safe = preferences.sanitized()
    if (decryptBlocked) {
      val existing = prefs.getString(KEY_FLOW_GUARDIAN_PREFS, null)
      if (!existing.isNullOrBlank() && cryptoManager.isEncrypted(existing) && decryptFn(existing) == null) {
        throw IllegalStateException("Fail-closed: refusing to overwrite undecryptable Flow Guardian preferences.")
      }
      decryptBlocked = false
    }
    val payload = json.encodeToString(safe)
    val encrypted = encryptFn(payload)
      ?: throw IllegalStateException("Fail-closed: refusing plaintext write for Flow Guardian preferences.")
    prefs.edit().putString(KEY_FLOW_GUARDIAN_PREFS, encrypted).apply()
    safe
  }

  fun loadWidgetSnapshot(): FlowShieldWidgetSnapshot = synchronized(repoLock) {
    val raw = prefs.getString(KEY_FLOW_SHIELD_SNAPSHOT, null)
    if (raw.isNullOrBlank()) return@synchronized FlowShieldWidgetSnapshot().sanitized()
    val plain = if (cryptoManager.isEncrypted(raw)) decryptFn(raw) else null
    if (plain.isNullOrBlank()) return@synchronized FlowShieldWidgetSnapshot().sanitized()
    runCatching { json.decodeFromString<FlowShieldWidgetSnapshot>(plain).sanitized() }
      .getOrElse { FlowShieldWidgetSnapshot().sanitized() }
  }

  fun saveWidgetSnapshot(snapshot: FlowShieldWidgetSnapshot): FlowShieldWidgetSnapshot = synchronized(repoLock) {
    val safe = snapshot.sanitized()
    val payload = json.encodeToString(safe)
    val encrypted = encryptFn(payload)
      ?: throw IllegalStateException("Fail-closed: refusing plaintext write for Flow Shield snapshot.")
    prefs.edit().putString(KEY_FLOW_SHIELD_SNAPSHOT, encrypted).apply()
    safe
  }

  fun mergeAndSaveWidgetSnapshot(remote: FlowShieldWidgetSnapshot): FlowShieldWidgetSnapshot = synchronized(repoLock) {
    val local = loadWidgetSnapshot()
    val merged = FlowGuardianSolver.mergeWidgetSnapshots(local, remote)
    saveWidgetSnapshot(merged)
  }
}

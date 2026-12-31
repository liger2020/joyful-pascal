package com.joyfulpascal.companion.data

import android.content.SharedPreferences
import com.joyfulpascal.companion.ai.RealityLockPreferences
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json

/**
 * Fail-closed AES-256-GCM store for Feature #16 (C5) Digital Twin Reality Lock preferences ONLY.
 * STRICT PRIVACY INVARIANT: Zero camera frames, zero audio PCM, and zero raw telemetry persisted.
 */
class RealityLockStoreManager(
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
    const val KEY_REALITY_LOCK_PREFS = "miyuki_reality_lock_prefs_v1"
  }

  fun loadPreferences(): RealityLockPreferences = synchronized(repoLock) {
    val raw = prefs.getString(KEY_REALITY_LOCK_PREFS, null)
    if (raw.isNullOrBlank()) return@synchronized RealityLockPreferences().sanitized()
    if (!cryptoManager.isEncrypted(raw)) return@synchronized RealityLockPreferences().sanitized()
    val plain = decryptFn(raw) ?: return@synchronized RealityLockPreferences().sanitized()
    runCatching { json.decodeFromString<RealityLockPreferences>(plain).sanitized() }
      .getOrElse { RealityLockPreferences().sanitized() }
  }

  fun savePreferences(preferences: RealityLockPreferences): RealityLockPreferences = synchronized(repoLock) {
    val safe = preferences.sanitized()
    val existing = prefs.getString(KEY_REALITY_LOCK_PREFS, null)
    if (!existing.isNullOrBlank()) {
      if (!cryptoManager.isEncrypted(existing) || decryptFn(existing) == null) {
        throw IllegalStateException("Fail-closed: refusing to overwrite undecryptable or unencrypted Reality Lock prefs.")
      }
    }
    val payload = json.encodeToString(safe)
    val encrypted = encryptFn(payload)
      ?: throw IllegalStateException("Fail-closed: refusing plaintext write for Reality Lock prefs.")
    prefs.edit().putString(KEY_REALITY_LOCK_PREFS, encrypted).apply()
    safe
  }
}

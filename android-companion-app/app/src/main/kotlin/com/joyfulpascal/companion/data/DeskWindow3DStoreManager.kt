package com.joyfulpascal.companion.data

import android.content.SharedPreferences
import com.joyfulpascal.companion.ai.DeskWindow3DPreferences
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json

/**
 * Fail-closed AES-256-GCM store for Feature #21 (F1) Head-Tracked 3D Desk Window preferences ONLY.
 * STRICT PRIVACY INVARIANT: Zero camera frames and zero head-pose telemetry ever persisted.
 */
class DeskWindow3DStoreManager(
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
    const val KEY_DESK_WINDOW_3D_PREFS = "miyuki_desk_window_3d_prefs_v1"
  }

  fun loadPreferences(): DeskWindow3DPreferences = synchronized(repoLock) {
    val raw = prefs.getString(KEY_DESK_WINDOW_3D_PREFS, null)
    if (raw.isNullOrBlank()) return@synchronized DeskWindow3DPreferences().sanitized()
    if (!cryptoManager.isEncrypted(raw)) return@synchronized DeskWindow3DPreferences().sanitized()
    val plain = decryptFn(raw) ?: return@synchronized DeskWindow3DPreferences().sanitized()
    runCatching { json.decodeFromString<DeskWindow3DPreferences>(plain).sanitized() }
      .getOrElse { DeskWindow3DPreferences().sanitized() }
  }

  fun savePreferences(preferences: DeskWindow3DPreferences): DeskWindow3DPreferences = synchronized(repoLock) {
    val safe = preferences.sanitized()
    val existing = prefs.getString(KEY_DESK_WINDOW_3D_PREFS, null)
    if (!existing.isNullOrBlank()) {
      if (!cryptoManager.isEncrypted(existing) || decryptFn(existing) == null) {
        throw IllegalStateException("Fail-closed: refusing to overwrite undecryptable or unencrypted DeskWindow3D prefs.")
      }
    }
    val payload = json.encodeToString(safe)
    val encrypted = encryptFn(payload)
      ?: throw IllegalStateException("Fail-closed: refusing plaintext write for DeskWindow3D prefs.")
    prefs.edit().putString(KEY_DESK_WINDOW_3D_PREFS, encrypted).apply()
    safe
  }
}

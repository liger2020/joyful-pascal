package com.joyfulpascal.companion.data

import android.content.SharedPreferences
import com.joyfulpascal.companion.ai.BilingualTheaterStateDto
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json

/**
 * Fail-closed AES-256-GCM store for Feature #20 (C9) Bilingual EN-JA Roleplay & Lyric-Shadowing Theater.
 * STRICT PRIVACY INVARIANT: Persists lightweight preferences, best phrase scores, and completed scenario IDs ONLY.
 * Zero microphone PCM or audio recordings are persisted to disk.
 */
class BilingualTheaterStoreManager(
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
    const val KEY_BILINGUAL_THEATER_STATE = "miyuki_bilingual_theater_state_v1"
  }

  fun loadState(): BilingualTheaterStateDto = synchronized(repoLock) {
    val raw = prefs.getString(KEY_BILINGUAL_THEATER_STATE, null)
    if (raw.isNullOrBlank()) return@synchronized BilingualTheaterStateDto().sanitized()
    if (!cryptoManager.isEncrypted(raw)) return@synchronized BilingualTheaterStateDto().sanitized()
    val plain = decryptFn(raw) ?: return@synchronized BilingualTheaterStateDto().sanitized()
    runCatching { json.decodeFromString<BilingualTheaterStateDto>(plain).sanitized() }
      .getOrElse { BilingualTheaterStateDto().sanitized() }
  }

  fun saveState(state: BilingualTheaterStateDto): BilingualTheaterStateDto = synchronized(repoLock) {
    val safe = state.sanitized()
    val existing = prefs.getString(KEY_BILINGUAL_THEATER_STATE, null)
    if (!existing.isNullOrBlank()) {
      if (!cryptoManager.isEncrypted(existing) || decryptFn(existing) == null) {
        throw IllegalStateException("Fail-closed: refusing to overwrite undecryptable or unencrypted Bilingual Theater state.")
      }
    }
    val payload = json.encodeToString(safe)
    val encrypted = encryptFn(payload)
      ?: throw IllegalStateException("Fail-closed: refusing plaintext write for Bilingual Theater state.")
    prefs.edit().putString(KEY_BILINGUAL_THEATER_STATE, encrypted).apply()
    safe
  }
}

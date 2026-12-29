package com.joyfulpascal.companion.data

import android.content.SharedPreferences
import androidx.core.content.edit
import com.joyfulpascal.companion.ai.MoodAtmospherePreset
import com.joyfulpascal.companion.ai.MoodWeatherSolver
import kotlinx.serialization.Serializable
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import kotlin.math.max

/**
 * Round 1 (#42 / C14): Sidecar Mood Weather preferences persisted in fail-closed AES-256-GCM
 * encrypted SharedPreferences so [CompanionSettings] remains strictly locked at 24 fields.
 */
@Serializable
data class MoodWeatherPrefsState(
  val schemaVersion: Int = 1,
  val autoMoodWeatherEnabled: Boolean = false,
  val manualStageLock: Boolean = false,
  val intensityScale: Float = 0.75f,
  val activePreset: String = MoodAtmospherePreset.SereneClear.id,
  val hysteresisSeconds: Double = MoodWeatherSolver.MIN_HYSTERESIS_SECONDS
) {
  fun sanitized(): MoodWeatherPrefsState = copy(
    schemaVersion = 1,
    intensityScale = if (intensityScale.isNaN() || intensityScale.isInfinite()) 0.75f else intensityScale.coerceIn(0f, 1f),
    activePreset = MoodAtmospherePreset.parse(activePreset).id,
    hysteresisSeconds = if (hysteresisSeconds.isNaN() || hysteresisSeconds.isInfinite()) {
      MoodWeatherSolver.MIN_HYSTERESIS_SECONDS
    } else {
      max(MoodWeatherSolver.MIN_HYSTERESIS_SECONDS, hysteresisSeconds)
    }
  )
}

internal class MoodWeatherStoreManager(
  private val prefs: SharedPreferences,
  private val json: Json,
  private val cryptoManager: CryptoManager,
  private val repoLock: Any,
  private val encryptFn: (String) -> String? = cryptoManager::encryptOrNull
) {
  fun loadState(): MoodWeatherPrefsState = synchronized(repoLock) {
    val encrypted = prefs.getString(KEY_MOOD_WEATHER_STATE, null) ?: return@synchronized MoodWeatherPrefsState()
    runCatching {
      val decrypted = cryptoManager.decrypt(encrypted)
      if (cryptoManager.isEncrypted(decrypted) || decrypted.isBlank()) {
        MoodWeatherPrefsState()
      } else {
        json.decodeFromString<MoodWeatherPrefsState>(decrypted).sanitized()
      }
    }.getOrElse { e ->
      safeRepoLogW(TAG, "Failed decoding MoodWeatherPrefsState; returning defaults", e)
      MoodWeatherPrefsState()
    }
  }

  fun saveState(state: MoodWeatherPrefsState): MoodWeatherPrefsState = synchronized(repoLock) {
    val safe = state.sanitized()
    val encrypted = encryptFn(json.encodeToString(safe))
      ?: throw IllegalStateException("Fail-closed AES-256-GCM encryption failed for MoodWeatherPrefsState; refusing plaintext write.")
    prefs.edit { putString(KEY_MOOD_WEATHER_STATE, encrypted) }
    safe
  }

  companion object {
    private const val TAG = "MoodWeatherStoreManager"
    const val KEY_MOOD_WEATHER_STATE = "miyuki_mood_weather_state_v1"
  }
}

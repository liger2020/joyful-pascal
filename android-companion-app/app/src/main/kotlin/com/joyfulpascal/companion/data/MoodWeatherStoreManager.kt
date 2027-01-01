package com.joyfulpascal.companion.data

import android.content.SharedPreferences
import com.joyfulpascal.companion.ai.MoodAtmospherePreset
import com.joyfulpascal.companion.ai.MoodWeatherSolver
import kotlinx.serialization.Serializable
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
  prefs: SharedPreferences,
  json: Json,
  cryptoManager: CryptoManager,
  repoLock: Any,
  encryptFn: (String) -> String? = cryptoManager::encryptOrNull,
  decryptFn: (String) -> String? = EncryptedJsonPrefStore.defaultDecryptFn(cryptoManager)
) {
  private val store = EncryptedJsonPrefStore(
    prefs, json, cryptoManager, repoLock, KEY_MOOD_WEATHER_STATE,
    MoodWeatherPrefsState.serializer(), TAG, { MoodWeatherPrefsState() }, { it.sanitized() },
    encryptFn, decryptFn
  )

  fun loadState(): MoodWeatherPrefsState = store.load()
  fun saveState(state: MoodWeatherPrefsState): MoodWeatherPrefsState = store.save(state)

  companion object {
    private const val TAG = "MoodWeatherStoreManager"
    const val KEY_MOOD_WEATHER_STATE = "miyuki_mood_weather_state_v1"
  }
}

package com.joyfulpascal.companion.data

import android.content.SharedPreferences
import android.util.Log
import androidx.core.content.edit
import com.joyfulpascal.companion.ai.CompanionBondAndRoutineEngine
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json

internal fun safeRepoLogW(tag: String, message: String, throwable: Throwable? = null) {
  try {
    if (throwable != null) {
      Log.w(tag, message, throwable)
    } else {
      Log.w(tag, message)
    }
  } catch (_: Throwable) {
    System.err.println("[$tag] WARN: $message ${throwable?.message ?: ""}")
  }
}

/**
 * Encrypted SharedPreferences persistence for companion settings, soundscape settings,
 * daily focus history, and story arc progress.
 */
internal class SettingsStore(
  private val prefs: SharedPreferences,
  private val json: Json,
  private val cryptoManager: CryptoManager,
  private val repoLock: Any
) {

  companion object {
    private const val TAG = "SettingsStore"
    internal const val KEY_SETTINGS_ENCRYPTED = "companion_settings_encrypted"
    internal const val KEY_SETTINGS_LEGACY_JSON = "companion_settings_json"
    internal const val KEY_DAILY_FOCUS_HISTORY_ENCRYPTED = "daily_focus_history_encrypted"
    internal const val KEY_STORY_ARC_PROGRESS_ENCRYPTED = "story_arc_progress_encrypted"
    private const val KEY_SOUNDSCAPE_SETTINGS_ENCRYPTED = "soundscape_settings_encrypted"
    internal const val KEY_COMPANION_BOND_STATE_ENCRYPTED = "companion_bond_state_encrypted"
    private const val KEY_MOBILE_PLAY_SETTINGS_ENCRYPTED = "mobile_play_settings_encrypted"
    private const val KEY_ECO_LONGEVITY_ENABLED = "f8_eco_longevity_enabled"
    internal const val KEY_CHOREOGRAPHY_COACH_STATE_ENCRYPTED = "c7_choreography_coach_state_encrypted"
    internal const val MAX_DAILY_FOCUS_DAYS = 28
  }

  fun loadSettings(): CompanionSettings = synchronized(repoLock) {
    val encrypted = prefs.getString(KEY_SETTINGS_ENCRYPTED, null)
    if (encrypted != null) {
      return@synchronized try {
        val decrypted = cryptoManager.decrypt(encrypted)
        val decoded = json.decodeFromString<CompanionSettings>(decrypted)
        normalizeSettings(decoded)
      } catch (e: Exception) {
        safeRepoLogW(TAG, "Failed to decode encrypted companion settings, falling back to defaults", e)
        CompanionSettings()
      }
    }

    val legacyRaw = prefs.getString(KEY_SETTINGS_LEGACY_JSON, null)
    if (legacyRaw != null) {
      return@synchronized try {
        val jsonStr = if (cryptoManager.isEncrypted(legacyRaw)) {
          cryptoManager.decrypt(legacyRaw)
        } else {
          legacyRaw
        }
        val settings = json.decodeFromString<CompanionSettings>(jsonStr)
        val normalized = normalizeSettings(settings)
        saveSettingsLocked(normalized)
        normalized
      } catch (e: Exception) {
        safeRepoLogW(TAG, "Failed to decode legacy companion settings", e)
        CompanionSettings()
      }
    }

    CompanionSettings()
  }

  fun saveSettings(settings: CompanionSettings) = synchronized(repoLock) {
    saveSettingsLocked(settings)
  }

  internal fun encryptSettingsOrThrow(settings: CompanionSettings): String {
    val normalized = normalizeSettings(settings)
    return cryptoManager.encryptOrNull(json.encodeToString(normalized))
      ?: throw IllegalStateException("Fail-closed AES-256-GCM encryption failed for CompanionSettings")
  }

  internal fun encryptDailyFocusHistoryOrThrow(history: List<DailyFocusBucket>): String {
    val safe = normalizeDailyFocusHistory(history)
    return cryptoManager.encryptOrNull(json.encodeToString(safe))
      ?: throw IllegalStateException("Fail-closed AES-256-GCM encryption failed for DailyFocusHistory")
  }

  internal fun encryptStoryArcProgressOrThrow(arcs: List<StoryArcProgress>): String {
    return cryptoManager.encryptOrNull(json.encodeToString(arcs))
      ?: throw IllegalStateException("Fail-closed AES-256-GCM encryption failed for StoryArcProgress")
  }

  internal fun encryptCompanionBondStateOrThrow(state: CompanionBondState): String {
    val safe = CompanionBondAndRoutineEngine.sanitize(state)
    return cryptoManager.encryptOrNull(json.encodeToString(safe))
      ?: throw IllegalStateException("Fail-closed AES-256-GCM encryption failed for CompanionBondState")
  }

  fun saveSettingsLocked(settings: CompanionSettings) {
    val normalized = normalizeSettings(settings)
    val jsonString = json.encodeToString(normalized)
    val encrypted = cryptoManager.encryptOrNull(jsonString)
    if (encrypted == null) {
      safeRepoLogW(TAG, "Refusing to persist plaintext companion settings: encryption unavailable")
      return
    }
    prefs.edit {
      putString(KEY_SETTINGS_ENCRYPTED, encrypted)
      remove(KEY_SETTINGS_LEGACY_JSON)
    }
  }

  fun loadDailyFocusHistory(): List<DailyFocusBucket> = synchronized(repoLock) {
    val encrypted = prefs.getString(KEY_DAILY_FOCUS_HISTORY_ENCRYPTED, null) ?: return@synchronized emptyList()
    runCatching {
      val raw = cryptoManager.decrypt(encrypted)
      normalizeDailyFocusHistory(json.decodeFromString<List<DailyFocusBucket>>(raw))
    }.getOrDefault(emptyList())
  }

  fun saveDailyFocusHistory(history: List<DailyFocusBucket>) = synchronized(repoLock) {
    saveDailyFocusHistoryLocked(history)
  }

  fun saveDailyFocusHistoryLocked(history: List<DailyFocusBucket>) {
    val safe = normalizeDailyFocusHistory(history)
    val encrypted = cryptoManager.encryptOrNull(json.encodeToString(safe))
    if (encrypted == null) {
      safeRepoLogW(TAG, "Refusing to persist plaintext daily focus history: encryption unavailable")
      return
    }
    prefs.edit { putString(KEY_DAILY_FOCUS_HISTORY_ENCRYPTED, encrypted) }
  }

  private fun normalizeDailyFocusHistory(history: List<DailyFocusBucket>): List<DailyFocusBucket> {
    return history
      .mapNotNull { bucket ->
        val date = bucket.dateIso.trim()
        if (!DataRepository.DATE_ISO_REGEX.matches(date)) {
          null
        } else {
          DailyFocusBucket(
            dateIso = date,
            focusMinutes = bucket.focusMinutes.coerceIn(0, 1440),
            sessions = bucket.sessions.coerceIn(0, 200)
          )
        }
      }
      .associateBy { it.dateIso }
      .values
      .sortedBy { it.dateIso }
      .takeLast(MAX_DAILY_FOCUS_DAYS)
  }

  fun loadStoryArcProgress(): List<StoryArcProgress> = synchronized(repoLock) {
    val encrypted = prefs.getString(KEY_STORY_ARC_PROGRESS_ENCRYPTED, null) ?: return@synchronized emptyList()
    runCatching {
      val raw = cryptoManager.decrypt(encrypted)
      json.decodeFromString<List<StoryArcProgress>>(raw)
    }.getOrDefault(emptyList())
  }

  fun saveStoryArcProgress(arcs: List<StoryArcProgress>) = synchronized(repoLock) {
    saveStoryArcProgressLocked(arcs)
  }

  fun saveStoryArcProgressLocked(arcs: List<StoryArcProgress>) {
    val encrypted = cryptoManager.encryptOrNull(json.encodeToString(arcs))
    if (encrypted == null) {
      safeRepoLogW(TAG, "Refusing to persist plaintext story arc progress: encryption unavailable")
      return
    }
    prefs.edit { putString(KEY_STORY_ARC_PROGRESS_ENCRYPTED, encrypted) }
  }

  fun loadSoundscapeSettings(): SoundscapeSettings = synchronized(repoLock) {
    val encrypted = prefs.getString(KEY_SOUNDSCAPE_SETTINGS_ENCRYPTED, null) ?: return@synchronized SoundscapeSettings()
    runCatching {
      val raw = cryptoManager.decrypt(encrypted)
      json.decodeFromString<SoundscapeSettings>(raw)
    }.getOrDefault(SoundscapeSettings())
  }

  fun saveSoundscapeSettings(settings: SoundscapeSettings) = synchronized(repoLock) {
    val clamped = settings.copy(
      masterVolume = settings.masterVolume.coerceIn(0f, 1f),
      rainVolume = settings.rainVolume.coerceIn(0f, 1f),
      snowWindVolume = settings.snowWindVolume.coerceIn(0f, 1f),
      windChimesVolume = settings.windChimesVolume.coerceIn(0f, 1f),
      nightAmbienceVolume = settings.nightAmbienceVolume.coerceIn(0f, 1f)
    )
    val encrypted = cryptoManager.encryptOrNull(json.encodeToString(clamped))
    if (encrypted == null) {
      safeRepoLogW(TAG, "Refusing to persist plaintext soundscape settings: encryption unavailable")
      return@synchronized
    }
    prefs.edit { putString(KEY_SOUNDSCAPE_SETTINGS_ENCRYPTED, encrypted) }
  }

  fun loadCompanionBondState(): CompanionBondState = synchronized(repoLock) {
    loadCompanionBondStateLocked()
  }

  internal fun loadCompanionBondStateLocked(): CompanionBondState {
    val encrypted = prefs.getString(KEY_COMPANION_BOND_STATE_ENCRYPTED, null)
      ?: return CompanionBondState.createDefault()
    return runCatching {
      val raw = cryptoManager.decrypt(encrypted)
      CompanionBondAndRoutineEngine.sanitize(json.decodeFromString<CompanionBondState>(raw))
    }.getOrDefault(CompanionBondState.createDefault())
  }

  fun saveCompanionBondState(state: CompanionBondState) = synchronized(repoLock) {
    saveCompanionBondStateLocked(state)
  }

  fun loadMobilePlaySettings(): MobilePlaySettings = synchronized(repoLock) {
    val encrypted = prefs.getString(KEY_MOBILE_PLAY_SETTINGS_ENCRYPTED, null)
      ?: return@synchronized MobilePlaySettings()
    runCatching {
      val raw = cryptoManager.decrypt(encrypted)
      json.decodeFromString<MobilePlaySettings>(raw)
    }.getOrDefault(MobilePlaySettings())
  }

  fun saveMobilePlaySettings(settings: MobilePlaySettings) = synchronized(repoLock) {
    val encrypted = cryptoManager.encryptOrNull(json.encodeToString(settings))
    if (encrypted == null) {
      safeRepoLogW(TAG, "Refusing to persist plaintext mobile play settings: encryption unavailable")
      return@synchronized
    }
    prefs.edit { putString(KEY_MOBILE_PLAY_SETTINGS_ENCRYPTED, encrypted) }
  }

  fun loadEcoLongevityEnabled(): Boolean = synchronized(repoLock) {
    prefs.getBoolean(KEY_ECO_LONGEVITY_ENABLED, false)
  }

  fun saveEcoLongevityEnabled(enabled: Boolean) = synchronized(repoLock) {
    prefs.edit { putBoolean(KEY_ECO_LONGEVITY_ENABLED, enabled) }
  }

  fun loadChoreographyCoachState(): ChoreographyCoachState = synchronized(repoLock) {
    loadChoreographyCoachStateLocked()
  }

  internal fun loadChoreographyCoachStateLocked(): ChoreographyCoachState {
    val encrypted = prefs.getString(KEY_CHOREOGRAPHY_COACH_STATE_ENCRYPTED, null)
      ?: return ChoreographyCoachState.createDefault()
    return runCatching {
      val raw = cryptoManager.decrypt(encrypted)
      ChoreographyCoachState.sanitize(json.decodeFromString<ChoreographyCoachState>(raw))
    }.getOrDefault(ChoreographyCoachState.createDefault())
  }

  fun saveChoreographyCoachState(state: ChoreographyCoachState): ChoreographyCoachState = synchronized(repoLock) {
    val safe = ChoreographyCoachState.sanitize(state)
    val encrypted = cryptoManager.encryptOrNull(json.encodeToString(safe))
    if (encrypted == null) {
      safeRepoLogW(TAG, "Refusing to persist plaintext choreography coach state: encryption unavailable")
      return@synchronized safe
    }
    prefs.edit { putString(KEY_CHOREOGRAPHY_COACH_STATE_ENCRYPTED, encrypted) }
    safe
  }

  internal fun encryptChoreographyCoachStateOrThrow(state: ChoreographyCoachState): Pair<ChoreographyCoachState, String> {
    val safe = ChoreographyCoachState.sanitize(state)
    val encrypted = cryptoManager.encryptOrNull(json.encodeToString(safe))
      ?: throw IllegalStateException("Encryption unavailable for choreography coach state")
    return safe to encrypted
  }

  internal fun saveCompanionBondStateLocked(state: CompanionBondState) {
    val safe = CompanionBondAndRoutineEngine.sanitize(state)
    val encrypted = cryptoManager.encryptOrNull(json.encodeToString(safe))
    if (encrypted == null) {
      safeRepoLogW(TAG, "Refusing to persist plaintext companion bond state: encryption unavailable")
      return
    }
    prefs.edit { putString(KEY_COMPANION_BOND_STATE_ENCRYPTED, encrypted) }
  }

  private fun normalizeSettings(settings: CompanionSettings): CompanionSettings {
    return DataRepository.normalizeCompanionSettings(settings)
  }
}

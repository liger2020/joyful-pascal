package com.joyfulpascal.companion.ui.main

import com.joyfulpascal.companion.ai.GentleSenseEvaluation
import com.joyfulpascal.companion.ai.GentleSensePreferences
import com.joyfulpascal.companion.ai.GentleSenseRamWindow
import com.joyfulpascal.companion.ai.GentleSenseSensitivityProfile
import com.joyfulpascal.companion.ai.GentleSenseSolver
import com.joyfulpascal.companion.ai.GentleSenseTier
import com.joyfulpascal.companion.ai.GentleSenseVocalFeatureSample
import com.joyfulpascal.companion.ai.MoodBiometricSignalSource
import com.joyfulpascal.companion.data.DataRepository
import java.util.Calendar
import java.util.Locale
import kotlin.math.sqrt
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext

data class GentleSenseUiState(
  val preferences: GentleSensePreferences = GentleSensePreferences(),
  val evaluation: GentleSenseEvaluation = GentleSenseEvaluation(),
  val statusSummary: String = "Off (Opt-In Required • 0 Telemetry)",
  val ramVocalCount: Int = 0,
  val ramCadenceCount: Int = 0
)

/**
 * Feature #23 (F4) Android delegate for Gentle Sense Fatigue Guardian.
 * Hosted inside [WellnessAndSafetyCoordinatorDelegate] so [MainScreenViewModel] stays < 1,350 lines.
 * Implements [MoodBiometricSignalSource] to feed C14 Mood Weather (returns -1f when opted out/warming)
 * and pushes cel-safe (<= +/-18%) warmth tint updates strictly outside synchronized locks.
 */
class GentleSenseDelegate(
  private val scope: CoroutineScope,
  private val ioDispatcher: CoroutineDispatcher,
  private val repository: DataRepository,
  private val onStatusBanner: (String) -> Unit,
  private val isAsmrActiveProvider: () -> Boolean = { false },
  private val onWarmthOrSignalChanged: ((Float, Float, Float, Boolean) -> Unit)? = null,
  private val clockMs: () -> Long = { System.currentTimeMillis() },
  private val localHourProvider: () -> Int = { Calendar.getInstance().get(Calendar.HOUR_OF_DAY) }
) : MoodBiometricSignalSource {

  companion object {
    private const val SESSION_IDLE_RESET_MS = 20L * 60_000L
    private const val MIN_RMS_FALLBACK_INTERVAL_SEC = 0.35
    private const val PCM_PRIORITY_SUPPRESS_RMS_SEC = 5.0
    private const val LIVE_EVAL_THROTTLE_SEC = 0.25
  }

  private data class PublishEffects(
    val evaluation: GentleSenseEvaluation,
    val nudgeBanner: String?,
    val warmthR: Float,
    val warmthG: Float,
    val warmthB: Float,
    val warmthActive: Boolean,
    val notifySignalChange: Boolean
  )

  private val gate = Any()
  private val persistMutex = Mutex()
  private val ramWindow = GentleSenseRamWindow()
  private var sessionStartMs: Long = 0L
  private var lastActivityMs: Long = 0L
  private var lastNudgeEpochSec: Double = 0.0
  private var lastPcmF0EpochSec: Double = Double.NEGATIVE_INFINITY
  private var lastRmsPushEpochSec: Double = Double.NEGATIVE_INFINITY
  private var lastLiveEvalEpochSec: Double = Double.NEGATIVE_INFINITY
  private var warmthWasActive: Boolean = false
  private var hydrateJob: Job? = null
  private var persistJob: Job? = null

  private val _state = MutableStateFlow(GentleSenseUiState())
  val state: StateFlow<GentleSenseUiState> = _state.asStateFlow()

  init {
    hydrateFromStorageAsync()
  }

  override val isAvailable: Boolean
    get() = synchronized(gate) {
      val s = _state.value
      s.preferences.masterOptIn &&
        s.preferences.feedMoodWeatherEnabled &&
        s.evaluation.hasSufficientSignal &&
        s.evaluation.relaxationIndex01 >= 0f
    }

  override fun tryGetRelaxationIndex01(): Float = synchronized(gate) {
    val s = _state.value
    if (!s.preferences.masterOptIn || !s.preferences.feedMoodWeatherEnabled || !s.evaluation.hasSufficientSignal) {
      -1f
    } else {
      s.evaluation.relaxationIndex01
    }
  }

  fun hydrateFromStorageAsync() {
    hydrateJob?.cancel()
    hydrateJob = scope.launch {
      val loaded = withContext(ioDispatcher) { repository.loadGentleSensePreferences() }.sanitized()
      val effects = synchronized(gate) {
        if (_state.value.preferences.updatedAtUtcMs == 0L) {
          recomputeAndPublishLocked(loaded, allowNudgeEmit = false)
        } else {
          null
        }
      }
      if (effects != null) dispatchEffectsOutsideLock(effects)
    }
  }

  fun recordInteractionTimestamp(epochSecOverride: Double? = null) {
    val nowMs = clockMs()
    val epochSec = epochSecOverride ?: (nowMs / 1000.0)
    val effects: PublishEffects? = synchronized(gate) {
      val p = _state.value.preferences
      if (!p.masterOptIn || !p.cadenceTimestampsEnabled) return@synchronized null
      ramWindow.pushCadenceTimestamp(epochSec)
      touchActivityLocked(nowMs)
      if (epochSecOverride == null && (epochSec - lastLiveEvalEpochSec) < LIVE_EVAL_THROTTLE_SEC) {
        null
      } else {
        lastLiveEvalEpochSec = epochSec
        recomputeAndPublishLocked(p, allowNudgeEmit = true, nowEpochSecOverride = epochSecOverride)
      }
    }
    if (effects != null) dispatchEffectsOutsideLock(effects)
  }

  fun recordVocalRmsSample(rms01: Float, isListening: Boolean, epochSecOverride: Double? = null) {
    if (!isListening || isAsmrActiveProvider()) return
    val nowMs = clockMs()
    val epochSec = epochSecOverride ?: (nowMs / 1000.0)
    val effects: PublishEffects? = synchronized(gate) {
      val p = _state.value.preferences
      if (!p.masterOptIn || !p.vocalProsodyEnabled) return@synchronized null
      // Suppress noisy 10-30 Hz RMS fallback whenever real PCM16 F0 frames arrived recently
      if (epochSec - lastPcmF0EpochSec < PCM_PRIORITY_SUPPRESS_RMS_SEC) return@synchronized null
      // Rate-limit RMS fallback pushes so a single sentence never floods the 32-slot vocal ring
      if (epochSec - lastRmsPushEpochSec < MIN_RMS_FALLBACK_INTERVAL_SEC) return@synchronized null
      val safeRms = if (rms01.isFinite()) rms01.coerceIn(0f, 1f) else 0f
      if (safeRms < 0.08f) return@synchronized null
      lastRmsPushEpochSec = epochSec
      ramWindow.pushVocalSample(GentleSenseVocalFeatureSample(epochSec, 0f, safeRms, true))
      touchActivityLocked(nowMs)
      if (epochSecOverride == null && (epochSec - lastLiveEvalEpochSec) < LIVE_EVAL_THROTTLE_SEC) {
        null
      } else {
        lastLiveEvalEpochSec = epochSec
        recomputeAndPublishLocked(p, allowNudgeEmit = true, nowEpochSecOverride = epochSecOverride)
      }
    }
    if (effects != null) dispatchEffectsOutsideLock(effects)
  }

  fun recordVocalPcm16Buffer(pcm16Bytes: ByteArray, sampleRate: Int = 16000, epochSecOverride: Double? = null) {
    if (isAsmrActiveProvider() || pcm16Bytes.size < 256) return
    val nowMs = clockMs()
    val epochSec = epochSecOverride ?: (nowMs / 1000.0)
    val shouldProcess = synchronized(gate) {
      val p = _state.value.preferences
      p.masterOptIn && p.vocalProsodyEnabled
    }
    if (!shouldProcess) return
    val sample = GentleSenseSolver.analyzePcm16LeBytes(pcm16Bytes, sampleRate, epochSec)
    if (!sample.isVoiced) return
    val effects: PublishEffects? = synchronized(gate) {
      val p = _state.value.preferences
      if (!p.masterOptIn || !p.vocalProsodyEnabled) return@synchronized null
      lastPcmF0EpochSec = sample.epochSec
      ramWindow.pushVocalSample(sample)
      touchActivityLocked(nowMs)
      recomputeAndPublishLocked(p, allowNudgeEmit = true, nowEpochSecOverride = epochSecOverride)
    }
    if (effects != null) dispatchEffectsOutsideLock(effects)
  }

  fun evaluateNow(
    localHourOverride: Int? = null,
    continuousSessionMinutesOverride: Float? = null,
    nowEpochSecOverride: Double? = null
  ): GentleSenseEvaluation {
    val effects = synchronized(gate) {
      recomputeAndPublishLocked(
        _state.value.preferences,
        allowNudgeEmit = false,
        localHourOverride = localHourOverride,
        continuousSessionMinutesOverride = continuousSessionMinutesOverride,
        nowEpochSecOverride = nowEpochSecOverride
      )
    }
    dispatchEffectsOutsideLock(effects)
    return effects.evaluation
  }

  fun setMasterOptIn(enabled: Boolean) {
    updatePrefs(purgeVocal = !enabled, purgeCadence = !enabled) { it.copy(masterOptIn = enabled) }
    onStatusBanner(
      if (enabled) "F4 Gentle Sense opted in (RAM-only local DSP; zero audio/keystrokes saved)."
      else "F4 Gentle Sense disabled & transient RAM buffers purged."
    )
  }

  fun setVocalProsodyEnabled(enabled: Boolean) = updatePrefs(purgeVocal = !enabled) { it.copy(vocalProsodyEnabled = enabled) }
  fun setCadenceTimestampsEnabled(enabled: Boolean) = updatePrefs(purgeCadence = !enabled) { it.copy(cadenceTimestampsEnabled = enabled) }
  fun setFeedMoodWeatherEnabled(enabled: Boolean) = updatePrefs { it.copy(feedMoodWeatherEnabled = enabled) }
  fun setGentleBreakNudgesEnabled(enabled: Boolean) = updatePrefs { it.copy(gentleBreakNudgesEnabled = enabled) }

  fun setSensitivityProfile(profile: GentleSenseSensitivityProfile) {
    updatePrefs { it.copy(sensitivityProfile = profile.wire) }
    onStatusBanner("Gentle Sense sensitivity set to ${profile.name}.")
  }

  fun purgeRamBuffers() {
    val effects = synchronized(gate) {
      ramWindow.purge()
      sessionStartMs = 0L
      lastActivityMs = 0L
      lastPcmF0EpochSec = Double.NEGATIVE_INFINITY
      lastRmsPushEpochSec = Double.NEGATIVE_INFINITY
      lastLiveEvalEpochSec = Double.NEGATIVE_INFINITY
      recomputeAndPublishLocked(_state.value.preferences, allowNudgeEmit = false)
    }
    dispatchEffectsOutsideLock(effects)
    onStatusBanner("Purged all Gentle Sense transient RAM buffers.")
  }

  fun calibrateBaselineFromCurrentRam(nowEpochSecOverride: Double? = null): Boolean {
    var effectsToDispatch: PublishEffects? = null
    val ok = synchronized(gate) {
      val cur = _state.value.preferences
      if (!cur.masterOptIn) return@synchronized false
      val nowEpoch = nowEpochSecOverride ?: (clockMs() / 1000.0)
      val vocal = ramWindow.collectActiveVocalSamples(nowEpoch)
      val intervals = ramWindow.collectActiveCadenceIntervals(nowEpoch)

      // Refuse calibration while currently fatigued (RestRecommended) so baseline is never poisoned.
      val sessionMins = if (sessionStartMs > 0L) maxOf(1f, (clockMs() - sessionStartMs) / 60_000f) else 0f
      val preCheck = GentleSenseSolver.evaluate(
        prefs = cur,
        activeVocal = vocal,
        activeCadenceIntervalsSec = intervals,
        continuousSessionMinutes = sessionMins,
        localHour = localHourProvider(),
        nowEpochSec = nowEpoch,
        lastNudgeEpochSec = lastNudgeEpochSec,
        isAsmrActive = isAsmrActiveProvider(),
        isFullscreenDndActive = false
      )
      if (preCheck.tier == GentleSenseTier.RestRecommended) {
        return@synchronized false
      }

      var nextF0 = cur.calibratedF0CvBaseline
      var nextCad = cur.calibratedCadenceCvBaseline
      var changed = false

      if (cur.vocalProsodyEnabled) {
        val f0s = vocal
          .filter { it.isVoiced && it.f0Hz in GentleSenseSolver.MIN_VOICED_HZ..GentleSenseSolver.MAX_VOICED_HZ }
          .map { it.f0Hz }
        if (f0s.size >= GentleSenseSolver.MIN_VOICED_FRAMES_FOR_SIGNAL) {
          val mean = f0s.average()
          if (mean > 1.0) {
            val std = sqrt(f0s.sumOf { (it - mean) * (it - mean) } / f0s.size)
            nextF0 = (std / mean).toFloat().coerceIn(0.06f, 0.30f)
            changed = true
          }
        }
      }

      if (cur.cadenceTimestampsEnabled && intervals.size >= GentleSenseSolver.MIN_CADENCE_INTERVALS_FOR_SIGNAL) {
        val mean = intervals.average()
        if (mean > 1e-4) {
          val std = sqrt(intervals.sumOf { (it - mean) * (it - mean) } / intervals.size)
          nextCad = (std / mean).toFloat().coerceIn(0.20f, 1.20f)
          changed = true
        }
      }

      if (!changed) return@synchronized false
      val updated = cur.copy(
        calibratedF0CvBaseline = nextF0,
        calibratedCadenceCvBaseline = nextCad,
        updatedAtUtcMs = maxOf(clockMs(), cur.updatedAtUtcMs + 1L)
      ).sanitized()
      effectsToDispatch = recomputeAndPublishLocked(updated, allowNudgeEmit = false, nowEpochSecOverride = nowEpochSecOverride)
      true
    }
    effectsToDispatch?.let { dispatchEffectsOutsideLock(it) }
    if (ok) {
      persistAsync()
      onStatusBanner("Calibrated personal Gentle Sense baseline in RAM.")
    } else {
      onStatusBanner("Need opt-in ON and fresh (non-fatigued) voice/cadence samples in RAM before calibrating.")
    }
    return ok
  }

  fun onHostPaused() {
    // Unconditionally purge transient RAM ring buffers on backgrounding to maintain strict zero-retention privacy.
    val effects = synchronized(gate) {
      ramWindow.purge()
      sessionStartMs = 0L
      lastActivityMs = 0L
      lastPcmF0EpochSec = Double.NEGATIVE_INFINITY
      lastRmsPushEpochSec = Double.NEGATIVE_INFINITY
      lastLiveEvalEpochSec = Double.NEGATIVE_INFINITY
      recomputeAndPublishLocked(_state.value.preferences, allowNudgeEmit = false)
    }
    dispatchEffectsOutsideLock(effects)
  }

  fun cancelJobs() {
    hydrateJob?.cancel()
    persistJob?.cancel()
    synchronized(gate) {
      ramWindow.purge()
      warmthWasActive = false
    }
    onWarmthOrSignalChanged?.invoke(1f, 1f, 1f, false)
  }

  private fun updatePrefs(
    purgeVocal: Boolean = false,
    purgeCadence: Boolean = false,
    mutator: (GentleSensePreferences) -> GentleSensePreferences
  ) {
    val effects = synchronized(gate) {
      val cur = _state.value.preferences
      val next = mutator(cur).copy(updatedAtUtcMs = maxOf(clockMs(), cur.updatedAtUtcMs + 1L)).sanitized()
      if (purgeVocal) {
        ramWindow.purgeVocal()
        lastPcmF0EpochSec = Double.NEGATIVE_INFINITY
        lastRmsPushEpochSec = Double.NEGATIVE_INFINITY
      }
      if (purgeCadence) {
        ramWindow.purgeCadence()
      }
      if (!next.masterOptIn) {
        sessionStartMs = 0L
        lastActivityMs = 0L
      }
      recomputeAndPublishLocked(next, allowNudgeEmit = false)
    }
    dispatchEffectsOutsideLock(effects)
    persistAsync()
  }

  private fun touchActivityLocked(nowMs: Long) {
    if (sessionStartMs <= 0L || (lastActivityMs > 0L && nowMs - lastActivityMs >= SESSION_IDLE_RESET_MS)) {
      sessionStartMs = nowMs
    }
    lastActivityMs = nowMs
  }

  private fun recomputeAndPublishLocked(
    prefs: GentleSensePreferences,
    allowNudgeEmit: Boolean,
    localHourOverride: Int? = null,
    continuousSessionMinutesOverride: Float? = null,
    nowEpochSecOverride: Double? = null
  ): PublishEffects {
    val nowMs = clockMs()
    val nowEpoch = nowEpochSecOverride ?: (nowMs / 1000.0)
    val hour = localHourOverride ?: localHourProvider()
    val sessionMins = continuousSessionMinutesOverride ?: if (sessionStartMs > 0L) {
      maxOf(1f, (nowMs - sessionStartMs) / 60_000f)
    } else 0f
    val asmrActive = isAsmrActiveProvider()

    val eval = GentleSenseSolver.evaluate(
      prefs = prefs,
      activeVocal = ramWindow.collectActiveVocalSamples(nowEpoch),
      activeCadenceIntervalsSec = ramWindow.collectActiveCadenceIntervals(nowEpoch),
      continuousSessionMinutes = sessionMins,
      localHour = hour,
      nowEpochSec = nowEpoch,
      lastNudgeEpochSec = lastNudgeEpochSec,
      isAsmrActive = asmrActive,
      isFullscreenDndActive = false
    )

    var pendingBanner: String? = null
    if (allowNudgeEmit && eval.shouldSuggestGentleBreak && eval.suggestedGentleNudge.isNotBlank()) {
      lastNudgeEpochSec = nowEpoch
      pendingBanner = eval.suggestedGentleNudge
    }

    val prof = GentleSenseSensitivityProfile.parse(prefs.sensitivityProfile)
    val summary = when {
      !prefs.masterOptIn -> "Off (Opt-In Required • 0 Telemetry)"
      !eval.hasSufficientSignal -> "Warming Up (${prof.name}) • RAM: ${ramWindow.vocalSampleCount}v / ${ramWindow.cadenceTimestampCount}c"
      else -> String.format(
        Locale.US,
        "%s (%.0f%% load • %s) • Mood Feed: %s",
        eval.tier.name,
        eval.fatigueScore01 * 100f,
        prof.name,
        if (prefs.feedMoodWeatherEnabled) "ON" else "OFF"
      )
    }

    _state.value = GentleSenseUiState(
      preferences = prefs,
      evaluation = eval,
      statusSummary = summary,
      ramVocalCount = ramWindow.vocalSampleCount,
      ramCadenceCount = ramWindow.cadenceTimestampCount
    )

    val warmthActive = prefs.masterOptIn &&
      prefs.feedMoodWeatherEnabled &&
      !asmrActive &&
      eval.hasSufficientSignal &&
      eval.tier.ordinal >= GentleSenseTier.MildDrift.ordinal
    val shouldNotify = warmthActive || warmthWasActive || (prefs.masterOptIn && prefs.feedMoodWeatherEnabled && eval.hasSufficientSignal)
    warmthWasActive = warmthActive

    return PublishEffects(
      evaluation = eval,
      nudgeBanner = pendingBanner,
      warmthR = if (warmthActive) eval.warmthTintR else 1f,
      warmthG = if (warmthActive) eval.warmthTintG else 1f,
      warmthB = if (warmthActive) eval.warmthTintB else 1f,
      warmthActive = warmthActive,
      notifySignalChange = shouldNotify
    )
  }

  private fun dispatchEffectsOutsideLock(effects: PublishEffects) {
    if (effects.notifySignalChange) {
      onWarmthOrSignalChanged?.invoke(effects.warmthR, effects.warmthG, effects.warmthB, effects.warmthActive)
    }
    effects.nudgeBanner?.let { onStatusBanner(it) }
  }

  private fun persistAsync() {
    persistJob = scope.launch(ioDispatcher) {
      persistMutex.withLock {
        val latest = synchronized(gate) { _state.value.preferences }
        runCatching { repository.saveGentleSensePreferences(latest) }
      }
    }
  }
}

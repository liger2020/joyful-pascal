package com.joyfulpascal.companion.ui.main

import com.joyfulpascal.companion.ai.SleepBioSignalSample
import com.joyfulpascal.companion.ai.SleepBioSourceKind
import com.joyfulpascal.companion.ai.SleepBreathPreset
import com.joyfulpascal.companion.ai.SleepSanctuaryEvaluation
import com.joyfulpascal.companion.ai.SleepSanctuaryPreferences
import com.joyfulpascal.companion.ai.SleepSanctuarySolver
import com.joyfulpascal.companion.ai.SleepSanctuaryStage
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.voice.MiyukiSoundscapeEngine
import com.joyfulpascal.companion.voice.SleepBiometricProvider
import java.util.Locale
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch

data class SleepSanctuaryUiState(
  val preferences: SleepSanctuaryPreferences = SleepSanctuaryPreferences(),
  val evaluation: SleepSanctuaryEvaluation = SleepSanctuaryEvaluation(),
  val isActive: Boolean = false,
  val isHealthConnectSupported: Boolean = false,
  val hasHealthConnectPermissions: Boolean = false,
  val bufferedRmsSamples: Int = 0
)

/**
 * Feature #17 (C6) Bio-Synchronized ASMR Sleep Sanctuary Android delegate.
 * Hosted inside [WellnessAndSafetyCoordinatorDelegate] so [MainScreenViewModel] grows by 0 lines.
 *
 * Invariants:
 * - Zero-hardware baseline out of the box (Coherent 5.5 BPM / 4-7-8 / Box / Gentle).
 * - Persists user cadence & timer preferences ONLY; all mic RMS envelopes, tap timestamps,
 *   and Health Connect HRV/HR readings stay strictly in RAM and purge unconditionally on
 *   Stop, Pause, Yield, Toggle-Off, or Cancel.
 * - Activates Option 1 AsmrHeadRest pose & entrains WebGL2/UaaL chest breathing + soundscape
 *   exponential fadeout to true 0.0 silence with zero jarring end-chimes.
 */
class SleepSanctuaryDelegate(
  private val scope: CoroutineScope,
  private val ioDispatcher: CoroutineDispatcher,
  private val repository: DataRepository,
  private val soundscapeEngine: MiyukiSoundscapeEngine? = null,
  private val biometricProvider: SleepBiometricProvider? = null,
  private val onStatusBanner: (String) -> Unit = {},
  private val isPerformanceStageActiveProvider: () -> Boolean = { false },
  private val currentActivityProvider: () -> String = { "SeatedIdle" },
  private val onWarmthTintChanged: ((Float, Float, Float, Boolean) -> Unit)? = null,
  private val onRequestActivity: ((String) -> Unit)? = null,
  private val onSleepSanctuaryViewportJson: ((String) -> Unit)? = null,
  private val onPushEphemeralLanSleepScalar: ((Float) -> Unit)? = null,
  private val nowEpochSecProvider: () -> Double = { System.currentTimeMillis() / 1000.0 }
) {
  companion object {
    const val MAX_RMS_SAMPLES = 180
    private const val RMS_SAMPLE_INTERVAL_SEC = 0.20f
    private const val MAX_TAP_TIMESTAMPS = 8
    private const val TICK_INTERVAL_MS = 250L
    private const val HEALTH_CONNECT_POLL_SEC = 12.0
    private const val LAN_RELAY_INTERVAL_SEC = 10.0
  }

  private val gate = Any()
  private val micRmsRing = FloatArray(MAX_RMS_SAMPLES)
  private var micRmsWriteIdx = 0
  private var micRmsCount = 0
  private var micRmsAccumSum = 0f
  private var micRmsAccumCount = 0
  private var micLastFlushEpochSec = 0.0
  private val tapEpochs = DoubleArray(MAX_TAP_TIMESTAMPS)
  private var tapCount = 0
  private var ephemeralBioSample = SleepBioSignalSample.UNAVAILABLE

  private var isActiveFlag = false
  private var forceFadeNow = false
  private var elapsedSeconds = 0f
  private var fadeStartElapsedSec = 0f
  private var breathCyclePhase01 = 0f
  private var preSanctuaryActivity = "SeatedIdle"
  private var wasAsmrEnteredBySanctuary = false
  private var warmthApplied = false
  private var lastHcPollEpochSec = 0.0
  private var lastLanRelayEpochSec = 0.0
  private var lastDispatchedViewportJson: String? = null
  private var tickJob: Job? = null

  private val _state: MutableStateFlow<SleepSanctuaryUiState>
  val state: StateFlow<SleepSanctuaryUiState>

  init {
    val initialPrefs = runCatching { repository.loadSleepSanctuaryPreferences() }
      .getOrElse { SleepSanctuaryPreferences().sanitized() }
    val initialEval = SleepSanctuarySolver.evaluate(
      prefs = initialPrefs,
      isActive = false,
      elapsedSeconds = 0f,
      forceFadeNow = false,
      fadeStartElapsedSec = 0f,
      bioSample = SleepBioSignalSample.UNAVAILABLE,
      nowEpochSec = nowEpochSecProvider(),
      breathCyclePhase01 = 0f
    )
    _state = MutableStateFlow(
      SleepSanctuaryUiState(
        preferences = initialPrefs,
        evaluation = initialEval,
        isActive = false,
        isHealthConnectSupported = biometricProvider?.isPlatformHealthConnectSupported == true,
        hasHealthConnectPermissions = biometricProvider?.hasHealthConnectPermissions() == true,
        bufferedRmsSamples = 0
      )
    )
    state = _state.asStateFlow()
  }

  fun startSanctuary(presetOverride: SleepBreathPreset? = null, timerMinutesOverride: Int? = null) {
    if (isPerformanceStageActiveProvider()) {
      onStatusBanner("Stop Dance, Singing, or Story mode before starting ASMR Sleep Sanctuary.")
      return
    }
    var prefsToSave: SleepSanctuaryPreferences? = null
    val eval: SleepSanctuaryEvaluation
    val prefs: SleepSanctuaryPreferences
    var alreadyActive: Boolean
    synchronized(gate) {
      alreadyActive = isActiveFlag
      var currentPrefs = _state.value.preferences
      if (presetOverride != null && currentPrefs.preset != presetOverride) {
        currentPrefs = currentPrefs.copy(preset = presetOverride).sanitized()
        prefsToSave = currentPrefs
      }
      if (timerMinutesOverride != null && currentPrefs.timerMinutes != timerMinutesOverride) {
        currentPrefs = currentPrefs.copy(timerMinutes = timerMinutesOverride).sanitized()
        prefsToSave = currentPrefs
      }
      if (!alreadyActive) {
        preSanctuaryActivity = currentActivityProvider().ifBlank { "SeatedIdle" }
        wasAsmrEnteredBySanctuary = true
        elapsedSeconds = 0f
        forceFadeNow = false
        fadeStartElapsedSec = 0f
        breathCyclePhase01 = 0f
        isActiveFlag = true
      }
      prefs = currentPrefs
      eval = evaluateLocked(prefs, nowEpochSecProvider())
    }
    prefsToSave?.let { persistPreferencesAsync(it) }
    if (!alreadyActive) {
      onRequestActivity?.invoke("AsmrHeadRest")
    }
    publishUiAndSideEffects(prefs, eval)
    ensureTickLoopRunning()
  }

  fun triggerFadeNow() {
    val (prefs, eval) = synchronized(gate) {
      if (!isActiveFlag) return
      if (!forceFadeNow) {
        forceFadeNow = true
        fadeStartElapsedSec = elapsedSeconds
      }
      val p = _state.value.preferences
      p to evaluateLocked(p, nowEpochSecProvider())
    }
    publishUiAndSideEffects(prefs, eval)
  }

  fun stopSanctuary(restorePreviousActivity: Boolean = true) {
    tickJob?.cancel()
    tickJob = null
    val wasActive: Boolean
    val restoreTarget: String
    val prefs: SleepSanctuaryPreferences
    val eval: SleepSanctuaryEvaluation
    synchronized(gate) {
      wasActive = isActiveFlag
      restoreTarget = preSanctuaryActivity.ifBlank { "SeatedIdle" }
      isActiveFlag = false
      forceFadeNow = false
      elapsedSeconds = 0f
      fadeStartElapsedSec = 0f
      breathCyclePhase01 = 0f
      wasAsmrEnteredBySanctuary = false
      purgeRamBuffersLocked()
      prefs = _state.value.preferences
      eval = evaluateLocked(prefs, nowEpochSecProvider())
    }
    clearSideEffects(wasActive && restorePreviousActivity, restoreTarget)
    _state.value = _state.value.copy(
      preferences = prefs,
      evaluation = eval,
      isActive = false,
      bufferedRmsSamples = 0,
      hasHealthConnectPermissions = biometricProvider?.hasHealthConnectPermissions() == true
    )
  }

  fun setPreset(preset: SleepBreathPreset) = updatePreferences { it.copy(preset = preset) }
  fun setTimerMinutes(minutes: Int) = updatePreferences { it.copy(timerMinutes = minutes) }
  fun setFadeOutMinutes(minutes: Int) = updatePreferences { it.copy(fadeOutMinutes = minutes) }
  fun setSoftenNightLamp(enabled: Boolean) = updatePreferences { it.copy(softenNightLamp = enabled) }

  fun setAllowMicPacedBreathing(enabled: Boolean) {
    updatePreferences { it.copy(allowMicPacedBreathing = enabled) }
    if (!enabled) {
      synchronized(gate) {
        purgeMicRmsLocked()
        if (ephemeralBioSample.sourceKind == SleepBioSourceKind.MicPacedRms) {
          ephemeralBioSample = SleepBioSignalSample.UNAVAILABLE
        }
      }
      refreshSnapshotNow()
    }
  }

  fun setAllowHealthConnectHrv(enabled: Boolean) {
    updatePreferences { it.copy(allowHealthConnectHrv = enabled) }
    if (!enabled) {
      synchronized(gate) {
        if (ephemeralBioSample.sourceKind == SleepBioSourceKind.HealthConnectHrv) {
          ephemeralBioSample = SleepBioSignalSample.UNAVAILABLE
        }
      }
      refreshSnapshotNow()
    } else if (biometricProvider != null && !biometricProvider.hasHealthConnectPermissions()) {
      onStatusBanner("Grant optional Health Connect HR/HRV permission in Android Settings for live HRV sync (baseline cadence still works).")
    }
  }

  fun setAllowLanHrvRelay(enabled: Boolean) {
    updatePreferences { it.copy(allowLanHrvScalar = enabled) }
  }

  fun recordManualBreathTap(): Boolean {
    val now = nowEpochSecProvider()
    var updated = false
    val (prefs, eval, activeNow) = synchronized(gate) {
      if (tapCount > 0 && (now - tapEpochs[tapCount - 1]) > 22.0) {
        tapCount = 0
      }
      if (tapCount >= MAX_TAP_TIMESTAMPS) {
        System.arraycopy(tapEpochs, 1, tapEpochs, 0, MAX_TAP_TIMESTAMPS - 1)
        tapCount = MAX_TAP_TIMESTAMPS - 1
      }
      tapEpochs[tapCount++] = now
      if (tapCount >= 2) {
        var sumDt = 0.0
        var valid = 0
        for (i in 1 until tapCount) {
          val dt = tapEpochs[i] - tapEpochs[i - 1]
          if (dt in 2.5..20.0) {
            sumDt += dt
            valid++
          }
        }
        if (valid > 0) {
          val hz = (valid / sumDt).toFloat().coerceIn(SleepSanctuarySolver.MIN_BREATH_RATE_HZ, SleepSanctuarySolver.MAX_BREATH_RATE_HZ)
          val relax = (1f - ((hz - 0.075f) / (0.24f - 0.075f)).coerceIn(0f, 1f)).coerceIn(0f, 1f)
          ephemeralBioSample = SleepBioSignalSample(SleepBioSourceKind.ManualTapTempo, relax, hz, now)
          updated = true
        }
      }
      val p = _state.value.preferences
      Triple(p, evaluateLocked(p, now), isActiveFlag)
    }
    if (updated && activeNow) {
      publishUiAndSideEffects(prefs, eval)
    }
    return updated
  }

  fun recordMicRmsSample(rms01: Float, isListening: Boolean) {
    if (!isListening || !rms01.isFinite()) return
    val now = nowEpochSecProvider()
    synchronized(gate) {
      val prefs = _state.value.preferences
      if (!isActiveFlag || !prefs.allowMicPacedBreathing) return
      micRmsAccumSum += rms01.coerceIn(0f, 1f)
      micRmsAccumCount++
      if (micLastFlushEpochSec <= 0.0) micLastFlushEpochSec = now
      if ((now - micLastFlushEpochSec) < RMS_SAMPLE_INTERVAL_SEC && micRmsAccumCount < 6) return
      val avg = micRmsAccumSum / maxOf(1, micRmsAccumCount)
      micRmsAccumSum = 0f
      micRmsAccumCount = 0
      micLastFlushEpochSec = now

      micRmsRing[micRmsWriteIdx] = avg
      micRmsWriteIdx = (micRmsWriteIdx + 1) % MAX_RMS_SAMPLES
      if (micRmsCount < MAX_RMS_SAMPLES) micRmsCount++

      if (micRmsCount >= 16) {
        val ordered = FloatArray(micRmsCount)
        val start = (micRmsWriteIdx - micRmsCount + MAX_RMS_SAMPLES) % MAX_RMS_SAMPLES
        for (i in 0 until micRmsCount) {
          ordered[i] = micRmsRing[(start + i) % MAX_RMS_SAMPLES]
        }
        val est = SleepSanctuarySolver.estimateBreathCadenceFromRmsEnvelope(ordered, ordered.size, RMS_SAMPLE_INTERVAL_SEC)
        if (est != null) {
          ephemeralBioSample = SleepBioSignalSample(SleepBioSourceKind.MicPacedRms, est.relaxation01, est.breathRateHz, now)
        }
      }
    }
  }

  fun purgeRamBuffers() {
    val (prefs, eval, activeNow) = synchronized(gate) {
      purgeRamBuffersLocked()
      val p = _state.value.preferences
      Triple(p, evaluateLocked(p, nowEpochSecProvider()), isActiveFlag)
    }
    _state.value = _state.value.copy(
      preferences = prefs,
      evaluation = eval,
      isActive = activeNow,
      bufferedRmsSamples = 0
    )
  }

  fun onAsmrModeChanged(active: Boolean) {
    val shouldYield = synchronized(gate) { isActiveFlag && wasAsmrEnteredBySanctuary && !active }
    if (shouldYield) {
      stopSanctuary(restorePreviousActivity = false)
    }
  }

  fun onHostPaused() {
    synchronized(gate) {
      purgeRamBuffersLocked()
    }
    _state.value = _state.value.copy(bufferedRmsSamples = 0)
  }

  fun cancelJobs() {
    stopSanctuary(restorePreviousActivity = false)
    biometricProvider?.close()
  }

  internal fun stepForTest(dtSeconds: Float) {
    if (!dtSeconds.isFinite() || dtSeconds < 0f) return
    val now = nowEpochSecProvider()
    val (prefs, eval, activeNow) = synchronized(gate) {
      if (!isActiveFlag) return
      elapsedSeconds += dtSeconds
      val stepHz = if (_state.value.evaluation.targetBreathRateHz > 0f) {
        _state.value.evaluation.targetBreathRateHz
      } else {
        SleepSanctuarySolver.resolvePresetBaseHz(_state.value.preferences.preset)
      }
      breathCyclePhase01 = SleepSanctuarySolver.wrap01(breathCyclePhase01 + dtSeconds * stepHz)
      val p = _state.value.preferences
      Triple(p, evaluateLocked(p, now), true)
    }
    if (activeNow) {
      publishUiAndSideEffects(prefs, eval)
    }
  }

  private fun ensureTickLoopRunning() {
    if (tickJob?.isActive == true) return
    tickJob = scope.launch {
      while (isActive) {
        delay(TICK_INTERVAL_MS)
        if (isPerformanceStageActiveProvider()) {
          stopSanctuary(restorePreviousActivity = false)
          break
        }
        val now = nowEpochSecProvider()
        val shouldPollHc: Boolean
        val (prefs, eval, activeNow) = synchronized(gate) {
          if (!isActiveFlag) return@launch
          val dt = TICK_INTERVAL_MS / 1000f
          elapsedSeconds += dt
          val stepHz = if (_state.value.evaluation.targetBreathRateHz > 0f) {
            _state.value.evaluation.targetBreathRateHz
          } else {
            SleepSanctuarySolver.resolvePresetBaseHz(_state.value.preferences.preset)
          }
          breathCyclePhase01 = SleepSanctuarySolver.wrap01(breathCyclePhase01 + dt * stepHz)
          val p = _state.value.preferences
          shouldPollHc = p.allowHealthConnectHrv && biometricProvider != null && (now - lastHcPollEpochSec) >= HEALTH_CONNECT_POLL_SEC
          if (shouldPollHc) lastHcPollEpochSec = now
          Triple(p, evaluateLocked(p, now), true)
        }
        if (shouldPollHc) {
          pollHealthConnectAsync()
        }
        if (activeNow) {
          publishUiAndSideEffects(prefs, eval)
          maybeRelayEphemeralLanScalar(prefs, eval, now)
        }
      }
    }
  }

  private fun pollHealthConnectAsync() {
    val provider = biometricProvider ?: return
    scope.launch(ioDispatcher) {
      val sample = runCatching { provider.readLatestEphemeralRelaxationSample() }.getOrElse { SleepBioSignalSample.UNAVAILABLE }
      if (sample.hasSignal) {
        synchronized(gate) {
          if (isActiveFlag && _state.value.preferences.allowHealthConnectHrv) {
            ephemeralBioSample = sample
          }
        }
      }
    }
  }

  private fun maybeRelayEphemeralLanScalar(prefs: SleepSanctuaryPreferences, eval: SleepSanctuaryEvaluation, now: Double) {
    if (!prefs.allowLanHrvScalar || eval.effectiveRelaxation01 !in 0f..1f) return
    val shouldPush = synchronized(gate) {
      if ((now - lastLanRelayEpochSec) >= LAN_RELAY_INTERVAL_SEC) {
        lastLanRelayEpochSec = now
        true
      } else {
        false
      }
    }
    if (shouldPush) {
      onPushEphemeralLanSleepScalar?.invoke(eval.effectiveRelaxation01)
    }
  }

  private fun updatePreferences(transform: (SleepSanctuaryPreferences) -> SleepSanctuaryPreferences) {
    val (prefs, eval, activeNow) = synchronized(gate) {
      val next = transform(_state.value.preferences).sanitized()
      Triple(next, evaluateLocked(next, nowEpochSecProvider()), isActiveFlag)
    }
    persistPreferencesAsync(prefs)
    if (activeNow) {
      publishUiAndSideEffects(prefs, eval)
    } else {
      _state.value = _state.value.copy(
        preferences = prefs,
        evaluation = eval,
        hasHealthConnectPermissions = biometricProvider?.hasHealthConnectPermissions() == true
      )
    }
  }

  private fun refreshSnapshotNow() {
    val (prefs, eval, activeNow, rmsCount) = synchronized(gate) {
      val p = _state.value.preferences
      QuadSnapshot(p, evaluateLocked(p, nowEpochSecProvider()), isActiveFlag, micRmsCount)
    }
    _state.value = _state.value.copy(
      preferences = prefs,
      evaluation = eval,
      isActive = activeNow,
      bufferedRmsSamples = rmsCount
    )
  }

  private data class QuadSnapshot(
    val prefs: SleepSanctuaryPreferences,
    val eval: SleepSanctuaryEvaluation,
    val active: Boolean,
    val rmsCount: Int
  )

  private fun persistPreferencesAsync(prefs: SleepSanctuaryPreferences) {
    scope.launch(ioDispatcher) {
      runCatching { repository.saveSleepSanctuaryPreferences(prefs) }
    }
  }

  private fun evaluateLocked(prefs: SleepSanctuaryPreferences, nowEpochSec: Double): SleepSanctuaryEvaluation {
    return SleepSanctuarySolver.evaluate(
      prefs = prefs,
      isActive = isActiveFlag,
      elapsedSeconds = elapsedSeconds,
      forceFadeNow = forceFadeNow,
      fadeStartElapsedSec = fadeStartElapsedSec,
      bioSample = ephemeralBioSample,
      nowEpochSec = nowEpochSec,
      breathCyclePhase01 = breathCyclePhase01
    )
  }

  private fun publishUiAndSideEffects(prefs: SleepSanctuaryPreferences, eval: SleepSanctuaryEvaluation) {
    // Pass un-faded bed levels alongside eval.audioFadeGain01 so audio follows exact exponential curve once
    soundscapeEngine?.setSleepSanctuaryAudioProfile(
      lullabyWarmth01 = prefs.lullabyWarmthLevel01,
      pinkSleepBed01 = prefs.pinkSleepBedLevel01,
      sleepFadeGain01 = eval.audioFadeGain01
    )
    if (eval.warmthTintActive) {
      warmthApplied = true
      onWarmthTintChanged?.invoke(eval.warmthTintR, eval.warmthTintG, eval.warmthTintB, true)
    } else if (warmthApplied) {
      warmthApplied = false
      onWarmthTintChanged?.invoke(1f, 1f, 1f, false)
    }

    val viewportJson = String.format(
      Locale.US,
      """{"active":true,"breathRateHz":%.4f,"tintR":%.3f,"tintG":%.3f,"tintB":%.3f,"warmthActive":%s,"stage":"%s"}""",
      eval.targetBreathRateHz,
      eval.warmthTintR,
      eval.warmthTintG,
      eval.warmthTintB,
      eval.warmthTintActive,
      eval.stage.name
    )
    if (viewportJson != lastDispatchedViewportJson) {
      lastDispatchedViewportJson = viewportJson
      onSleepSanctuaryViewportJson?.invoke(viewportJson)
    }

    val rmsCount = synchronized(gate) { micRmsCount }
    _state.value = SleepSanctuaryUiState(
      preferences = prefs,
      evaluation = eval,
      isActive = eval.stage != SleepSanctuaryStage.Inactive,
      isHealthConnectSupported = biometricProvider?.isPlatformHealthConnectSupported == true,
      hasHealthConnectPermissions = biometricProvider?.hasHealthConnectPermissions() == true,
      bufferedRmsSamples = rmsCount
    )
  }

  private fun clearSideEffects(restoreActivity: Boolean, restoreTarget: String) {
    soundscapeEngine?.clearSleepSanctuaryAudioProfile()
    if (warmthApplied) {
      warmthApplied = false
      onWarmthTintChanged?.invoke(1f, 1f, 1f, false)
    }
    val inactiveJson = """{"active":false,"breathRateHz":0.0,"tintR":1.0,"tintG":1.0,"tintB":1.0,"warmthActive":false,"stage":"Inactive"}"""
    if (lastDispatchedViewportJson != inactiveJson) {
      lastDispatchedViewportJson = inactiveJson
      onSleepSanctuaryViewportJson?.invoke(inactiveJson)
    }
    if (restoreActivity) {
      val safeTarget = if (restoreTarget.equals("AsmrHeadRest", ignoreCase = true)) "SeatedIdle" else restoreTarget
      onRequestActivity?.invoke(safeTarget)
    }
  }

  private fun purgeRamBuffersLocked() {
    purgeMicRmsLocked()
    tapEpochs.fill(0.0)
    tapCount = 0
    ephemeralBioSample = SleepBioSignalSample.UNAVAILABLE
  }

  private fun purgeMicRmsLocked() {
    micRmsRing.fill(0f)
    micRmsWriteIdx = 0
    micRmsCount = 0
    micRmsAccumSum = 0f
    micRmsAccumCount = 0
    micLastFlushEpochSec = 0.0
  }
}

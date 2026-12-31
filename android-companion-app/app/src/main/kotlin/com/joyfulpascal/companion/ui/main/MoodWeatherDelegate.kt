package com.joyfulpascal.companion.ui.main

import com.joyfulpascal.companion.ai.MoodAtmospherePreset
import com.joyfulpascal.companion.ai.MoodBiometricSignalSource
import com.joyfulpascal.companion.ai.MoodWeatherAtmosphereSpec
import com.joyfulpascal.companion.ai.MoodWeatherHysteresisState
import com.joyfulpascal.companion.ai.MoodWeatherSignalInput
import com.joyfulpascal.companion.ai.MoodWeatherSolver
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.data.MoodWeatherPrefsState
import com.joyfulpascal.companion.ui.components.VrmViewportController
import com.joyfulpascal.companion.voice.MiyukiSoundscapeEngine
import com.joyfulpascal.companion.voice.MoodWeatherAudioOverlay
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

data class MoodWeatherUiState(
  val prefs: MoodWeatherPrefsState = MoodWeatherPrefsState(),
  val activeSpec: MoodWeatherAtmosphereSpec = MoodWeatherSolver.buildPresetSpec(MoodAtmospherePreset.SereneClear),
  val reasonSummary: String = "Manual stage control (Auto Mood Weather off)",
  val isManualPreviewActive: Boolean = false
)

/**
 * Round 1 (#42 / C14): ViewModel delegate owning Mood Weather Engine state, strict >= 300s hysteresis,
 * opt-in Auto toggle (OFF by default), permanent 1-click Lock Stage override, optional RAM-only biometric
 * relaxation signal boundary, and non-destructive soundscape overlay.
 */
class MoodWeatherDelegate(
  private val scope: CoroutineScope,
  private val ioDispatcher: CoroutineDispatcher,
  private val repository: DataRepository,
  private val viewportController: VrmViewportController,
  private val soundscapeEngine: MiyukiSoundscapeEngine,
  private val onStatusBanner: (String) -> Unit,
  private val clockEpochSeconds: () -> Double = { System.currentTimeMillis() / 1000.0 }
) {
  private val _state = MutableStateFlow(MoodWeatherUiState())
  val state: StateFlow<MoodWeatherUiState> = _state.asStateFlow()

  private var hysteresis = MoodWeatherHysteresisState(
    activePreset = MoodAtmospherePreset.SereneClear,
    pendingPreset = MoodAtmospherePreset.SereneClear,
    lastTransitionEpochSec = clockEpochSeconds() - MoodWeatherSolver.MIN_HYSTERESIS_SECONDS,
    pendingDwellSec = 0f,
    hasInitialized = true
  )
  @Volatile private var biometricSource: MoodBiometricSignalSource? = null
  @Volatile private var gentleWarmthTint: Triple<Float, Float, Float>? = null
  private var observedUiState: StateFlow<CompanionUiState>? = null
  private var observedHigherPriorityProbe: (() -> Boolean)? = null
  private var thermalTier: String = "nominal"
  private var asmrActive: Boolean = false
  private var persistJob: Job? = null
  private var observerJob: Job? = null
  private var dwellJob: Job? = null
  private var lastSignalEpochSec: Double = clockEpochSeconds()

  fun setOptionalBiometricSource(source: MoodBiometricSignalSource?) {
    biometricSource = source
  }

  @Volatile private var allowWarmthDuringAsmr: Boolean = false

  /**
   * Round 2 (#23 / F4) & Round 4 (#17 / C6): Receives live cel-safe desk warmth tint updates,
   * updates viewport lighting non-destructively (<= +/-18%, allowed during ASMR when C6 owns warmth),
   * and triggers Mood Weather re-evaluation when Auto Mood Weather is enabled and unlocked.
   */
  fun onBiometricSignalUpdated(
    warmthR: Float,
    warmthG: Float,
    warmthB: Float,
    warmthActive: Boolean,
    allowDuringAsmr: Boolean = false
  ) {
    allowWarmthDuringAsmr = warmthActive && allowDuringAsmr
    gentleWarmthTint = if (warmthActive && warmthR.isFinite() && warmthG.isFinite() && warmthB.isFinite()) {
      Triple(warmthR.coerceIn(0.82f, 1.18f), warmthG.coerceIn(0.82f, 1.18f), warmthB.coerceIn(0.82f, 1.18f))
    } else {
      null
    }
    reapplyVisualsToViewport()

    val cur = _state.value
    val uiFlow = observedUiState
    val higherPri = observedHigherPriorityProbe
    if (uiFlow != null && cur.prefs.autoMoodWeatherEnabled && !cur.prefs.manualStageLock && !asmrActive) {
      if (higherPri?.invoke() == true) return
      val s = uiFlow.value
      val now = clockEpochSeconds()
      val dt = (now - lastSignalEpochSec).coerceIn(0.0, 30.0).toFloat()
      lastSignalEpochSec = now
      stepEvaluation(
        moodKind = s.bondState.mood,
        energy01 = s.bondState.energy01,
        routineSlot = s.activeRoutineSlot.name,
        pomodoroPhase = "Idle",
        justCompletedFocus = false,
        uninterruptedFocusMin = 0f,
        recentSentiment01 = 0.52f,
        dtSeconds = dt,
        nowEpochSec = now
      )
    }
  }

  /**
   * Pure reactive StateFlow observer over CompanionUiState (zero polling loop, zero battery wakeups,
   * and 100% compatible with coroutine TestDispatcher advanceUntilIdle). Uses at most a single
   * bounded one-shot dwell timer when Auto Mood Weather is explicitly opted-in and unlocked.
   */
  fun startObservingSignals(
    uiState: StateFlow<CompanionUiState>,
    isHigherPriorityStageActive: () -> Boolean
  ) {
    observedUiState = uiState
    observedHigherPriorityProbe = isHigherPriorityStageActive
    observerJob?.cancel()
    dwellJob?.cancel()
    observerJob = scope.launch {
      uiState
        .map { s ->
          MoodWeatherSignalInput(
            moodKind = s.bondState.mood,
            energy01 = s.bondState.energy01,
            routineSlot = s.activeRoutineSlot.name,
            asmrActive = s.activeActivity == "AsmrHeadRest",
            thermalTier = s.performanceTier,
            intensityScale = _state.value.prefs.intensityScale
          )
        }
        .distinctUntilChanged()
        .collect { sig ->
          val cur = _state.value
          if (!cur.prefs.autoMoodWeatherEnabled || cur.prefs.manualStageLock) {
            dwellJob?.cancel()
            return@collect
          }
          if (isHigherPriorityStageActive()) return@collect
          val now = clockEpochSeconds()
          val dt = (now - lastSignalEpochSec).coerceIn(0.0, 30.0).toFloat()
          lastSignalEpochSec = now
          val switched = stepEvaluation(
            moodKind = sig.moodKind,
            energy01 = sig.energy01,
            routineSlot = sig.routineSlot,
            pomodoroPhase = sig.pomodoroPhase,
            justCompletedFocus = sig.justCompletedFocusSprint,
            uninterruptedFocusMin = sig.uninterruptedFocusMinutes,
            recentSentiment01 = sig.recentSentiment01,
            dtSeconds = dt,
            nowEpochSec = now
          )
          dwellJob?.cancel()
          if (!switched && hysteresis.pendingPreset != hysteresis.activePreset) {
            val minHyst = maxOf(MoodWeatherSolver.MIN_HYSTERESIS_SECONDS, cur.prefs.hysteresisSeconds)
            val remainingHystSec = maxOf(0.0, minHyst - (now - hysteresis.lastTransitionEpochSec))
            val remainingDwellSec = maxOf(0.0, (MoodWeatherSolver.DEFAULT_DWELL_SECONDS - hysteresis.pendingDwellSec).toDouble())
            val waitSec = maxOf(remainingHystSec, remainingDwellSec).coerceIn(1.0, minHyst + 30.0)
            dwellJob = scope.launch {
              delay((waitSec * 1000.0).toLong())
              val latest = _state.value
              if (!latest.prefs.autoMoodWeatherEnabled || latest.prefs.manualStageLock) return@launch
              if (isHigherPriorityStageActive()) return@launch
              val commitNow = clockEpochSeconds()
              lastSignalEpochSec = commitNow
              stepEvaluation(
                moodKind = sig.moodKind,
                energy01 = sig.energy01,
                routineSlot = sig.routineSlot,
                pomodoroPhase = sig.pomodoroPhase,
                justCompletedFocus = sig.justCompletedFocusSprint,
                uninterruptedFocusMin = sig.uninterruptedFocusMinutes,
                recentSentiment01 = sig.recentSentiment01,
                dtSeconds = waitSec.toFloat(),
                nowEpochSec = commitNow
              )
            }
          }
        }
    }
  }

  fun hydrateFromDisk() {
    scope.launch(ioDispatcher) {
      val loaded = repository.loadMoodWeatherState()
      val preset = MoodAtmospherePreset.parse(loaded.activePreset)
      withContext(Dispatchers.Main) {
        hysteresis = hysteresis.copy(
          activePreset = preset,
          pendingPreset = preset,
          pendingDwellSec = 0f,
          hasInitialized = true
        )
        val spec = MoodWeatherSolver.buildPresetSpec(preset, loaded.intensityScale, thermalTier, asmrActive)
        val reason = when {
          loaded.manualStageLock -> "Stage locked by user — automatic mood weather paused"
          loaded.autoMoodWeatherEnabled -> spec.reasonSummary
          else -> "Manual stage control (Auto Mood Weather off)"
        }
        _state.update { it.copy(prefs = loaded, activeSpec = spec, reasonSummary = reason) }
        reapplyVisualsToViewport()
      }
    }
  }

  fun reapplyVisualsToViewport() {
    val cur = _state.value
    val active = (cur.prefs.autoMoodWeatherEnabled && !cur.prefs.manualStageLock) || cur.isManualPreviewActive
    val warmth = if (!asmrActive || allowWarmthDuringAsmr) gentleWarmthTint else null
    if (!active) {
      if (warmth != null) {
        val warmthOnlySpec = MoodWeatherSolver.buildPresetSpec(
          MoodAtmospherePreset.SereneClear,
          intensityScale = 0.5f,
          thermalTier = thermalTier,
          asmrSanctuaryClamp = false
        ).copy(
          tintR = warmth.first,
          tintG = warmth.second,
          tintB = warmth.third
        )
        viewportController.setMoodWeatherStateJson(warmthOnlySpec.toBridgeJson(active = true))
      } else {
        viewportController.setMoodWeatherStateJson(cur.activeSpec.toBridgeJson(active = false))
      }
      soundscapeEngine.clearMoodWeatherAudioOverlay()
      return
    }
    val baseSpec = cur.activeSpec
    val spec = if (warmth != null) {
      baseSpec.copy(
        tintR = (baseSpec.tintR * warmth.first).coerceIn(0.82f, 1.18f),
        tintG = (baseSpec.tintG * warmth.second).coerceIn(0.82f, 1.18f),
        tintB = (baseSpec.tintB * warmth.third).coerceIn(0.82f, 1.18f)
      )
    } else {
      baseSpec
    }
    viewportController.setMoodWeatherStateJson(spec.toBridgeJson(active = true))
    soundscapeEngine.setMoodWeatherAudioOverlay(
      MoodWeatherAudioOverlay(
        rainOffset = spec.rainAudioOffset,
        snowOffset = spec.snowAudioOffset,
        chimesOffset = spec.chimesAudioOffset,
        nightOffset = spec.nightAudioOffset,
        padWarmth01 = spec.padWarmth01
      )
    )
  }

  fun setAutoEnabled(enabled: Boolean) {
    val cur = _state.value
    val nextPrefs = cur.prefs.copy(autoMoodWeatherEnabled = enabled).sanitized()
    if (!enabled) {
      dwellJob?.cancel()
      _state.update {
        it.copy(
          prefs = nextPrefs,
          isManualPreviewActive = false,
          reasonSummary = "Manual stage control (Auto Mood Weather off)"
        )
      }
      reapplyVisualsToViewport()
      schedulePersist(nextPrefs, 0L)
      onStatusBanner("Auto Mood Weather turned off.")
      return
    }

    val reason = if (nextPrefs.manualStageLock) {
      "Auto Mood Weather armed — unlock stage to resume automatic shifts"
    } else {
      cur.activeSpec.reasonSummary
    }
    _state.update { it.copy(prefs = nextPrefs, isManualPreviewActive = false, reasonSummary = reason) }
    reapplyVisualsToViewport()
    schedulePersist(nextPrefs, 0L)
    onStatusBanner("Auto Mood Weather enabled (5m hysteresis).")
  }

  fun setManualStageLock(locked: Boolean, customReason: String? = null) {
    val cur = _state.value
    val nextPrefs = cur.prefs.copy(manualStageLock = locked).sanitized()
    if (locked) dwellJob?.cancel()
    hysteresis = hysteresis.copy(pendingPreset = hysteresis.activePreset, pendingDwellSec = 0f)
    val reason = if (locked) {
      customReason ?: "Stage locked by user — automatic mood weather paused"
    } else if (nextPrefs.autoMoodWeatherEnabled) {
      "Stage unlocked — active: ${hysteresis.activePreset.displayLabel}"
    } else {
      "Stage unlocked (enable Auto Mood Weather to adapt automatically)"
    }
    val nextSpec = if (!locked && nextPrefs.autoMoodWeatherEnabled) {
      MoodWeatherSolver.buildPresetSpec(hysteresis.activePreset, nextPrefs.intensityScale, thermalTier, asmrActive)
    } else {
      cur.activeSpec
    }
    _state.update { it.copy(prefs = nextPrefs, activeSpec = nextSpec, reasonSummary = reason) }
    if (!locked && nextPrefs.autoMoodWeatherEnabled) {
      reapplyVisualsToViewport()
    }
    schedulePersist(nextPrefs, 0L)
    onStatusBanner(if (locked) "Stage locked." else "Stage unlocked.")
  }

  fun setIntensityScale(intensity01: Float) {
    val safe = if (intensity01.isNaN() || intensity01.isInfinite()) 0.75f else intensity01.coerceIn(0f, 1f)
    val cur = _state.value
    val nextPrefs = cur.prefs.copy(intensityScale = safe).sanitized()
    val spec = MoodWeatherSolver.buildPresetSpec(
      MoodAtmospherePreset.parse(nextPrefs.activePreset),
      safe,
      thermalTier,
      asmrActive,
      cur.activeSpec.reasonSummary
    )
    _state.update { it.copy(prefs = nextPrefs, activeSpec = spec) }
    reapplyVisualsToViewport()
    schedulePersist(nextPrefs, 150L)
  }

  fun previewPreset(presetId: String, lockStage: Boolean = true) {
    val parsed = MoodAtmospherePreset.parse(presetId)
    val cur = _state.value
    val nextPrefs = cur.prefs.copy(
      activePreset = parsed.id,
      manualStageLock = if (lockStage) true else cur.prefs.manualStageLock
    ).sanitized()
    hysteresis = hysteresis.copy(
      activePreset = parsed,
      pendingPreset = parsed,
      pendingDwellSec = 0f,
      lastTransitionEpochSec = clockEpochSeconds()
    )
    val spec = MoodWeatherSolver.buildPresetSpec(parsed, nextPrefs.intensityScale, thermalTier, asmrActive)
    val reason = if (lockStage) "Manual atmosphere: ${parsed.displayLabel} (Stage Locked)" else spec.reasonSummary
    _state.update {
      it.copy(
        prefs = nextPrefs,
        activeSpec = spec,
        reasonSummary = reason,
        isManualPreviewActive = true
      )
    }
    reapplyVisualsToViewport()
    schedulePersist(nextPrefs, 0L)
  }

  fun notifyManualEnvironmentOverride(source: String) {
    val cur = _state.value
    _state.update { it.copy(isManualPreviewActive = false) }
    viewportController.setMoodWeatherStateJson(cur.activeSpec.toBridgeJson(active = false))
    soundscapeEngine.clearMoodWeatherAudioOverlay()
    if (cur.prefs.autoMoodWeatherEnabled && !cur.prefs.manualStageLock) {
      setManualStageLock(true, "Manual $source chosen — Stage Locked")
    }
  }

  fun setAsmrActive(active: Boolean) {
    val wasActive = asmrActive
    asmrActive = active
    val cur = _state.value
    val isControlling = (cur.prefs.autoMoodWeatherEnabled && !cur.prefs.manualStageLock) || cur.isManualPreviewActive
    if (active && isControlling) {
      val clamped = MoodWeatherSolver.buildPresetSpec(
        MoodAtmospherePreset.StarlitQuietNight,
        cur.prefs.intensityScale,
        thermalTier,
        asmrSanctuaryClamp = true
      )
      _state.update { it.copy(activeSpec = clamped, reasonSummary = clamped.reasonSummary) }
      reapplyVisualsToViewport()
    } else if (!active && wasActive && isControlling) {
      val restored = MoodWeatherSolver.buildPresetSpec(
        hysteresis.activePreset,
        cur.prefs.intensityScale,
        thermalTier,
        asmrSanctuaryClamp = false
      )
      val reason = if (cur.prefs.manualStageLock) {
        "Manual atmosphere: ${hysteresis.activePreset.displayLabel} (Stage Locked)"
      } else {
        restored.reasonSummary
      }
      _state.update { it.copy(activeSpec = restored, reasonSummary = reason) }
      reapplyVisualsToViewport()
    }
  }

  fun setThermalTier(tier: String) {
    thermalTier = tier.trim().lowercase().ifBlank { "nominal" }
    val cur = _state.value
    val refreshed = MoodWeatherSolver.buildPresetSpec(
      MoodAtmospherePreset.parse(cur.prefs.activePreset),
      cur.prefs.intensityScale,
      thermalTier,
      asmrActive,
      cur.activeSpec.reasonSummary
    )
    _state.update { it.copy(activeSpec = refreshed) }
    if ((cur.prefs.autoMoodWeatherEnabled && !cur.prefs.manualStageLock) || cur.isManualPreviewActive) {
      reapplyVisualsToViewport()
    }
  }

  fun stepEvaluation(
    moodKind: String,
    energy01: Float,
    routineSlot: String,
    pomodoroPhase: String,
    justCompletedFocus: Boolean,
    uninterruptedFocusMin: Float,
    recentSentiment01: Float,
    dtSeconds: Float,
    nowEpochSec: Double = clockEpochSeconds()
  ): Boolean {
    val cur = _state.value
    val src = biometricSource
    val hrv = if (src?.isAvailable == true) src.tryGetRelaxationIndex01() else -1f
    val evaluated = MoodWeatherSolver.evaluate(
      MoodWeatherSignalInput(
        moodKind = moodKind,
        energy01 = energy01,
        routineSlot = routineSlot,
        pomodoroPhase = pomodoroPhase,
        justCompletedFocusSprint = justCompletedFocus,
        uninterruptedFocusMinutes = uninterruptedFocusMin,
        recentSentiment01 = recentSentiment01,
        optionalHrvRelaxation01 = hrv,
        asmrActive = asmrActive,
        thermalTier = thermalTier,
        intensityScale = cur.prefs.intensityScale
      )
    )

    if (asmrActive) {
      _state.update { it.copy(activeSpec = evaluated, reasonSummary = evaluated.reasonSummary) }
      if (cur.prefs.autoMoodWeatherEnabled || cur.isManualPreviewActive) {
        reapplyVisualsToViewport()
      }
      return false
    }

    val (nextHyst, switched) = MoodWeatherSolver.stepHysteresis(
      state = hysteresis,
      candidate = evaluated.preset,
      nowEpochSec = nowEpochSec,
      dtSeconds = dtSeconds,
      autoEnabled = cur.prefs.autoMoodWeatherEnabled,
      manualStageLock = cur.prefs.manualStageLock,
      hysteresisSeconds = cur.prefs.hysteresisSeconds
    )
    hysteresis = nextHyst
    if (switched) {
      val nextPrefs = cur.prefs.copy(activePreset = evaluated.preset.id).sanitized()
      _state.update {
        it.copy(
          prefs = nextPrefs,
          activeSpec = evaluated,
          reasonSummary = evaluated.reasonSummary,
          isManualPreviewActive = false
        )
      }
      reapplyVisualsToViewport()
      schedulePersist(nextPrefs, 0L)
    }
    return switched
  }

  private fun schedulePersist(prefs: MoodWeatherPrefsState, debounceMs: Long) {
    persistJob?.cancel()
    persistJob = scope.launch(ioDispatcher) {
      if (debounceMs > 0L) delay(debounceMs)
      runCatching { repository.saveMoodWeatherState(prefs) }
    }
  }
}

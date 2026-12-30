package com.joyfulpascal.companion.ui.main

import com.joyfulpascal.companion.ai.FlowAppAllowlistFilter
import com.joyfulpascal.companion.ai.FlowAppFilterResult
import com.joyfulpascal.companion.ai.FlowGuardianEvaluation
import com.joyfulpascal.companion.ai.FlowGuardianHysteresisState
import com.joyfulpascal.companion.ai.FlowGuardianPreferences
import com.joyfulpascal.companion.ai.FlowGuardianSignalInput
import com.joyfulpascal.companion.ai.FlowGuardianSolver
import com.joyfulpascal.companion.ai.FlowGuardianState
import com.joyfulpascal.companion.ai.FlowManualOverride
import com.joyfulpascal.companion.ai.FlowShieldWidgetSnapshot
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.voice.MiyukiSoundscapeEngine
import java.util.Locale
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

data class FlowGuardianUiState(
  val preferences: FlowGuardianPreferences = FlowGuardianPreferences(),
  val evaluation: FlowGuardianEvaluation = FlowGuardianEvaluation(),
  val widgetSnapshot: FlowShieldWidgetSnapshot = FlowShieldWidgetSnapshot(),
  val isArmed: Boolean = false,
  val statusSummary: String = "Disarmed (Arm Per Session)"
)

/**
 * Feature #14 (C2) Android delegate for Deep-Work Flow Guardian.
 * Hosted inside [WellnessAndSafetyCoordinatorDelegate] so [MainScreenViewModel] gains zero lines.
 * Strictly DISARMED on boot; disarms cleanly on backgrounding; drives soundscape drum-strip,
 * cel-safe desk warmth, calm SippingTea activity (ASMR/Dance-safe), and PII-free Glance Widget badge.
 */
class FlowGuardianDelegate(
  private val scope: CoroutineScope,
  private val ioDispatcher: CoroutineDispatcher,
  private val repository: DataRepository,
  private val soundscapeEngine: MiyukiSoundscapeEngine?,
  private val onStatusBanner: (String) -> Unit,
  private val isAsmrActiveProvider: () -> Boolean = { false },
  private val isDanceOrSpeechActiveProvider: () -> Boolean = { false },
  private val isPerformanceStageActiveProvider: () -> Boolean = { false },
  private val currentActivityProvider: () -> String = { "SeatedIdle" },
  private val gentleSenseFatigueProvider: () -> Float = { -1f },
  private val onWarmthTintChanged: ((Float, Float, Float, Boolean) -> Unit)? = null,
  private val onRequestActivity: ((String) -> Unit)? = null,
  private val onWidgetSnapshotChanged: ((FlowShieldWidgetSnapshot) -> Unit)? = null,
  private val clockMs: () -> Long = { System.currentTimeMillis() }
) {
  private data class SideEffects(
    val evaluation: FlowGuardianEvaluation,
    val widgetSnapshot: FlowShieldWidgetSnapshot,
    val applySoundscape: Boolean,
    val clearSoundscape: Boolean,
    val warmthR: Float,
    val warmthG: Float,
    val warmthB: Float,
    val warmthActive: Boolean,
    val notifyWarmth: Boolean,
    val requestedActivity: String?,
    val widgetChanged: Boolean
  )

  private val gate = Any()
  private val persistMutex = Mutex()
  private var hysteresis = FlowGuardianHysteresisState()
  private var manualOverride = FlowManualOverride.None
  private var protectedStreakSeconds = 0f
  private var soundscapeApplied = false
  private var warmthApplied = false
  private var sipTeaAppliedByGuardian = false
  private var lastWidgetState = FlowGuardianState.Disarmed
  private var lastWidgetStreakMin = -1
  private var hydrateJob: Job? = null
  private var persistJob: Job? = null

  private val _state = MutableStateFlow(FlowGuardianUiState())
  val state: StateFlow<FlowGuardianUiState> = _state.asStateFlow()

  init {
    hydrateFromStorageAsync()
  }

  fun hydrateFromStorageAsync() {
    hydrateJob?.cancel()
    hydrateJob = scope.launch {
      val (loadedPrefs, loadedSnap) = withContext(ioDispatcher) {
        Pair(repository.loadFlowGuardianPreferences().sanitized(), repository.loadFlowShieldSnapshot().sanitized())
      }
      synchronized(gate) {
        val cur = _state.value
        val mergedStreak = maxOf(protectedStreakSeconds, loadedSnap.protectedStreakMinutes * 60f)
        protectedStreakSeconds = mergedStreak
        val mergedSnap = FlowGuardianSolver.mergeWidgetSnapshots(cur.widgetSnapshot, loadedSnap)
        if (cur.preferences.updatedAtUtcMs == 0L && !cur.isArmed) {
          _state.value = cur.copy(
            preferences = loadedPrefs,
            widgetSnapshot = mergedSnap,
            isArmed = false, // Strictly DISARMED on boot!
            statusSummary = "Disarmed (Arm Per Session) • Allowlist: ${loadedPrefs.allowedProcesses.size} apps"
          )
        } else if (cur.preferences.updatedAtUtcMs == 0L) {
          // User already armed before IO finished — preserve active armed state and only hydrate prefs/streak!
          _state.value = cur.copy(preferences = loadedPrefs, widgetSnapshot = mergedSnap)
        }
      }
    }
  }

  fun setArmed(armed: Boolean) {
    val fx = synchronized(gate) {
      if (!armed) {
        manualOverride = FlowManualOverride.None
        hysteresis = FlowGuardianHysteresisState()
      }
      evaluateLocked(
        prefs = _state.value.preferences,
        isArmed = armed,
        dtSeconds = 0f,
        switchesPerMinute = 0f,
        buildErrors = 0,
        buildWarnings = 0,
        calendarBlocks = 0,
        pomodoroMinutes = 0f
      )
    }
    dispatchEffectsOutsideLock(fx)
    onStatusBanner(
      if (armed) "C2 Flow Guardian armed for this session (fail-closed allowlist)."
      else "C2 Flow Guardian disarmed."
    )
  }

  fun setManualShieldOverride(override: FlowManualOverride) {
    val fx = synchronized(gate) {
      val nextArmed = if (override != FlowManualOverride.None) true else _state.value.isArmed
      manualOverride = override
      evaluateLocked(
        prefs = _state.value.preferences,
        isArmed = nextArmed,
        dtSeconds = 0f,
        switchesPerMinute = 0f,
        buildErrors = 0,
        buildWarnings = 0,
        calendarBlocks = 0,
        pomodoroMinutes = 0f
      )
    }
    dispatchEffectsOutsideLock(fx)
    val banner = when (override) {
      FlowManualOverride.ForceShield -> "Flow Shield active — softening Live Score into warm pads."
      FlowManualOverride.ForceCalmRecovery -> "Calm Tea Recovery active — warming stage & soothing audio."
      FlowManualOverride.None -> "Flow Shield manual override cleared."
    }
    onStatusBanner(banner)
  }

  fun releaseShield() {
    val fx = synchronized(gate) {
      manualOverride = FlowManualOverride.None
      hysteresis = FlowGuardianHysteresisState()
      evaluateLocked(
        prefs = _state.value.preferences,
        isArmed = false,
        dtSeconds = 0f,
        switchesPerMinute = 0f,
        buildErrors = 0,
        buildWarnings = 0,
        calendarBlocks = 0,
        pomodoroMinutes = 0f
      )
    }
    dispatchEffectsOutsideLock(fx)
    onStatusBanner("Flow Shield released & disarmed.")
  }

  fun evaluateSignals(
    dtSeconds: Float,
    switchesPerMinute: Float = 0f,
    buildErrors: Int = 0,
    buildWarnings: Int = 0,
    calendarBlocks: Int = 0,
    pomodoroMinutes: Float = 0f,
    gentleFatigueOverride: Float? = null,
    nowEpochSecOverride: Double? = null
  ): FlowGuardianEvaluation {
    val fx = synchronized(gate) {
      evaluateLocked(
        prefs = _state.value.preferences,
        isArmed = _state.value.isArmed,
        dtSeconds = dtSeconds,
        switchesPerMinute = switchesPerMinute,
        buildErrors = buildErrors,
        buildWarnings = buildWarnings,
        calendarBlocks = calendarBlocks,
        pomodoroMinutes = pomodoroMinutes,
        gentleFatigueOverride = gentleFatigueOverride,
        nowEpochSecOverride = nowEpochSecOverride
      )
    }
    dispatchEffectsOutsideLock(fx)
    return fx.evaluation
  }

  fun evaluateAllowlistSample(
    windowTitle: String?,
    processName: String?,
    isProtectedProcess: Boolean
  ): FlowAppFilterResult {
    val allow = synchronized(gate) { _state.value.preferences.allowedProcesses }
    return FlowAppAllowlistFilter.evaluate(windowTitle, processName, isProtectedProcess, allow)
  }

  fun addAllowlistedProcess(rawProcess: String): Boolean {
    if (FlowAppAllowlistFilter.matchesSensitiveToken(rawProcess)) return false
    val norm = FlowAppAllowlistFilter.normalizeProcessName(rawProcess)
    if (norm.isEmpty() || FlowAppAllowlistFilter.matchesSensitiveToken(norm)) return false
    var added = false
    updatePrefs { p ->
      if (p.allowedProcesses.size >= FlowGuardianPreferences.MAX_ALLOWED_PROCESSES ||
        p.allowedProcesses.any { it.equals(norm, ignoreCase = true) }
      ) {
        p
      } else {
        added = true
        p.copy(allowedProcesses = p.allowedProcesses + norm)
      }
    }
    return added
  }

  fun removeAllowlistedProcess(rawProcess: String): Boolean {
    val norm = FlowAppAllowlistFilter.normalizeProcessName(rawProcess)
    if (norm.isEmpty()) return false
    var removed = false
    updatePrefs { p ->
      val next = p.allowedProcesses.filterNot { it.equals(norm, ignoreCase = true) }
      if (next.size != p.allowedProcesses.size) removed = true
      p.copy(allowedProcesses = next)
    }
    return removed
  }

  fun setAutoSoftenSoundscape(enabled: Boolean) = updatePrefs { it.copy(autoSoftenSoundscape = enabled) }
  fun setAutoSipTeaOnRecovery(enabled: Boolean) = updatePrefs { it.copy(autoSipTeaOnRecovery = enabled) }

  fun mergeRemoteWidgetSnapshot(remote: FlowShieldWidgetSnapshot): FlowShieldWidgetSnapshot {
    val merged = synchronized(gate) {
      val next = FlowGuardianSolver.mergeWidgetSnapshots(_state.value.widgetSnapshot, remote)
      protectedStreakSeconds = maxOf(protectedStreakSeconds, next.protectedStreakMinutes * 60f)
      _state.value = _state.value.copy(widgetSnapshot = next)
      next
    }
    onWidgetSnapshotChanged?.invoke(merged)
    scope.launch(ioDispatcher) {
      persistMutex.withLock { runCatching { repository.saveFlowShieldSnapshot(merged) } }
    }
    return merged
  }

  fun onAsmrModeChanged(active: Boolean) {
    val fx = synchronized(gate) {
      if (!_state.value.isArmed && !soundscapeApplied && !warmthApplied && !sipTeaAppliedByGuardian) {
        return@synchronized null
      }
      evaluateLocked(
        prefs = _state.value.preferences,
        isArmed = _state.value.isArmed,
        dtSeconds = 0f,
        switchesPerMinute = 0f,
        buildErrors = 0,
        buildWarnings = 0,
        calendarBlocks = 0,
        pomodoroMinutes = 0f,
        asmrActiveOverride = active
      )
    }
    fx?.let { dispatchEffectsOutsideLock(it) }
  }

  fun onHostPaused() {
    val fx = synchronized(gate) {
      manualOverride = FlowManualOverride.None
      hysteresis = FlowGuardianHysteresisState()
      evaluateLocked(
        prefs = _state.value.preferences,
        isArmed = false,
        dtSeconds = 0f,
        switchesPerMinute = 0f,
        buildErrors = 0,
        buildWarnings = 0,
        calendarBlocks = 0,
        pomodoroMinutes = 0f
      )
    }
    dispatchEffectsOutsideLock(fx)
  }

  fun cancelJobs() {
    hydrateJob?.cancel()
    persistJob?.cancel()
    onHostPaused()
  }

  private fun updatePrefs(mutator: (FlowGuardianPreferences) -> FlowGuardianPreferences) {
    val fx = synchronized(gate) {
      val cur = _state.value.preferences
      val next = mutator(cur).copy(updatedAtUtcMs = maxOf(clockMs(), cur.updatedAtUtcMs + 1L)).sanitized()
      evaluateLocked(
        prefs = next,
        isArmed = _state.value.isArmed,
        dtSeconds = 0f,
        switchesPerMinute = 0f,
        buildErrors = 0,
        buildWarnings = 0,
        calendarBlocks = 0,
        pomodoroMinutes = 0f
      )
    }
    dispatchEffectsOutsideLock(fx)
    persistPrefsAsync()
  }

  private fun evaluateLocked(
    prefs: FlowGuardianPreferences,
    isArmed: Boolean,
    dtSeconds: Float,
    switchesPerMinute: Float,
    buildErrors: Int,
    buildWarnings: Int,
    calendarBlocks: Int,
    pomodoroMinutes: Float,
    gentleFatigueOverride: Float? = null,
    nowEpochSecOverride: Double? = null,
    asmrActiveOverride: Boolean? = null
  ): SideEffects {
    val nowMs = clockMs()
    val nowEpoch = nowEpochSecOverride ?: (nowMs / 1000.0)
    val asmrActive = asmrActiveOverride ?: isAsmrActiveProvider()
    val perfStage = isPerformanceStageActiveProvider()
    val danceOrSpeech = perfStage || isDanceOrSpeechActiveProvider()
    val f4Fatigue = gentleFatigueOverride ?: gentleSenseFatigueProvider()

    val input = FlowGuardianSignalInput(
      isArmed = isArmed,
      manualOverride = manualOverride,
      windowSwitchesPerMinute = switchesPerMinute,
      buildErrorCount = buildErrors,
      buildWarningCount = buildWarnings,
      upcomingCalendarBlocksNext2h = calendarBlocks,
      gentleSenseFatigue01 = f4Fatigue,
      pomodoroFocusMinutes = pomodoroMinutes,
      isAsmrActive = asmrActive,
      isFullscreenDndActive = false,
      isDanceOrSpeechActive = danceOrSpeech,
      isPerformanceStageActive = perfStage,
      isColdHibernated = false
    )

    val (eval, nextHyst) = FlowGuardianSolver.evaluate(prefs, input, hysteresis, dtSeconds, nowEpoch)
    hysteresis = nextHyst

    if (eval.state == FlowGuardianState.FlowShielded || eval.state == FlowGuardianState.CalmRecovery) {
      if (dtSeconds > 0f) {
        protectedStreakSeconds = minOf(1440f * 60f, protectedStreakSeconds + dtSeconds)
      }
    }

    val streakMins = (protectedStreakSeconds / 60f).toInt()
    val widgetSnap = FlowGuardianSolver.buildSafeWidgetSnapshot(eval.state, streakMins, nowMs)
    val widgetChanged = eval.state != lastWidgetState || streakMins != lastWidgetStreakMin
    if (widgetChanged) {
      lastWidgetState = eval.state
      lastWidgetStreakMin = streakMins
    }

    val summary = if (!isArmed) {
      "Disarmed (Arm Per Session) • Allowlist: ${prefs.allowedProcesses.size} apps"
    } else {
      String.format(
        Locale.US,
        "%s (%.0f%% load • %dm streak) • Strip %.0f%%",
        FlowGuardianSolver.toSafeWidgetReasonLabel(eval.state),
        eval.overloadScore01 * 100f,
        streakMins,
        eval.drumStrip01 * 100f
      )
    }

    _state.value = FlowGuardianUiState(
      preferences = prefs,
      evaluation = eval,
      widgetSnapshot = widgetSnap,
      isArmed = isArmed,
      statusSummary = summary
    )

    val wantSoundscape = eval.drumStrip01 > 0.01f || eval.padWarmth01 > 0.01f
    val clearSoundscape = !wantSoundscape && soundscapeApplied
    soundscapeApplied = wantSoundscape

    val wantWarmth = eval.warmthTintR > 1.002f || eval.warmthTintB < 0.998f
    val notifyWarmth = wantWarmth || warmthApplied
    warmthApplied = wantWarmth

    var reqAct: String? = null
    if (eval.recommendSippingTea && !sipTeaAppliedByGuardian) {
      sipTeaAppliedByGuardian = true
      reqAct = "SippingTea"
    } else if (!eval.recommendSippingTea && sipTeaAppliedByGuardian) {
      sipTeaAppliedByGuardian = false
      val curAct = currentActivityProvider()
      if (!asmrActive && !danceOrSpeech &&
        (curAct.equals("SippingTea", ignoreCase = true) || curAct.equals("SipTea", ignoreCase = true))
      ) {
        reqAct = "SeatedIdle"
      }
    }

    return SideEffects(
      evaluation = eval,
      widgetSnapshot = widgetSnap,
      applySoundscape = wantSoundscape,
      clearSoundscape = clearSoundscape,
      warmthR = if (wantWarmth) eval.warmthTintR else 1f,
      warmthG = if (wantWarmth) eval.warmthTintG else 1f,
      warmthB = if (wantWarmth) eval.warmthTintB else 1f,
      warmthActive = wantWarmth,
      notifyWarmth = notifyWarmth,
      requestedActivity = reqAct,
      widgetChanged = widgetChanged
    )
  }

  private fun dispatchEffectsOutsideLock(fx: SideEffects) {
    if (fx.applySoundscape) {
      soundscapeEngine?.setFlowGuardianStemProfile(fx.evaluation.drumStrip01, fx.evaluation.padWarmth01)
    } else if (fx.clearSoundscape) {
      soundscapeEngine?.clearFlowGuardianStemProfile()
    }
    if (fx.notifyWarmth) {
      onWarmthTintChanged?.invoke(fx.warmthR, fx.warmthG, fx.warmthB, fx.warmthActive)
    }
    fx.requestedActivity?.let { onRequestActivity?.invoke(it) }
    if (fx.widgetChanged) {
      onWidgetSnapshotChanged?.invoke(fx.widgetSnapshot)
      scope.launch(ioDispatcher) {
        persistMutex.withLock { runCatching { repository.saveFlowShieldSnapshot(fx.widgetSnapshot) } }
      }
    }
  }

  private fun persistPrefsAsync() {
    persistJob = scope.launch(ioDispatcher) {
      persistMutex.withLock {
        val latest = synchronized(gate) { _state.value.preferences }
        runCatching { repository.saveFlowGuardianPreferences(latest) }
      }
    }
  }
}

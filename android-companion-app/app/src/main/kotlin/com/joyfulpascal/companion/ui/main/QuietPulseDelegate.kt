package com.joyfulpascal.companion.ui.main

import com.joyfulpascal.companion.ai.AndroidEmgGestureProvider
import com.joyfulpascal.companion.ai.ManagedStubEmgGestureProvider
import com.joyfulpascal.companion.ai.QuietPulseActionKind
import com.joyfulpascal.companion.ai.QuietPulseEngine
import com.joyfulpascal.companion.ai.QuietPulseGestureKind
import com.joyfulpascal.companion.ai.QuietPulsePatternKind
import com.joyfulpascal.companion.ai.QuietPulsePreferences
import com.joyfulpascal.companion.ai.QuietPulseSignalPayload
import com.joyfulpascal.companion.ai.VolumeDoubleTapDetector
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.sensors.PixelHapticsFeedback
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext

data class QuietPulseIndicator(
  val timestampMs: Long,
  val source: String,
  val gesture: QuietPulseGestureKind,
  val pattern: QuietPulsePatternKind,
  val action: QuietPulseActionKind,
  val summary: String
)

data class QuietPulseUiState(
  val preferences: QuietPulsePreferences = QuietPulsePreferences(),
  val indicators: List<QuietPulseIndicator> = emptyList(),
  val lastStatusSummary: String = "Quiet Pocket Link off (opt-in • RAM-only • ASMR-safe)",
  val bleConnected: Boolean = false,
  val bleDeviceLabel: String = "No BLE Wearable",
  val isThermalPaused: Boolean = false,
  val isPollLoopArmed: Boolean = false
)

/**
 * Coordinates Roadmap #22 (F2) Silent Micro-Gesture &amp; Haptic Pocket Link ("Quiet Pulse") on Android.
 *
 * Guardrails:
 *  - Opt-in (disabled by default); only preferences persisted via AES-256-GCM (zero telemetry stored).
 *  - Bounded RAM-only indicator ring (&lt;= 64) purged synchronously on opt-out, host pause, or shutdown.
 *  - Foreground-only Volume-Rocker double-tap detector active ONLY when opted-in and voice/chat/singing idle.
 *  - Zero listening sockets on Android: armed foreground Wi-Fi poll loop fetches Desktop outbound pulses
 *    over encrypted v3 LAN Mesh and pauses immediately on background or severe thermal state.
 */
class QuietPulseDelegate(
  private val scope: CoroutineScope,
  private val ioDispatcher: CoroutineDispatcher,
  private val repository: DataRepository,
  private val haptics: PixelHapticsFeedback,
  private val hapticsEnabledProvider: () -> Boolean = { true },
  private val isAsmrActiveProvider: () -> Boolean = { false },
  private val onExchangeQuietPulseSignal: (signalWireJson: String, forceImmediate: Boolean, onResponseJson: (String) -> Unit) -> Unit = { _, _, _ -> },
  private val onStatusBanner: (String) -> Unit = {},
  private val bleProvider: AndroidEmgGestureProvider = ManagedStubEmgGestureProvider(),
  private val clockMs: () -> Long = { System.currentTimeMillis() },
  private val pollIntervalMs: Long = 4_000L,
  private val enableBackgroundPollLoop: Boolean = true
) {
  private val stateLock = Any()
  private val indicatorRing = ArrayDeque<QuietPulseIndicator>(QuietPulseEngine.MAX_RING_BUFFER_INDICATORS)
  private val volumeDetector = VolumeDoubleTapDetector()

  private var prefs = QuietPulsePreferences()
  private var userMutated = false
  private var isHostPaused = false
  private var isSevereThermal = false
  private var disposed = false

  private val persistMutex = Mutex()
  private var initJob: Job? = null
  private var persistJob: Job? = null
  private var pollJob: Job? = null

  private val _state = MutableStateFlow(QuietPulseUiState())
  val state: StateFlow<QuietPulseUiState> = _state.asStateFlow()

  init {
    initJob = scope.launch {
      val loaded = withContext(ioDispatcher) {
        runCatching { repository.loadQuietPulsePreferences() }.getOrDefault(QuietPulsePreferences())
      }
      val shouldProceed = synchronized(stateLock) {
        if (disposed) {
          false
        } else {
          if (!userMutated) {
            prefs = loaded.sanitized()
          }
          true
        }
      }
      if (shouldProceed) {
        syncBleAndPolling()
        publishState()
      }
    }
  }

  fun setEnabled(enabled: Boolean) {
    synchronized(stateLock) {
      userMutated = true
      prefs = prefs.copy(enabled = enabled).sanitized()
      if (!enabled) {
        purgeRamLocked()
      }
    }
    syncBleAndPolling()
    persistPrefsAsync()
    publishState(
      if (enabled) "Quiet Pocket Link armed (RAM-only • ASMR-safe)"
      else "Quiet Pocket Link off (RAM buffers purged)"
    )
  }

  fun setVolumeShortcutEnabled(enabled: Boolean) {
    synchronized(stateLock) {
      userMutated = true
      prefs = prefs.copy(volumeShortcutEnabled = enabled).sanitized()
      if (!enabled) volumeDetector.reset()
    }
    persistPrefsAsync()
    publishState(
      if (enabled) "Foreground Volume-Down double-tap armed"
      else "Foreground Volume-Down shortcut off"
    )
  }

  fun setPomodoroHapticSyncEnabled(enabled: Boolean) {
    synchronized(stateLock) {
      userMutated = true
      prefs = prefs.copy(pomodoroHapticSyncEnabled = enabled).sanitized()
    }
    persistPrefsAsync()
    publishState()
  }

  fun setAsmrBreathHapticEnabled(enabled: Boolean) {
    synchronized(stateLock) {
      userMutated = true
      prefs = prefs.copy(asmrBreathHapticEnabled = enabled).sanitized()
    }
    persistPrefsAsync()
    publishState()
  }

  fun setBleWearableEnabled(enabled: Boolean) {
    synchronized(stateLock) {
      userMutated = true
      prefs = prefs.copy(bleWearableEnabled = enabled).sanitized()
    }
    syncBleAndPolling()
    persistPrefsAsync()
    publishState()
  }

  fun setHapticIntensity(intensity01: Float) {
    synchronized(stateLock) {
      userMutated = true
      prefs = prefs.copy(hapticIntensity01 = QuietPulseEngine.sanitizeIntensity(intensity01)).sanitized()
    }
    persistPrefsAsync()
    publishState()
  }

  fun setVolumeDoubleTapAction(action: QuietPulseActionKind) {
    val safe = when (action) {
      QuietPulseActionKind.SAVE_QUIET_BOOKMARK,
      QuietPulseActionKind.SILENT_CHECK_IN,
      QuietPulseActionKind.TOGGLE_POMODORO,
      QuietPulseActionKind.SEND_WARM_PULSE -> action
      else -> QuietPulseActionKind.SAVE_QUIET_BOOKMARK
    }
    synchronized(stateLock) {
      userMutated = true
      prefs = prefs.copy(volumeDoubleTapAction = safe).sanitized()
    }
    persistPrefsAsync()
    publishState()
  }

  fun playTestPulse(pattern: QuietPulsePatternKind): Boolean {
    if (pattern == QuietPulsePatternKind.NONE) return false
    val isAsmr = isAsmrActiveProvider()
    val intensity: Float
    val isEnabled: Boolean
    synchronized(stateLock) {
      isEnabled = !disposed && prefs.enabled && !isHostPaused
      intensity = if (isAsmr || pattern == QuietPulsePatternKind.ASMR_BREATH_PULSE) {
        minOf(prefs.hapticIntensity01, 0.55f)
      } else {
        prefs.hapticIntensity01
      }
      if (!isEnabled) return false
      recordIndicatorLocked(
        source = "Test",
        gesture = QuietPulseGestureKind.NONE,
        pattern = pattern,
        action = QuietPulseActionKind.SEND_WARM_PULSE,
        summary = "Played ${pattern.label} haptic"
      )
    }
    val breathHz = if (pattern == QuietPulsePatternKind.ASMR_BREATH_PULSE) 0.14f else 0f
    val played = haptics.playQuietPulse(
      code = pattern.toHapticCode(),
      intensity01 = intensity,
      hapticsEnabled = hapticsEnabledProvider(),
      breathHz = breathHz
    )
    publishState("Test pulse: ${pattern.label}")
    return played
  }

  fun sendPhoneAction(
    action: QuietPulseActionKind,
    gesture: QuietPulseGestureKind = QuietPulseGestureKind.NONE
  ): Boolean {
    if (action == QuietPulseActionKind.NONE) return false
    val ackPattern = when (action) {
      QuietPulseActionKind.SAVE_QUIET_BOOKMARK -> QuietPulsePatternKind.QUIET_BOOKMARK_ACK
      QuietPulseActionKind.SILENT_CHECK_IN -> QuietPulsePatternKind.GENTLE_CHECK_IN
      QuietPulseActionKind.TOGGLE_POMODORO -> QuietPulsePatternKind.POMODORO_FOCUS_START
      QuietPulseActionKind.TOGGLE_VOICE_MUTE,
      QuietPulseActionKind.SEND_WARM_PULSE -> QuietPulsePatternKind.SOFT_HEARTBEAT
      QuietPulseActionKind.NONE -> QuietPulsePatternKind.NONE
    }

    val isAsmr = isAsmrActiveProvider()
    val wireJson: String
    val intensity: Float
    val nowMs = clockMs()
    synchronized(stateLock) {
      if (disposed || !prefs.enabled || isHostPaused) return false
      intensity = if (isAsmr) minOf(prefs.hapticIntensity01, 0.55f) else prefs.hapticIntensity01
      val payload = QuietPulseSignalPayload(
        direction = QuietPulseEngine.DIRECTION_PHONE_TO_DESKTOP,
        pattern = ackPattern,
        gesture = gesture,
        action = action,
        intensity01 = intensity,
        breathHz = 0f,
        timestampMs = nowMs
      )
      wireJson = QuietPulseEngine.serializeSignalWireJson(payload)
      recordIndicatorLocked(
        source = if (gesture == QuietPulseGestureKind.VOLUME_DOUBLE_TAP) "VolumeTap" else "Phone",
        gesture = gesture,
        pattern = ackPattern,
        action = action,
        summary = "Sent ${action.label} to Desktop"
      )
    }

    haptics.playQuietPulse(
      code = ackPattern.toHapticCode(),
      intensity01 = intensity,
      hapticsEnabled = hapticsEnabledProvider(),
      breathHz = 0f
    )

    onExchangeQuietPulseSignal(wireJson, true) { responseJson ->
      handleDesktopResponseJson(responseJson)
    }

    val msg = "Quiet Pulse: ${action.label}"
    publishState(msg)
    if (!isAsmr) {
      onStatusBanner(msg)
    }
    return true
  }

  /**
   * Guarded foreground-only Volume-Down key hook invoked from MainActivity.onKeyDown.
   * Only consumes the completing tap of a double-tap (&lt;= 420 ms) when Quiet Pulse + Volume
   * Shortcut are opted-in and voice/chat/singing are idle.
   */
  fun onVolumeDownKeyPressed(isChatOrVoiceBusy: Boolean): Boolean {
    val actionToFire: QuietPulseActionKind? = synchronized(stateLock) {
      if (disposed || !prefs.enabled || !prefs.volumeShortcutEnabled || isHostPaused || isChatOrVoiceBusy) {
        return false
      }
      if (volumeDetector.onVolumeTap(clockMs())) prefs.volumeDoubleTapAction else null
    }
    if (actionToFire != null) {
      sendPhoneAction(actionToFire, QuietPulseGestureKind.VOLUME_DOUBLE_TAP)
      return true
    }
    return false
  }

  /**
   * Validates and plays any Desktop outbound haptic pulses returned in `QUIET_PULSE_SIGNAL_RES`.
   */
  fun handleDesktopResponseJson(rawJson: String): Int {
    val pulses = QuietPulseEngine.parseOutboundPulsesResponseJson(rawJson)
    if (pulses.isEmpty()) return 0

    val isAsmr = isAsmrActiveProvider()
    val toPlay = mutableListOf<Triple<QuietPulsePatternKind, Float, Float>>()
    synchronized(stateLock) {
      if (disposed || !prefs.enabled || isHostPaused || isSevereThermal) return 0
      for (pulse in pulses) {
        if (pulse.pattern == QuietPulsePatternKind.NONE) continue
        if ((pulse.pattern == QuietPulsePatternKind.POMODORO_FOCUS_START ||
            pulse.pattern == QuietPulsePatternKind.POMODORO_BREAK_WAVE) &&
          !prefs.pomodoroHapticSyncEnabled
        ) {
          continue
        }
        if (pulse.pattern == QuietPulsePatternKind.ASMR_BREATH_PULSE && !prefs.asmrBreathHapticEnabled) {
          continue
        }
        val effectiveIntensity = if (isAsmr || pulse.pattern == QuietPulsePatternKind.ASMR_BREATH_PULSE) {
          minOf(pulse.intensity01, prefs.hapticIntensity01, 0.55f)
        } else {
          minOf(pulse.intensity01, prefs.hapticIntensity01)
        }
        toPlay.add(Triple(pulse.pattern, effectiveIntensity, pulse.breathHz))
        recordIndicatorLocked(
          source = "DesktopLAN",
          gesture = pulse.gesture,
          pattern = pulse.pattern,
          action = pulse.action,
          summary = "Desktop pulse: ${pulse.pattern.label}"
        )
      }
    }

    val hapticsOn = hapticsEnabledProvider()
    for ((pattern, inten, bhz) in toPlay) {
      haptics.playQuietPulse(pattern.toHapticCode(), inten, hapticsOn, bhz)
    }
    if (toPlay.isNotEmpty()) {
      publishState("Received ${toPlay.last().first.label} from Desktop")
    }
    return toPlay.size
  }

  fun onThermalTierChanged(tierWireToken: String) {
    val severe = tierWireToken.equals("severe", ignoreCase = true)
    synchronized(stateLock) {
      if (isSevereThermal == severe) return
      isSevereThermal = severe
    }
    syncBleAndPolling()
    publishState(
      if (severe) "Quiet Pulse LAN poll paused (thermal protection)"
      else null
    )
  }

  fun onHostPaused() {
    synchronized(stateLock) {
      isHostPaused = true
      purgeRamLocked()
    }
    stopPollLoop()
    bleProvider.disarm()
    publishState()
  }

  fun onHostResumed() {
    synchronized(stateLock) {
      isHostPaused = false
    }
    syncBleAndPolling()
    publishState()
  }

  fun cancelJobs() {
    val toCancelInit: Job?
    val toCancelPoll: Job?
    val toCancelPersist: Job?
    synchronized(stateLock) {
      disposed = true
      toCancelInit = initJob
      initJob = null
      toCancelPoll = pollJob
      pollJob = null
      toCancelPersist = persistJob
      persistJob = null
      purgeRamLocked()
    }
    toCancelInit?.cancel()
    toCancelPoll?.cancel()
    toCancelPersist?.cancel()
    bleProvider.disarm()
    publishState()
  }

  private fun syncBleAndPolling() {
    val shouldArmBle: Boolean
    val shouldPoll: Boolean
    var jobToCancel: Job? = null
    synchronized(stateLock) {
      shouldArmBle = !disposed && prefs.enabled && prefs.bleWearableEnabled && !isHostPaused
      shouldPoll = !disposed && enableBackgroundPollLoop && prefs.enabled && !isHostPaused && !isSevereThermal
      if (!shouldPoll) {
        jobToCancel = pollJob
        pollJob = null
      } else if (pollJob?.isActive != true) {
        val interval = pollIntervalMs.coerceAtLeast(1_500L)
        pollJob = scope.launch {
          try {
            while (isActive) {
              val active = synchronized(stateLock) { !disposed && prefs.enabled && !isHostPaused && !isSevereThermal }
              if (!active) break
              val pollPayload = QuietPulseSignalPayload(
                direction = QuietPulseEngine.DIRECTION_POLL,
                pattern = QuietPulsePatternKind.NONE,
                gesture = QuietPulseGestureKind.NONE,
                action = QuietPulseActionKind.NONE,
                intensity01 = synchronized(stateLock) { prefs.hapticIntensity01 },
                breathHz = 0f,
                timestampMs = clockMs()
              )
              val wireJson = QuietPulseEngine.serializeSignalWireJson(pollPayload)
              onExchangeQuietPulseSignal(wireJson, false) { responseJson ->
                handleDesktopResponseJson(responseJson)
              }
              delay(interval)
            }
          } catch (ce: CancellationException) {
            throw ce
          }
        }
      }
    }
    jobToCancel?.cancel()

    if (shouldArmBle) {
      bleProvider.arm { gesture, _ ->
        val action = synchronized(stateLock) {
          if (!disposed && prefs.enabled && prefs.bleWearableEnabled && !isHostPaused) prefs.volumeDoubleTapAction else QuietPulseActionKind.NONE
        }
        if (action != QuietPulseActionKind.NONE) {
          sendPhoneAction(action, gesture)
        }
      }
    } else {
      bleProvider.disarm()
    }
  }

  private fun stopPollLoop() {
    val job = synchronized(stateLock) {
      val prev = pollJob
      pollJob = null
      prev
    }
    job?.cancel()
  }

  private fun purgeRamLocked() {
    indicatorRing.clear()
    volumeDetector.reset()
  }

  private fun recordIndicatorLocked(
    source: String,
    gesture: QuietPulseGestureKind,
    pattern: QuietPulsePatternKind,
    action: QuietPulseActionKind,
    summary: String
  ) {
    while (indicatorRing.size >= QuietPulseEngine.MAX_RING_BUFFER_INDICATORS) {
      indicatorRing.removeFirst()
    }
    indicatorRing.addLast(
      QuietPulseIndicator(
        timestampMs = clockMs(),
        source = source,
        gesture = gesture,
        pattern = pattern,
        action = action,
        summary = summary
      )
    )
  }

  private fun persistPrefsAsync() {
    val shouldLaunch = synchronized(stateLock) { !disposed }
    if (!shouldLaunch) return
    val job = scope.launch(ioDispatcher) {
      persistMutex.withLock {
        val latest = synchronized(stateLock) {
          if (disposed) null else prefs.sanitized()
        } ?: return@withLock
        runCatching { repository.saveQuietPulsePreferences(latest) }
      }
    }
    synchronized(stateLock) {
      if (disposed) job.cancel() else persistJob = job
    }
  }

  private fun publishState(statusOverride: String? = null) {
    val snapPrefs: QuietPulsePreferences
    val snapIndicators: List<QuietPulseIndicator>
    val snapThermal: Boolean
    val pollArmed: Boolean
    synchronized(stateLock) {
      snapPrefs = prefs
      snapIndicators = indicatorRing.toList()
      snapThermal = isSevereThermal
      pollArmed = pollJob?.isActive == true
    }
    val fallbackSummary = when {
      !snapPrefs.enabled -> "Quiet Pocket Link off (opt-in • RAM-only • ASMR-safe)"
      snapThermal -> "Quiet Pulse LAN poll paused (thermal protection)"
      snapIndicators.isNotEmpty() -> {
        val last = snapIndicators.last()
        "RAM ring (${snapIndicators.size}/${QuietPulseEngine.MAX_RING_BUFFER_INDICATORS}) • [${last.source}] ${last.summary}"
      }
      else -> "Quiet Pocket Link armed (RAM ring 0/64 • Wi-Fi LAN ready)"
    }
    _state.update {
      it.copy(
        preferences = snapPrefs,
        indicators = snapIndicators,
        lastStatusSummary = statusOverride ?: fallbackSummary,
        bleConnected = bleProvider.isConnected,
        bleDeviceLabel = bleProvider.deviceLabel,
        isThermalPaused = snapThermal,
        isPollLoopArmed = pollArmed
      )
    }
  }
}

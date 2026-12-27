package com.joyfulpascal.companion.ui.components

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.os.Build
import android.os.PowerManager
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch

/**
 * Pixel 10 Pro XL adaptive thermal & concurrent Gemini Nano performance tiers.
 * Ordered by throttling severity so step-down is immediate while step-up enforces cooldown hysteresis.
 */
enum class ThermalPerformanceTier(
  val wireToken: String,
  val targetFps: Int,
  val thermalDprScale: Float,
  val postFxEnabled: Boolean,
  val severityRank: Int
) {
  NOMINAL(
    wireToken = "nominal",
    targetFps = 60,
    thermalDprScale = 1.0f,
    postFxEnabled = true,
    severityRank = 0
  ),
  MODERATE(
    wireToken = "moderate",
    targetFps = 45,
    thermalDprScale = 0.85f,
    postFxEnabled = true,
    severityRank = 1
  ),
  MODERATE_30(
    wireToken = "moderate_30",
    targetFps = 30,
    thermalDprScale = 0.85f,
    postFxEnabled = true,
    severityRank = 2
  ),
  SEVERE(
    wireToken = "severe",
    targetFps = 30,
    thermalDprScale = 0.65f,
    postFxEnabled = false,
    severityRank = 3
  );

  companion object {
    fun resolveDesired(thermalStatus: Int, isGeminiNanoStreaming: Boolean): ThermalPerformanceTier {
      if (thermalStatus >= PowerManager.THERMAL_STATUS_SEVERE) {
        return SEVERE
      }
      if (thermalStatus >= PowerManager.THERMAL_STATUS_MODERATE) {
        return if (isGeminiNanoStreaming) MODERATE_30 else MODERATE
      }
      return if (isGeminiNanoStreaming) MODERATE else NOMINAL
    }

    /**
     * F8 Longevity Engine eco & Android battery-saver aware tier resolver.
     * Preserves the 2-arg [resolveDesired] contract while applying Eco (MODERATE) and
     * Power-Save (MODERATE_30) floors without ever weakening SEVERE thermal protection.
     */
    fun resolveDesired(
      thermalStatus: Int,
      isGeminiNanoStreaming: Boolean,
      ecoLongevityEnabled: Boolean,
      isPowerSaveMode: Boolean
    ): ThermalPerformanceTier {
      val base = resolveDesired(thermalStatus, isGeminiNanoStreaming)
      if (base == SEVERE) return SEVERE
      val ecoFloor = when {
        isPowerSaveMode -> MODERATE_30
        ecoLongevityEnabled -> MODERATE
        else -> NOMINAL
      }
      return if (ecoFloor.severityRank > base.severityRank) ecoFloor else base
    }
  }
}

/**
 * Listens to Android PowerManager thermal status (API 29+) and active Gemini Nano NPU inference
 * with minimum 8-second cooldown hysteresis before stepping back up to higher FPS/DPR tiers.
 */
class ThermalPerformanceMonitor(
  private val context: Context?,
  private val scope: CoroutineScope,
  private val onTierChanged: (ThermalPerformanceTier) -> Unit,
  private val cooldownHoldMs: Long = DEFAULT_COOLDOWN_HOLD_MS,
  private val clockMs: () -> Long = { System.nanoTime() / 1_000_000L }
) {

  companion object {
    const val DEFAULT_COOLDOWN_HOLD_MS: Long = 8_000L
  }

  private val lock = Any()
  private val dispatchLock = Any()
  private val _currentTier = MutableStateFlow(ThermalPerformanceTier.NOMINAL)
  val currentTier: StateFlow<ThermalPerformanceTier> = _currentTier.asStateFlow()

  private var currentThermalStatus: Int = PowerManager.THERMAL_STATUS_NONE
  private var isGeminiNanoStreaming: Boolean = false
  private var ecoLongevityEnabled: Boolean = false
  private var isPowerSaveMode: Boolean = false
  private var activeTier: ThermalPerformanceTier = ThermalPerformanceTier.NOMINAL
  private var lastDispatchedTier: ThermalPerformanceTier = ThermalPerformanceTier.NOMINAL
  private var lastDesiredRank: Int = ThermalPerformanceTier.NOMINAL.severityRank
  private var cooldownStartMs: Long? = null
  private var recoveryJob: Job? = null
  private var recoveryToken: Long = 0L
  private var isStarted: Boolean = false
  private var isStopped: Boolean = false
  private var registeredPowerManager: PowerManager? = null
  private var powerSaveReceiverRegistered: Boolean = false

  private val thermalListener = PowerManager.OnThermalStatusChangedListener { status ->
    onThermalStatusChanged(status)
  }

  private val powerSaveReceiver = object : BroadcastReceiver() {
    override fun onReceive(ctx: Context?, intent: Intent?) {
      if (intent?.action != PowerManager.ACTION_POWER_SAVE_MODE_CHANGED) return
      val pm = runCatching { (ctx ?: context)?.getSystemService(PowerManager::class.java) }.getOrNull()
      if (pm != null) {
        setPowerSaveMode(runCatching { pm.isPowerSaveMode }.getOrDefault(false))
      }
    }
  }

  fun start() {
    var initialStatus: Int? = null
    var initialPowerSave: Boolean? = null
    synchronized(lock) {
      if (isStarted) return
      isStarted = true
      isStopped = false
      val pm = runCatching { context?.getSystemService(PowerManager::class.java) }.getOrNull()
      if (pm != null) {
        runCatching {
          pm.addThermalStatusListener(thermalListener)
          registeredPowerManager = pm
          initialStatus = pm.currentThermalStatus
          initialPowerSave = pm.isPowerSaveMode
        }
      }
      val appCtx = context
      if (appCtx != null && !powerSaveReceiverRegistered) {
        runCatching {
          val filter = IntentFilter(PowerManager.ACTION_POWER_SAVE_MODE_CHANGED)
          if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            appCtx.registerReceiver(powerSaveReceiver, filter, Context.RECEIVER_NOT_EXPORTED)
          } else {
            @Suppress("UnspecifiedRegisterReceiverFlag")
            appCtx.registerReceiver(powerSaveReceiver, filter)
          }
          powerSaveReceiverRegistered = true
        }
      }
    }
    initialPowerSave?.let { setPowerSaveMode(it) }
    initialStatus?.let { status ->
      onThermalStatusChanged(status)
    }
  }

  fun stop() {
    val pmToUnregister: PowerManager?
    val shouldUnregisterReceiver: Boolean
    val jobToCancel: Job?
    synchronized(lock) {
      isStarted = false
      isStopped = true
      cooldownStartMs = null
      recoveryToken++
      jobToCancel = recoveryJob
      recoveryJob = null
      pmToUnregister = registeredPowerManager
      registeredPowerManager = null
      shouldUnregisterReceiver = powerSaveReceiverRegistered
      powerSaveReceiverRegistered = false
    }
    jobToCancel?.cancel()
    if (shouldUnregisterReceiver) {
      runCatching { context?.unregisterReceiver(powerSaveReceiver) }
    }
    if (pmToUnregister != null) {
      runCatching { pmToUnregister.removeThermalStatusListener(thermalListener) }
    }
  }

  fun onThermalStatusChanged(thermalStatus: Int) {
    val sanitizedStatus = thermalStatus.coerceAtLeast(PowerManager.THERMAL_STATUS_NONE)
    var shouldDispatch = false
    var jobToCancel: Job? = null
    var scheduleDelayMs: Long? = null
    var scheduleToken = 0L

    synchronized(lock) {
      if (isStopped) return
      currentThermalStatus = sanitizedStatus
      val transition = evaluateLocked(clockMs())
      shouldDispatch = transition.shouldDispatch
      jobToCancel = transition.cancelledJob
      scheduleDelayMs = transition.scheduleRecoveryDelayMs
      scheduleToken = transition.recoveryToken
    }

    jobToCancel?.cancel()
    scheduleDelayMs?.let { launchRecoveryJob(it, scheduleToken) }
    if (shouldDispatch) dispatchLatestTier()
  }

  fun setGeminiNanoStreaming(streaming: Boolean) {
    var shouldDispatch = false
    var jobToCancel: Job? = null
    var scheduleDelayMs: Long? = null
    var scheduleToken = 0L

    synchronized(lock) {
      if (isStopped) return
      if (isGeminiNanoStreaming == streaming) return
      isGeminiNanoStreaming = streaming
      val transition = evaluateLocked(clockMs())
      shouldDispatch = transition.shouldDispatch
      jobToCancel = transition.cancelledJob
      scheduleDelayMs = transition.scheduleRecoveryDelayMs
      scheduleToken = transition.recoveryToken
    }

    jobToCancel?.cancel()
    scheduleDelayMs?.let { launchRecoveryJob(it, scheduleToken) }
    if (shouldDispatch) dispatchLatestTier()
  }

  fun setEcoLongevityEnabled(enabled: Boolean) {
    var shouldDispatch = false
    var jobToCancel: Job? = null
    var scheduleDelayMs: Long? = null
    var scheduleToken = 0L

    synchronized(lock) {
      if (isStopped) return
      if (ecoLongevityEnabled == enabled) return
      ecoLongevityEnabled = enabled
      val transition = evaluateLocked(clockMs())
      shouldDispatch = transition.shouldDispatch
      jobToCancel = transition.cancelledJob
      scheduleDelayMs = transition.scheduleRecoveryDelayMs
      scheduleToken = transition.recoveryToken
    }

    jobToCancel?.cancel()
    scheduleDelayMs?.let { launchRecoveryJob(it, scheduleToken) }
    if (shouldDispatch) dispatchLatestTier()
  }

  fun setPowerSaveMode(enabled: Boolean) {
    var shouldDispatch = false
    var jobToCancel: Job? = null
    var scheduleDelayMs: Long? = null
    var scheduleToken = 0L

    synchronized(lock) {
      if (isStopped) return
      if (isPowerSaveMode == enabled) return
      isPowerSaveMode = enabled
      val transition = evaluateLocked(clockMs())
      shouldDispatch = transition.shouldDispatch
      jobToCancel = transition.cancelledJob
      scheduleDelayMs = transition.scheduleRecoveryDelayMs
      scheduleToken = transition.recoveryToken
    }

    jobToCancel?.cancel()
    scheduleDelayMs?.let { launchRecoveryJob(it, scheduleToken) }
    if (shouldDispatch) dispatchLatestTier()
  }

  private data class TransitionAction(
    val shouldDispatch: Boolean = false,
    val cancelledJob: Job? = null,
    val scheduleRecoveryDelayMs: Long? = null,
    val recoveryToken: Long = 0L
  )

  private fun evaluateLocked(nowMs: Long): TransitionAction {
    val desired = ThermalPerformanceTier.resolveDesired(
      currentThermalStatus,
      isGeminiNanoStreaming,
      ecoLongevityEnabled,
      isPowerSaveMode
    )
    val prevDesiredRank = lastDesiredRank
    lastDesiredRank = desired.severityRank

    if (desired.severityRank > activeTier.severityRank) {
      // Worsening thermal/load condition: throttle DOWN immediately without delay.
      val prevJob = recoveryJob
      recoveryJob = null
      recoveryToken++
      cooldownStartMs = null
      activeTier = desired
      _currentTier.value = desired
      return TransitionAction(shouldDispatch = true, cancelledJob = prevJob)
    }

    if (desired.severityRank == activeTier.severityRank) {
      // Back at active severity: abort any pending cooldown recovery hold.
      val prevJob = recoveryJob
      recoveryJob = null
      recoveryToken++
      cooldownStartMs = null
      return TransitionAction(cancelledJob = prevJob)
    }

    // Improving thermal/load condition: enforce minimum cooldownHoldMs before stepping back UP.
    if (cooldownHoldMs <= 0L) {
      val prevJob = recoveryJob
      recoveryJob = null
      recoveryToken++
      cooldownStartMs = null
      activeTier = desired
      _currentTier.value = desired
      return TransitionAction(shouldDispatch = true, cancelledJob = prevJob)
    }

    // If demand spiked partially back up while cooling down from a higher tier (e.g. NONE -> MODERATE_30
    // while recovering from SEVERE), restart the full cooldown hold from nowMs.
    var cancelledJob: Job? = null
    if (cooldownStartMs != null && desired.severityRank > prevDesiredRank) {
      cancelledJob = recoveryJob
      recoveryJob = null
      recoveryToken++
      cooldownStartMs = nowMs
    }

    val startMs = cooldownStartMs ?: nowMs.also { cooldownStartMs = it }
    val elapsedMs = (nowMs - startMs).coerceAtLeast(0L)
    if (elapsedMs >= cooldownHoldMs) {
      val prevJob = cancelledJob ?: recoveryJob
      recoveryJob = null
      recoveryToken++
      cooldownStartMs = null
      activeTier = desired
      _currentTier.value = desired
      return TransitionAction(shouldDispatch = true, cancelledJob = prevJob)
    }

    val remainingMs = (cooldownHoldMs - elapsedMs).coerceAtLeast(1L)
    val shouldSchedule = recoveryJob == null || recoveryJob?.isActive != true
    val token = if (shouldSchedule) ++recoveryToken else recoveryToken
    return TransitionAction(
      cancelledJob = cancelledJob,
      scheduleRecoveryDelayMs = if (shouldSchedule) remainingMs else null,
      recoveryToken = token
    )
  }

  private fun launchRecoveryJob(initialDelayMs: Long, token: Long) {
    val job = scope.launch {
      var waitMs = initialDelayMs
      while (waitMs > 0L) {
        delay(waitMs)
        var shouldDispatch = false
        var nextWaitMs = 0L
        synchronized(lock) {
          if (isStopped || recoveryToken != token) {
            return@launch
          }
          val startMs = cooldownStartMs
          if (startMs == null) {
            recoveryJob = null
            return@launch
          }
          val desired = ThermalPerformanceTier.resolveDesired(
            currentThermalStatus,
            isGeminiNanoStreaming,
            ecoLongevityEnabled,
            isPowerSaveMode
          )
          if (desired.severityRank >= activeTier.severityRank) {
            cooldownStartMs = null
            recoveryJob = null
            return@launch
          }
          val elapsedMs = (clockMs() - startMs).coerceAtLeast(0L)
          if (elapsedMs >= cooldownHoldMs) {
            activeTier = desired
            _currentTier.value = desired
            cooldownStartMs = null
            recoveryJob = null
            shouldDispatch = true
          } else {
            nextWaitMs = (cooldownHoldMs - elapsedMs).coerceAtLeast(1L)
          }
        }
        if (shouldDispatch) {
          dispatchLatestTier()
          return@launch
        }
        waitMs = nextWaitMs
      }
    }
    synchronized(lock) {
      if (!isStopped && recoveryToken == token && cooldownStartMs != null) {
        recoveryJob?.cancel()
        recoveryJob = job
      } else {
        job.cancel()
      }
    }
  }

  private fun dispatchLatestTier() {
    synchronized(dispatchLock) {
      while (true) {
        val nextTier = synchronized(lock) {
          if (isStopped || activeTier == lastDispatchedTier) {
            null
          } else {
            lastDispatchedTier = activeTier
            activeTier
          }
        } ?: return
        onTierChanged(nextTier)
      }
    }
  }
}

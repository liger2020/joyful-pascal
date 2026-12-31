package com.joyfulpascal.companion.ui.main

import com.joyfulpascal.companion.ai.DeskWindow3DEngine
import com.joyfulpascal.companion.ai.DeskWindow3DMode
import com.joyfulpascal.companion.ai.DeskWindow3DPreferences
import com.joyfulpascal.companion.ai.DeskWindowInputSource
import com.joyfulpascal.companion.ai.ViewerHeadPose
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.ui.components.VrmViewportController
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

data class DeskWindow3DUiState(
  val preferences: DeskWindow3DPreferences = DeskWindow3DPreferences(),
  val isEffectivelyActive: Boolean = false,
  val effectiveMode: DeskWindow3DMode = DeskWindow3DMode.OFF,
  val yieldReason: String = "Disabled",
  val statusSummary: String = "3D Desk Window OFF (Opt-In • RAM-only)"
)

/**
 * Thread-safe, lifecycle-aware Android coordinator for Feature #21 (F1) Head-Tracked 3D Desk Window
 * & Optional Light-Field Parallax. Hosted inside [SpatialImmersionCoordinatorDelegate].
 *
 * - Default input source is zero-permission neutral-calibrated Phone Tilt.
 * - Optional Front-Camera Head-Track taps GestureMirrorAnalyzer's existing RAM-only centroid
 *   without opening duplicate Camera2 sessions or saving frames.
 * - All mutable state and viewport command ordering are serialized under [stateLock] so concurrent
 *   Camera2 HandlerThread frames can never race with Main-thread opt-out or pause.
 */
class DeskWindow3DDelegate(
  private val scope: CoroutineScope,
  private val ioDispatcher: CoroutineDispatcher,
  private val repository: DataRepository,
  private val viewportController: VrmViewportController,
  private val isAsmrActiveProvider: () -> Boolean = { false },
  private val isArDeskModeProvider: () -> Boolean = { false },
  private val onStatusBanner: (String) -> Unit = {},
  private val clockMs: () -> Long = { System.currentTimeMillis() }
) {
  private val stateLock = Any()
  private val _state = MutableStateFlow(DeskWindow3DUiState())
  val state: StateFlow<DeskWindow3DUiState> = _state.asStateFlow()

  private var persistJob: Job? = null
  private var userMutated: Boolean = false
  private var isPaused: Boolean = false
  private var isSevereThermal: Boolean = false
  private var latestRawTiltX: Float = 0f
  private var latestRawTiltY: Float = 0f
  private var latestRawHead: ViewerHeadPose = ViewerHeadPose()

  init {
    scope.launch {
      val loaded = withContext(ioDispatcher) {
        runCatching { repository.loadDeskWindow3DPreferences() }.getOrElse { DeskWindow3DPreferences() }
      }
      synchronized(stateLock) {
        if (!userMutated) {
          _state.update { it.copy(preferences = loaded.sanitized()) }
          recomputeAndPushLocked(forceViewportSync = true)
        }
      }
    }
  }

  fun setEnabled(enabled: Boolean) {
    mutatePreferences { prefs ->
      val nextMode = if (enabled && prefs.mode == DeskWindow3DMode.OFF) {
        DeskWindow3DMode.OFF_AXIS_2D_WINDOW
      } else {
        prefs.mode
      }
      if (!enabled) {
        resetEphemeralPoseLocked()
      }
      prefs.copy(enabled = enabled, mode = nextMode)
    }
  }

  fun selectMode(mode: DeskWindow3DMode) {
    mutatePreferences { prefs ->
      prefs.copy(enabled = mode != DeskWindow3DMode.OFF && prefs.enabled, mode = mode)
    }
  }

  fun selectInputSource(source: DeskWindowInputSource) {
    val clean = if (source == DeskWindowInputSource.MOUSE_SUBTLE_FALLBACK) {
      DeskWindowInputSource.PHONE_TILT_GYRO
    } else {
      source
    }
    mutatePreferences { it.copy(inputSource = clean) }
  }

  fun setDepthStrength(strength01: Float) {
    mutatePreferences {
      it.copy(depthStrength01 = DeskWindow3DEngine.sanitizeFinite(strength01, 0f, 1f, 0.65f))
    }
  }

  fun setComfortIpdMm(ipdMm: Float) {
    mutatePreferences {
      it.copy(
        comfortIpdMm = DeskWindow3DEngine.sanitizeFinite(
          ipdMm,
          DeskWindow3DEngine.MIN_IPD_M * 1000f,
          DeskWindow3DEngine.MAX_IPD_M * 1000f,
          DeskWindow3DEngine.DEFAULT_IPD_M * 1000f
        )
      )
    }
  }

  fun recenterNeutral() {
    mutatePreferences { prefs ->
      if (prefs.inputSource == DeskWindowInputSource.PHONE_TILT_GYRO) {
        prefs.copy(
          neutralTiltX = DeskWindow3DEngine.sanitizeFinite(latestRawTiltX, -1f, 1f, 0f),
          neutralTiltY = DeskWindow3DEngine.sanitizeFinite(latestRawTiltY, -1f, 1f, 0f)
        )
      } else {
        prefs.copy(
          neutralHeadX = DeskWindow3DEngine.sanitizeFinite(latestRawHead.x, -DeskWindow3DEngine.MAX_HEAD_OFFSET_X_M, DeskWindow3DEngine.MAX_HEAD_OFFSET_X_M, 0f),
          neutralHeadY = DeskWindow3DEngine.sanitizeFinite(latestRawHead.y, -DeskWindow3DEngine.MAX_HEAD_OFFSET_Y_M, DeskWindow3DEngine.MAX_HEAD_OFFSET_Y_M, 0f),
          neutralHeadZ = DeskWindow3DEngine.sanitizeFinite(latestRawHead.z, DeskWindow3DEngine.MIN_EYE_DISTANCE_M, DeskWindow3DEngine.MAX_EYE_DISTANCE_M, DeskWindow3DEngine.DEFAULT_NOMINAL_DISTANCE_M)
        )
      }
    }
    onStatusBanner("3D Desk Window neutral pose recentered.")
  }

  fun onDeviceTilt(tiltX: Float, tiltY: Float) {
    synchronized(stateLock) {
      latestRawTiltX = DeskWindow3DEngine.sanitizeFinite(tiltX, -1f, 1f, 0f)
      latestRawTiltY = DeskWindow3DEngine.sanitizeFinite(tiltY, -1f, 1f, 0f)
      val prefs = _state.value.preferences
      if (!prefs.enabled || prefs.inputSource != DeskWindowInputSource.PHONE_TILT_GYRO) return
      recomputeAndPushLocked(forceViewportSync = false)
    }
  }

  fun onFrontCameraHeadCentroid(headCxNorm: Float, headCyNorm: Float) {
    synchronized(stateLock) {
      latestRawHead = DeskWindow3DEngine.solveFrontCameraCentroidHeadPose(headCxNorm, headCyNorm, clockMs())
      val prefs = _state.value.preferences
      if (!prefs.enabled || prefs.inputSource != DeskWindowInputSource.WEBCAM_HEAD_TRACK) return
      recomputeAndPushLocked(forceViewportSync = false)
    }
  }

  fun onAsmrModeChanged(isAsmr: Boolean) {
    synchronized(stateLock) {
      recomputeAndPushLocked(forceViewportSync = true, explicitAsmr = isAsmr)
    }
  }

  fun onArDeskModeChanged(isArDesk: Boolean) {
    synchronized(stateLock) {
      recomputeAndPushLocked(forceViewportSync = true, explicitArDesk = isArDesk)
    }
  }

  fun onThermalTierChanged(tierWireToken: String) {
    synchronized(stateLock) {
      isSevereThermal = tierWireToken.trim().equals("severe", ignoreCase = true)
      recomputeAndPushLocked(forceViewportSync = true)
    }
  }

  fun onHostPaused() {
    synchronized(stateLock) {
      isPaused = true
      resetEphemeralPoseLocked()
      recomputeAndPushLocked(forceViewportSync = true)
    }
  }

  fun onHostResumed() {
    synchronized(stateLock) {
      isPaused = false
      recomputeAndPushLocked(forceViewportSync = true)
    }
  }

  fun cancelJobs() {
    synchronized(stateLock) {
      persistJob?.cancel()
      persistJob = null
      isPaused = true
      resetEphemeralPoseLocked()
      _state.update {
        it.copy(
          isEffectivelyActive = false,
          effectiveMode = DeskWindow3DMode.OFF,
          yieldReason = "Cancelled"
        )
      }
      viewportController.clearDeskWindow3D()
    }
  }

  private fun mutatePreferences(transform: (DeskWindow3DPreferences) -> DeskWindow3DPreferences) {
    val next = synchronized(stateLock) {
      userMutated = true
      val updated = transform(_state.value.preferences).sanitized()
      _state.update { it.copy(preferences = updated) }
      recomputeAndPushLocked(forceViewportSync = true)
      updated
    }
    persistJob?.cancel()
    persistJob = scope.launch(ioDispatcher) {
      runCatching { repository.saveDeskWindow3DPreferences(next) }
    }
  }

  private fun resetEphemeralPoseLocked() {
    latestRawTiltX = 0f
    latestRawTiltY = 0f
    latestRawHead = ViewerHeadPose(timestampMs = clockMs(), isValid = true)
  }

  private fun recomputeAndPushLocked(
    forceViewportSync: Boolean,
    explicitAsmr: Boolean? = null,
    explicitArDesk: Boolean? = null
  ) {
    val cur = _state.value
    val prefs = cur.preferences
    val effMode = if (prefs.enabled) {
      DeskWindow3DEngine.resolveEffectiveMode(prefs.mode, supportsNativeStereo = false)
    } else {
      DeskWindow3DMode.OFF
    }
    val asmr = explicitAsmr ?: isAsmrActiveProvider()
    val arDesk = explicitArDesk ?: isArDeskModeProvider()

    val yieldReason = when {
      !prefs.enabled || effMode == DeskWindow3DMode.OFF -> "Disabled"
      isPaused -> "Paused"
      isSevereThermal -> "SevereThermal"
      asmr -> "AsmrHeadRest"
      arDesk -> "ArDeskMode"
      else -> ""
    }

    if (yieldReason.isNotEmpty()) {
      val summary = if (!prefs.enabled) {
        "3D Desk Window OFF (Opt-In • RAM-only)"
      } else {
        "Yielded ($yieldReason) • Clean Perspective"
      }
      val wasActive = cur.isEffectivelyActive
      _state.update {
        it.copy(
          isEffectivelyActive = false,
          effectiveMode = DeskWindow3DMode.OFF,
          yieldReason = yieldReason,
          statusSummary = summary
        )
      }
      if (forceViewportSync || wasActive) {
        viewportController.clearDeskWindow3D()
      }
      return
    }

    val rawPose = if (prefs.inputSource == DeskWindowInputSource.PHONE_TILT_GYRO) {
      DeskWindow3DEngine.solvePhoneTiltHeadPose(
        tiltX = latestRawTiltX,
        tiltY = latestRawTiltY,
        neutralTiltX = prefs.neutralTiltX,
        neutralTiltY = prefs.neutralTiltY,
        timestampMs = clockMs()
      )
    } else {
      latestRawHead
    }

    val sanitizedPose = DeskWindow3DEngine.sanitizeHeadPose(
      raw = rawPose,
      neutralX = if (prefs.inputSource == DeskWindowInputSource.WEBCAM_HEAD_TRACK) prefs.neutralHeadX else 0f,
      neutralY = if (prefs.inputSource == DeskWindowInputSource.WEBCAM_HEAD_TRACK) prefs.neutralHeadY else 0f,
      neutralZ = if (prefs.inputSource == DeskWindowInputSource.WEBCAM_HEAD_TRACK) prefs.neutralHeadZ else DeskWindow3DEngine.DEFAULT_NOMINAL_DISTANCE_M,
      depthStrength01 = prefs.depthStrength01,
      lateralScale01 = 1f
    )

    val summary = "${effMode.displayLabel} • ${prefs.inputSource.displayLabel} • RAM-only"
    _state.update {
      it.copy(
        isEffectivelyActive = true,
        effectiveMode = effMode,
        yieldReason = "",
        statusSummary = summary
      )
    }

    val json = DeskWindow3DEngine.buildViewportPayloadJson(
      active = true,
      mode = effMode,
      headPose = sanitizedPose,
      comfortIpdMm = prefs.comfortIpdMm
    )
    viewportController.setDeskWindow3DStateJson(json)
  }
}

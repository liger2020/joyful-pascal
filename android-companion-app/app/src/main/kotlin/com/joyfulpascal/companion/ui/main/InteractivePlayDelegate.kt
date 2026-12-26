package com.joyfulpascal.companion.ui.main

import com.joyfulpascal.companion.camera.GestureMirrorDetection
import com.joyfulpascal.companion.camera.GestureMirrorKind
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.data.MobilePlaySettings
import com.joyfulpascal.companion.sensors.HapticPulseKind
import com.joyfulpascal.companion.sensors.PixelHapticsFeedback
import com.joyfulpascal.companion.sensors.ShakeEvent
import com.joyfulpascal.companion.ui.components.MiyukiBridgeScriptBuilder
import com.joyfulpascal.companion.ui.components.VrmViewportController
import java.util.Locale
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch

/**
 * UI state for Phase 3A Phone-First Mobile & AR Play.
 * Privacy invariant: [frontCameraGestureMirrorEnabled] defaults strictly to `false` and is
 * NEVER persisted to disk or synced across devices.
 */
data class InteractivePlayUiState(
  val activeToy: String = "none",
  val activeProp: String = "none",
  val lastTouchZone: String? = null,
  val motionSensorsEnabled: Boolean = true,
  val hapticsEnabled: Boolean = true,
  val frontCameraGestureMirrorEnabled: Boolean = false,
  val livePracticeMirrorEnabled: Boolean = false,
  val isGestureMirrorActive: Boolean = false,
  val isGestureMirrorPausedByThermal: Boolean = false,
  val lastMirroredGesture: String? = null,
  val isArWalking: Boolean = false,
  val arWalkTargetLabel: String? = null,
  val lastShakeTimestampMs: Long = 0L,
  val performanceTier: String = "nominal"
)

/**
 * Dedicated modular delegate owning Phase 3A phone motion sensors, Pixel haptics,
 * AR Desk tap-to-walk, interactive 3D finger toys & hand props, and strictly opt-in
 * front-camera gesture mirror orchestration (keeping MainScreenViewModel < 1,550 lines).
 */
class InteractivePlayDelegate(
  private val scope: CoroutineScope,
  private val ioDispatcher: CoroutineDispatcher,
  private val repository: DataRepository,
  private val viewportController: VrmViewportController,
  private val haptics: PixelHapticsFeedback,
  private val onApplyCompanionReaction: (emotion: String, gesture: String, durationSec: Float, banner: String?) -> Unit,
  private val onRecordBondInteraction: (kind: String, xpOverride: Int?) -> Unit,
  private val onExitArDeskForGestureMirror: () -> Unit,
  private val onStatusBanner: (String) -> Unit,
  private val isBlockedByHigherPriority: () -> Boolean = { false }
) {
  private val _state = MutableStateFlow(InteractivePlayUiState())
  val state: StateFlow<InteractivePlayUiState> = _state.asStateFlow()

  private var persistSettingsJob: Job? = null
  @Volatile private var hasUserMutatedMobileSettings: Boolean = false

  /**
   * Hydrates persisted sensor & haptics preferences while enforcing default-OFF front camera privacy
   * and never clobbering user toggles made before async disk hydration finishes.
   */
  fun hydrateSettings(saved: MobilePlaySettings) {
    if (hasUserMutatedMobileSettings) return
    _state.update {
      it.copy(
        motionSensorsEnabled = saved.motionSensorsEnabled,
        hapticsEnabled = saved.hapticsEnabled,
        frontCameraGestureMirrorEnabled = false,
        livePracticeMirrorEnabled = false,
        isGestureMirrorActive = false
      )
    }
  }

  fun selectToy(toyKind: String) {
    val clean = MiyukiBridgeScriptBuilder.normalizeToyKind(toyKind)
    if (clean != "none" && isBlockedByHigherPriority()) return
    val clearProp = clean != "none" && _state.value.activeProp != "none"
    if (clearProp) {
      viewportController.handProp("none")
    }
    _state.update { it.copy(activeToy = clean, activeProp = if (clearProp) "none" else it.activeProp) }
    viewportController.setActiveToy(clean)
    haptics.play(HapticPulseKind.TICK, _state.value.hapticsEnabled)
    if (clean != "none") {
      onStatusBanner("Drag anywhere to play with ${formatLabel(clean)}!")
    }
  }

  fun updateToyPointer(ndcX: Float, ndcY: Float) {
    viewportController.updateToyPointer(ndcX, ndcY)
  }

  fun selectHandProp(propKind: String) {
    val clean = MiyukiBridgeScriptBuilder.normalizePropKind(propKind)
    if (clean != "none" && isBlockedByHigherPriority()) return
    val clearToy = clean != "none" && _state.value.activeToy != "none"
    if (clearToy) {
      viewportController.setActiveToy("none")
    }
    _state.update { it.copy(activeProp = clean, activeToy = if (clearToy) "none" else it.activeToy) }
    viewportController.handProp(clean)
    haptics.play(HapticPulseKind.TICK, _state.value.hapticsEnabled)
    if (clean != "none") {
      onRecordBondInteraction("hand_prop_$clean", 4)
      onStatusBanner("Handed Miyuki a ${formatLabel(clean)}!")
    }
  }

  fun triggerTouchZone(zone: String) {
    if (isBlockedByHigherPriority()) return
    val clean = MiyukiBridgeScriptBuilder.normalizeTouchZone(zone)
    _state.update { it.copy(lastTouchZone = clean) }
    viewportController.triggerTouchZone(clean)
    haptics.play(HapticPulseKind.TICK, _state.value.hapticsEnabled)
    onRecordBondInteraction("touch_$clean", null)
  }

  fun resolveTouchReaction(rawZone: String): Triple<String, String, String> {
    val clean = if (rawZone in setOf("headpat", "face_poke", "shoulder_tap", "outfit_tap")) {
      rawZone
    } else {
      MiyukiBridgeScriptBuilder.normalizeTouchZone(rawZone)
    }
    _state.update { it.copy(lastTouchZone = clean) }
    haptics.play(HapticPulseKind.TICK, _state.value.hapticsEnabled)
    return when (clean) {
      "headpat" -> Triple("happy", "Headpat_React", "(User gently patted your head)")
      "face_poke" -> Triple("surprised", "Think", "(User playfully tapped your cheek)")
      "shoulder_tap" -> Triple("happy", "Wave", "(User tapped your shoulder to get your attention)")
      "outfit_tap" -> Triple("relaxed", "Peace", "(User admired your First High School uniform)")
      // Phase 3A multi-zone hits already play dedicated procedural blush / lean-away / 2-bone IK arm reach
      // in interactivePlay.js; pass empty gesture so a full-body clip doesn't clobber the IK reaction.
      "cheekLeft", "cheekRight" -> Triple("surprised", "", "(User playfully tapped your cheek)")
      "noseBoop" -> Triple("surprised", "", "(User booped your nose playfully)")
      "handLeft", "handRight" -> Triple("happy", "", "(User reached out to hold your hand)")
      "hairRibbon" -> Triple("relaxed", "", "(User gently brushed your hair ribbon)")
      else -> Triple("relaxed", "", "(User admired your First High School uniform)")
    }
  }

  fun setMotionSensorsEnabled(enabled: Boolean) {
    hasUserMutatedMobileSettings = true
    val updated = MobilePlaySettings(
      motionSensorsEnabled = enabled,
      hapticsEnabled = _state.value.hapticsEnabled
    )
    _state.update { it.copy(motionSensorsEnabled = enabled) }
    if (!enabled) {
      viewportController.setDeviceTilt(0f, 0f)
    }
    persistMobileSettings(updated)
  }

  fun setHapticsEnabled(enabled: Boolean) {
    hasUserMutatedMobileSettings = true
    val updated = MobilePlaySettings(
      motionSensorsEnabled = _state.value.motionSensorsEnabled,
      hapticsEnabled = enabled
    )
    _state.update { it.copy(hapticsEnabled = enabled) }
    if (enabled) {
      haptics.play(HapticPulseKind.TICK, true)
    }
    persistMobileSettings(updated)
  }

  fun onDeviceTilt(tiltX: Float, tiltY: Float) {
    if (!_state.value.motionSensorsEnabled) return
    viewportController.setDeviceTilt(tiltX, tiltY)
  }

  fun onPhoneShake(event: ShakeEvent) {
    if (!_state.value.motionSensorsEnabled) return
    _state.update { it.copy(lastShakeTimestampMs = event.timestampMs) }
    viewportController.triggerPhoneShake(event.intensity)
    haptics.play(HapticPulseKind.DOUBLE_CLICK, _state.value.hapticsEnabled)
    onRecordBondInteraction("phone_shake", 4)
    onApplyCompanionReaction("surprised", "Idle", 2.0f, "Kyaa~! Gentle shake detected — Miyuki giggles!")
  }

  fun walkToArPoint(worldX: Float, worldZ: Float) {
    if (isBlockedByHigherPriority()) return
    val safeX = MiyukiBridgeScriptBuilder.sanitizeFloat(worldX, -MiyukiBridgeScriptBuilder.AR_WALK_MAX_X, MiyukiBridgeScriptBuilder.AR_WALK_MAX_X, 0f)
    val safeZ = MiyukiBridgeScriptBuilder.sanitizeFloat(worldZ, -MiyukiBridgeScriptBuilder.AR_WALK_MAX_Z, MiyukiBridgeScriptBuilder.AR_WALK_MAX_Z, 0f)
    val clearToy = _state.value.activeToy != "none"
    val clearProp = _state.value.activeProp != "none"
    if (clearToy) {
      viewportController.setActiveToy("none")
    }
    if (clearProp) {
      viewportController.handProp("none")
    }
    viewportController.walkToArPoint(safeX, safeZ)
    haptics.play(HapticPulseKind.TICK, _state.value.hapticsEnabled)
    _state.update {
      it.copy(
        activeToy = if (clearToy) "none" else it.activeToy,
        activeProp = if (clearProp) "none" else it.activeProp,
        isArWalking = true,
        arWalkTargetLabel = String.format(Locale.US, "(%.2fm, %.2fm)", safeX, safeZ)
      )
    }
  }

  fun cancelArWalk() {
    viewportController.cancelArWalk()
    _state.update { it.copy(isArWalking = false, arWalkTargetLabel = null) }
  }

  /**
   * Yields lower-priority interactive states (AR walk, hand props, finger toys, touch markers)
   * whenever a higher-priority mode (GroupDance, Dance, Story, DeskActivity, ASMR) starts.
   */
  fun clearTransientPlayForHigherPriority(
    cancelWalk: Boolean = true,
    clearPropAndToy: Boolean = true
  ) {
    val cur = _state.value
    if (cur.livePracticeMirrorEnabled) {
      viewportController.clearLivePose()
    }
    if (cancelWalk && (cur.isArWalking || cur.arWalkTargetLabel != null)) {
      viewportController.cancelArWalk()
    }
    if (clearPropAndToy) {
      if (cur.activeToy != "none") viewportController.setActiveToy("none")
      if (cur.activeProp != "none") viewportController.handProp("none")
    }
    _state.update {
      it.copy(
        activeToy = if (clearPropAndToy) "none" else it.activeToy,
        activeProp = if (clearPropAndToy) "none" else it.activeProp,
        lastTouchZone = null,
        isArWalking = if (cancelWalk) false else it.isArWalking,
        arWalkTargetLabel = if (cancelWalk) null else it.arWalkTargetLabel,
        livePracticeMirrorEnabled = false,
        isGestureMirrorActive = if (!it.frontCameraGestureMirrorEnabled) false else it.isGestureMirrorActive
      )
    }
  }

  fun onArWalkStateChanged(walkState: String, x: Float, z: Float) {
    when (walkState.lowercase(Locale.US)) {
      "walking" -> _state.update {
        it.copy(
          isArWalking = true,
          arWalkTargetLabel = String.format(Locale.US, "(%.2fm, %.2fm)", x, z)
        )
      }
      "arrived" -> {
        _state.update {
          it.copy(
            isArWalking = false,
            arWalkTargetLabel = String.format(Locale.US, "Arrived (%.2fm, %.2fm)", x, z)
          )
        }
        haptics.play(HapticPulseKind.TICK, _state.value.hapticsEnabled)
        onRecordBondInteraction("ar_walk", 3)
      }
      else -> _state.update { it.copy(isArWalking = false, arWalkTargetLabel = null) }
    }
  }

  /**
   * Explicitly toggles the RAM-only front-camera gesture mirror.
   * Enforces:
   * - Thermal protection: refused when thermal tier is `"severe"`.
   * - Rear-AR mutual exclusion: automatically disables AR Desk Mode before opening front camera.
   */
  fun setFrontCameraGestureMirrorEnabled(enabled: Boolean): Boolean {
    if (!enabled) {
      _state.update {
        it.copy(
          frontCameraGestureMirrorEnabled = false,
          isGestureMirrorActive = false,
          isGestureMirrorPausedByThermal = false
        )
      }
      return false
    }

    if (_state.value.performanceTier == "severe") {
      _state.update {
        it.copy(
          frontCameraGestureMirrorEnabled = false,
          isGestureMirrorActive = false,
          isGestureMirrorPausedByThermal = true
        )
      }
      onStatusBanner("Thermal protection active: Front-camera Gesture Mirror paused to protect Pixel headroom.")
      return false
    }

    // Strict rear-AR / front-camera mutual exclusion
    onExitArDeskForGestureMirror()
    _state.update {
      it.copy(
        frontCameraGestureMirrorEnabled = true,
        isGestureMirrorPausedByThermal = false
      )
    }
    haptics.play(HapticPulseKind.TICK, _state.value.hapticsEnabled)
    return true
  }

  /**
   * Explicitly toggles opt-in RAM-only front-camera Live Practice Mirror mode (U5).
   * Strictly OFF by default, never persisted, mutually exclusive with rear AR Desk camera,
   * auto-paused under severe thermal tier, and cleared immediately on pause/stop.
   */
  fun setLivePracticeMirrorEnabled(enabled: Boolean): Boolean {
    if (!enabled) {
      val wasEnabled = _state.value.livePracticeMirrorEnabled
      _state.update {
        it.copy(
          livePracticeMirrorEnabled = false,
          isGestureMirrorActive = if (!it.frontCameraGestureMirrorEnabled) false else it.isGestureMirrorActive
        )
      }
      if (wasEnabled) {
        viewportController.clearLivePose()
      }
      return false
    }

    if (_state.value.performanceTier == "severe") {
      _state.update {
        it.copy(
          livePracticeMirrorEnabled = false,
          isGestureMirrorPausedByThermal = true
        )
      }
      viewportController.clearLivePose()
      onStatusBanner("Thermal protection active: Live Practice Mirror paused to protect Pixel headroom.")
      return false
    }

    onExitArDeskForGestureMirror()
    _state.update {
      it.copy(
        livePracticeMirrorEnabled = true,
        isGestureMirrorPausedByThermal = false
      )
    }
    haptics.play(HapticPulseKind.TICK, _state.value.hapticsEnabled)
    onStatusBanner("Opt-In Live Practice Mirror active (100% RAM-only, zero frames saved).")
    return true
  }

  fun onLivePracticeMirrorPoseFrame(frameJson: String) {
    val s = _state.value
    if (!s.livePracticeMirrorEnabled || s.performanceTier == "severe") return
    viewportController.setLivePoseFrame(frameJson)
  }

  fun onArDeskModeChanged(isArDesk: Boolean) {
    if (isArDesk) {
      val wasMirrorEnabled = _state.value.frontCameraGestureMirrorEnabled ||
        _state.value.livePracticeMirrorEnabled ||
        _state.value.isGestureMirrorActive
      if (wasMirrorEnabled) {
        val wasLive = _state.value.livePracticeMirrorEnabled
        _state.update {
          it.copy(
            frontCameraGestureMirrorEnabled = false,
            livePracticeMirrorEnabled = false,
            isGestureMirrorActive = false
          )
        }
        if (wasLive) viewportController.clearLivePose()
        onStatusBanner("AR Desk Mode active — Front-camera Mirror turned off.")
      }
    } else if (_state.value.isArWalking || _state.value.arWalkTargetLabel != null) {
      cancelArWalk()
    }
  }

  fun onThermalTierChanged(tierWireToken: String) {
    val clean = MiyukiBridgeScriptBuilder.normalizePerformanceTier(tierWireToken)
    val wasLive = _state.value.livePracticeMirrorEnabled
    val shouldPauseMirror = clean == "severe" &&
      (_state.value.frontCameraGestureMirrorEnabled || wasLive || _state.value.isGestureMirrorActive)

    _state.update {
      it.copy(
        performanceTier = clean,
        frontCameraGestureMirrorEnabled = if (clean == "severe") false else it.frontCameraGestureMirrorEnabled,
        livePracticeMirrorEnabled = if (clean == "severe") false else it.livePracticeMirrorEnabled,
        isGestureMirrorActive = if (clean == "severe") false else it.isGestureMirrorActive,
        isGestureMirrorPausedByThermal = if (clean == "severe") {
          shouldPauseMirror || it.isGestureMirrorPausedByThermal
        } else {
          false
        }
      )
    }
    if (shouldPauseMirror) {
      if (wasLive) viewportController.clearLivePose()
      onStatusBanner("Severe thermal tier: Front-camera Mirror auto-paused (RAM cleared).")
    }
  }

  fun onGestureMirrorActiveChanged(active: Boolean) {
    _state.update {
      it.copy(isGestureMirrorActive = active && (it.frontCameraGestureMirrorEnabled || it.livePracticeMirrorEnabled))
    }
  }

  fun onGestureMirrorError(message: String) {
    val wasLive = _state.value.livePracticeMirrorEnabled
    _state.update {
      it.copy(
        frontCameraGestureMirrorEnabled = false,
        livePracticeMirrorEnabled = false,
        isGestureMirrorActive = false
      )
    }
    if (wasLive) viewportController.clearLivePose()
    onStatusBanner(message)
  }

  fun onGestureMirrorDetected(detection: GestureMirrorDetection) {
    val g = detection.gesture
    _state.update { it.copy(lastMirroredGesture = g.displayName) }
    val pulse = if (g == GestureMirrorKind.PEACE) HapticPulseKind.DOUBLE_CLICK else HapticPulseKind.TICK
    haptics.play(pulse, _state.value.hapticsEnabled)
    onRecordBondInteraction("gesture_mirror_${g.name.lowercase(Locale.US)}", g.bondXp)
    val banner = when (g) {
      GestureMirrorKind.WAVE -> "Miyuki saw you wave and waved back! (+${g.bondXp} Bond XP)"
      GestureMirrorKind.NOD -> "Miyuki nodded warmly with you! (+${g.bondXp} Bond XP)"
      GestureMirrorKind.PEACE -> "Miyuki posed Peace & winked! (+${g.bondXp} Bond XP)"
    }
    onApplyCompanionReaction(g.miyukiEmotion, g.miyukiGesture, 2.8f, banner)
  }

  fun onHostPaused() {
    val wasLive = _state.value.livePracticeMirrorEnabled
    _state.update {
      it.copy(
        frontCameraGestureMirrorEnabled = false,
        livePracticeMirrorEnabled = false,
        isGestureMirrorActive = false,
        isArWalking = false,
        arWalkTargetLabel = null
      )
    }
    if (wasLive) viewportController.clearLivePose()
    viewportController.cancelArWalk()
    viewportController.setDeviceTilt(0f, 0f)
  }

  fun reapplyStateToViewport() {
    val s = _state.value
    if (s.activeToy != "none") viewportController.setActiveToy(s.activeToy)
    if (s.activeProp != "none") viewportController.handProp(s.activeProp)
  }

  fun shutdown() {
    persistSettingsJob?.cancel()
  }

  private fun persistMobileSettings(settings: MobilePlaySettings) {
    persistSettingsJob?.cancel()
    persistSettingsJob = scope.launch(ioDispatcher) {
      repository.saveMobilePlaySettings(settings)
    }
  }

  private fun formatLabel(token: String): String = when (token) {
    "firefly" -> "Firefly"
    "paperPlane" -> "Paper Plane"
    "floatingPen" -> "Floating Pen"
    "teacup" -> "Teacup"
    "snack" -> "Snack"
    "plushie" -> "Shiba Plushie"
    "notebook" -> "Notebook"
    "umbrella" -> "Umbrella"
    else -> token
  }
}

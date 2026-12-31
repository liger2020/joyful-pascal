package com.joyfulpascal.companion.ui.main

import android.content.Context
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.sensors.PixelHapticsFeedback
import com.joyfulpascal.companion.ui.components.VrmViewportController
import com.joyfulpascal.companion.voice.MiyukiSoundscapeEngine
import com.joyfulpascal.companion.voice.VoiceAndLipSyncManager
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope

/**
 * Unified Year-2 Finale spatial immersion, glass-free 3D, and quiet haptics coordinator hosted as a
 * single property on [MainScreenViewModel] (keeps MainScreenViewModel strictly below 1,350 lines):
 *  - Round 1 (#16 C5): [realityLock] Digital Twin Reality Lock (+ Chameleon Light & Room Acoustics)
 *  - Round 2 (#21 F1): [deskWindow3D] Head-Tracked 3D Desk Window & Light-Field Parallax
 *  - Round 3 (#22 F2): [quietPulse] Silent Micro-Gesture & Haptic Pocket Link ("Quiet Pulse")
 */
class SpatialImmersionCoordinatorDelegate(
  appContext: Context,
  scope: CoroutineScope,
  ioDispatcher: CoroutineDispatcher,
  repository: DataRepository,
  viewportController: VrmViewportController,
  soundscapeEngine: MiyukiSoundscapeEngine,
  voiceManager: VoiceAndLipSyncManager?,
  onPushEphemeralLanRealityScalars: (String) -> Unit,
  onExchangeQuietPulseSignal: (String, Boolean, (String) -> Unit) -> Unit = { _, _, _ -> },
  hapticsEnabledProvider: () -> Boolean = { true },
  isAsmrActiveProvider: () -> Boolean = { false },
  isSplatStageActiveProvider: () -> Boolean = { false },
  isArDeskModeProvider: () -> Boolean = { false },
  onStatusBanner: (String) -> Unit = {}
) {
  val realityLock = RealityLockDelegate(
    appContext = appContext,
    scope = scope,
    ioDispatcher = ioDispatcher,
    repository = repository,
    viewportController = viewportController,
    soundscapeEngine = soundscapeEngine,
    voiceManager = voiceManager,
    onPushEphemeralLanRealityScalars = onPushEphemeralLanRealityScalars,
    isAsmrActiveProvider = isAsmrActiveProvider,
    isSplatStageActiveProvider = isSplatStageActiveProvider,
    onStatusBanner = onStatusBanner
  )

  val deskWindow3D = DeskWindow3DDelegate(
    scope = scope,
    ioDispatcher = ioDispatcher,
    repository = repository,
    viewportController = viewportController,
    isAsmrActiveProvider = isAsmrActiveProvider,
    isArDeskModeProvider = isArDeskModeProvider,
    onStatusBanner = onStatusBanner
  )

  val quietPulse = QuietPulseDelegate(
    scope = scope,
    ioDispatcher = ioDispatcher,
    repository = repository,
    haptics = PixelHapticsFeedback(appContext),
    hapticsEnabledProvider = hapticsEnabledProvider,
    isAsmrActiveProvider = isAsmrActiveProvider,
    onExchangeQuietPulseSignal = onExchangeQuietPulseSignal,
    onStatusBanner = onStatusBanner
  )

  fun onArLightEstimateScalars(luxNormalized: Float, r: Float, g: Float, b: Float) {
    realityLock.onArLightEstimateScalars(luxNormalized, r, g, b)
  }

  fun onAsmrModeChanged(isAsmr: Boolean) {
    realityLock.onAsmrModeChanged(isAsmr)
    deskWindow3D.onAsmrModeChanged(isAsmr)
  }

  fun onArDeskModeChanged(isArDesk: Boolean) {
    deskWindow3D.onArDeskModeChanged(isArDesk)
  }

  fun onThermalTierChanged(tierWireToken: String) {
    deskWindow3D.onThermalTierChanged(tierWireToken)
    quietPulse.onThermalTierChanged(tierWireToken)
  }

  fun onVolumeDownKeyPressed(isChatOrVoiceBusy: Boolean): Boolean =
    quietPulse.onVolumeDownKeyPressed(isChatOrVoiceBusy)

  fun onRoomStageChanged() {
    realityLock.onRoomStageChanged()
  }

  fun onHostPaused() {
    realityLock.onHostPaused()
    deskWindow3D.onHostPaused()
    quietPulse.onHostPaused()
  }

  fun onHostResumed() {
    realityLock.onHostResumed()
    deskWindow3D.onHostResumed()
    quietPulse.onHostResumed()
  }

  fun cancelJobs() {
    realityLock.cancelJobs()
    deskWindow3D.cancelJobs()
    quietPulse.cancelJobs()
  }
}

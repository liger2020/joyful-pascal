package com.joyfulpascal.companion.ui.main

import android.content.Context
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.ui.components.VrmViewportController
import com.joyfulpascal.companion.voice.MiyukiSoundscapeEngine
import com.joyfulpascal.companion.voice.VoiceAndLipSyncManager
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope

/**
 * Unified Year-2 Finale spatial immersion, glass-free 3D, and quiet haptics coordinator hosted as a
 * single property on [MainScreenViewModel] (keeps MainScreenViewModel strictly below 1,350 lines):
 *  - Round 1 (#16 C5): [realityLock] Digital Twin Reality Lock (+ Chameleon Light & Room Acoustics)
 *  - Round 2 (#21 F1): deskWindow3D (to be hosted here in Round 2)
 *  - Round 3 (#22 F2): quietPulse (to be hosted here in Round 3)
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
  }

  fun onRoomStageChanged() {
    realityLock.onRoomStageChanged()
  }

  fun onHostPaused() {
    realityLock.onHostPaused()
    deskWindow3D.onHostPaused()
  }

  fun onHostResumed() {
    realityLock.onHostResumed()
    deskWindow3D.onHostResumed()
  }

  fun cancelJobs() {
    realityLock.cancelJobs()
    deskWindow3D.cancelJobs()
  }
}

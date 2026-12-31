package com.joyfulpascal.companion.ui.components

import android.annotation.SuppressLint
import android.content.Context
import android.content.res.Configuration
import android.view.ViewGroup
import android.widget.FrameLayout
import com.unity3d.player.UnityPlayer
import com.unity3d.player.UnityPlayerForActivityOrService
import java.io.File

/**
 * Process-scoped Unity 6 UaaL holder.
 * Unity 6's UnityPlayerForActivityOrService cannot be safely destroyed and recreated inside
 * the same process, so we retain a single instance, detach its frameLayout on Compose dispose,
 * and NEVER call destroy() or quit() during normal lifecycle transitions.
 */
internal object UnityPlayerSingletonHolder {
  private val lock = Any()

  @SuppressLint("StaticFieldLeak")
  private var player: UnityPlayerForActivityOrService? = null
  private var bridgeSignaledReady: Boolean = false
  private var isStarted: Boolean = false
  private var isResumed: Boolean = false

  fun getOrCreate(context: Context): UnityPlayerForActivityOrService {
    synchronized(lock) {
      val existing = player
      if (existing != null) return existing
      val created = UnityPlayerForActivityOrService(context)
      player = created
      return created
    }
  }

  fun currentOrNull(): UnityPlayerForActivityOrService? = synchronized(lock) { player }

  fun markBridgeReady() {
    synchronized(lock) {
      bridgeSignaledReady = true
    }
  }

  fun isBridgeReady(): Boolean = synchronized(lock) { bridgeSignaledReady }

  fun ensureStarted(target: UnityPlayerForActivityOrService? = null) {
    val p = synchronized(lock) {
      val resolved = target ?: player ?: return
      if (isStarted) return
      isStarted = true
      resolved
    }
    runCatching { p.onStart() }
  }

  fun ensureResumed(target: UnityPlayerForActivityOrService? = null) {
    ensureStarted(target)
    val p = synchronized(lock) {
      val resolved = target ?: player ?: return
      if (isResumed) return
      isResumed = true
      resolved
    }
    runCatching { p.onResume() }
  }

  fun ensurePaused() {
    val p = synchronized(lock) {
      val resolved = player ?: return
      if (!isResumed) return
      isResumed = false
      resolved
    }
    runCatching { p.onPause() }
  }

  fun ensureStopped() {
    ensurePaused()
    val p = synchronized(lock) {
      val resolved = player ?: return
      if (!isStarted) return
      isStarted = false
      resolved
    }
    runCatching { p.onStop() }
  }
}

/**
 * Unity 6 ARM64 Vulkan URP viewport backend sending JSON command envelopes to
 * unity-miyuki-mobile's MiyukiMobileBridge.DispatchCommand.
 */
class UnityViewportBackend(
  private val filesDir: File,
  internal val callbacks: MiyukiViewportCallbacks? = null
) : MiyukiViewportBackend {
  override val kind: MiyukiViewportKind = MiyukiViewportKind.UNITY_VULKAN

  private val lock = Any()
  private var bridgeReady: Boolean = UnityPlayerSingletonHolder.isBridgeReady()
  internal val pendingEnvelopes = mutableListOf<String>()

  override val isReady: Boolean
    get() = synchronized(lock) { bridgeReady }

  internal fun onUnityBridgeReady() {
    UnityPlayerSingletonHolder.markBridgeReady()
    val queued = synchronized(lock) {
      bridgeReady = true
      val copy = pendingEnvelopes.toList()
      pendingEnvelopes.clear()
      copy
    }
    queued.forEach { envelope ->
      sendRawEnvelope(envelope)
    }
  }

  private fun enqueueOrSend(envelope: String) {
    val sendNow = synchronized(lock) {
      if (bridgeReady) {
        true
      } else {
        pendingEnvelopes.add(envelope)
        false
      }
    }
    if (sendNow) {
      sendRawEnvelope(envelope)
    }
  }

  private fun sendTransientIfReady(envelope: String) {
    val ready = synchronized(lock) { bridgeReady }
    if (ready) {
      sendRawEnvelope(envelope)
    }
  }

  private fun sendRawEnvelope(envelope: String) {
    runCatching {
      UnityPlayer.UnitySendMessage(
        UnityCommandEnvelopeBuilder.UNITY_BRIDGE_OBJECT,
        UnityCommandEnvelopeBuilder.UNITY_BRIDGE_METHOD,
        envelope
      )
    }
  }

  override fun setExpression(emotion: String) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetExpression(emotion))

  override fun setGesture(gesture: String, durationSec: Float) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetGesture(gesture, durationSec))

  override fun setViseme(vowel: String?, weight: Float) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetViseme(vowel, weight))

  override fun setSpeaking(speaking: Boolean) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetSpeaking(speaking))

  override fun setBodyProportions(bust: Float, waist: Float, hip: Float, thigh: Float) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetBodyProportions(bust, waist, hip, thigh))

  override fun setCameraPreset(preset: String) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetCameraPreset(preset))

  override fun setEnvironmentPreset(preset: String) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetEnvironmentPreset(preset))

  override fun setLookAtTarget(normX: Float, normY: Float, active: Boolean) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetLookAtTarget(normX, normY, active))

  override fun setArPassthrough(enabled: Boolean) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetArPassthrough(enabled))

  override fun setLiveliness(preset: String) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetLiveliness(preset))

  override fun setListening(listening: Boolean, intensity: Float) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetListening(listening, intensity))

  override fun setThinking(thinking: Boolean) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetThinking(thinking))

  override fun setWorkPeriod(period: String) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetWorkPeriod(period))

  override fun setWeatherPreset(preset: String) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetWeatherPreset(preset))

  override fun setActivity(activity: String) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetActivity(activity))

  override fun setRenderStyle(style: String) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetRenderStyle(style))

  override fun setRoomStage(stage: String) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetRoomStage(stage))

  override fun setRoomRealismBlend(blend01: Float) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetRoomRealismBlend(blend01))

  override fun setBodyMorph(name: String, value: Float) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetBodyMorph(name, value))

  override fun resetBodyMorphs() =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildResetBodyMorphs())

  override fun setOutline(enabled: Boolean) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetOutline(enabled))

  override fun setTheme(theme: String) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetTheme(theme))

  override fun loadModelUrl(url: String, displayName: String) {
    val resolved = UnityCommandEnvelopeBuilder.resolveUnityAssetPath(url, filesDir) ?: return
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildLoadModelUrl(resolved, displayName))
  }

  override fun loadVrmaDance(url: String, displayName: String, loop: Boolean) {
    val resolved = UnityCommandEnvelopeBuilder.resolveUnityAssetPath(url, filesDir) ?: return
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildLoadVrmaDance(resolved, displayName, loop))
  }

  override fun stopVrmaDance() =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildStopVrmaDance())

  override fun setVrmaDanceSpeed(speed: Float) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetVrmaDanceSpeed(speed))

  override fun setGroupDanceSquad(squadJson: String) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetGroupDanceSquad(squadJson))

  override fun setGroupFormation(formation: String) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetGroupFormation(formation))

  override fun setGroupSyncPattern(pattern: String, canonBeatLag: Float) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetGroupSyncPattern(pattern, canonBeatLag))

  override fun stopGroupDance() =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildStopGroupDance())

  override fun setDanceMirror(enabled: Boolean) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetDanceMirror(enabled))

  override fun setSoloPracticeDance(active: Boolean) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetSoloPracticeDance(active))

  override fun setPoseFrozen(frozen: Boolean) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetPoseFrozen(frozen))

  override fun captureSnapshot(maxDim: Int, quality: Float) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildCaptureSnapshot(maxDim, quality))

  override fun loadGaussianSplat(url: String) {
    val resolved = UnityCommandEnvelopeBuilder.resolveUnityAssetPath(url, filesDir) ?: return
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildLoadGaussianSplat(resolved))
  }

  override fun clearGaussianSplat() =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildClearGaussianSplat())

  override fun setArLightEstimate(luxNormalized: Float, r: Float, g: Float, b: Float) {
    // Drop transient high-frequency sensor frames before bridge ready so pendingEnvelopes never floods
    sendTransientIfReady(UnityCommandEnvelopeBuilder.buildSetArLightEstimate(luxNormalized, r, g, b))
  }

  override fun setPerformanceTier(tier: String) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetPerformanceTier(tier))

  override fun triggerTouchZone(zone: String) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildTriggerTouchZone(zone))

  override fun setActiveToy(toyKind: String) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetActiveToy(toyKind))

  override fun updateToyPointer(ndcX: Float, ndcY: Float) {
    sendTransientIfReady(UnityCommandEnvelopeBuilder.buildUpdateToyPointer(ndcX, ndcY))
  }

  override fun handProp(propKind: String) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildHandProp(propKind))

  override fun walkToArPoint(worldX: Float, worldZ: Float) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildWalkToArPoint(worldX, worldZ))

  override fun cancelArWalk() =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildCancelArWalk())

  override fun setDeviceTilt(tiltX: Float, tiltY: Float) {
    sendTransientIfReady(UnityCommandEnvelopeBuilder.buildSetDeviceTilt(tiltX, tiltY))
  }

  override fun triggerPhoneShake(intensity: Float) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildTriggerPhoneShake(intensity))

  override fun setDeskWallArtDataUrl(dataUrl: String) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetDeskWallArtDataUrl(dataUrl))

  override fun setDeskKeepsakeVisual(slotId: String) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetDeskKeepsakeVisual(slotId))

  override fun setDeskTeacupStyle(styleId: String) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetDeskTeacupStyle(styleId))

  override fun setSpeechArticulationFrame(frameJson: String) {
    // Check readiness BEFORE sanitizing/building envelope so unready 20-30Hz frames incur zero JSON parse work
    if (!synchronized(lock) { bridgeReady }) return
    sendTransientIfReady(UnityCommandEnvelopeBuilder.buildSetSpeechArticulationFrame(frameJson))
  }

  override fun setFabricStudioProfile(profileJson: String) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetFabricStudioProfile(profileJson))

  override fun setModularAccessory(slot: String, idOrUrl: String) {
    val cleanSlot = MiyukiBridgeScriptBuilder.normalizeWardrobeSlot(slot) ?: return
    val trimmed = idOrUrl.trim()
    val builtIn = MiyukiBridgeScriptBuilder.normalizeBuiltInAccessory(trimmed)
    val resolvedTarget = builtIn
      ?: UnityCommandEnvelopeBuilder.resolveUnityAssetPath(trimmed, filesDir)
      ?: return
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetModularAccessory(cleanSlot, resolvedTarget))
  }

  override fun clearModularAccessory(slot: String) {
    val cleanSlot = MiyukiBridgeScriptBuilder.normalizeWardrobeSlot(slot) ?: return
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildClearModularAccessory(cleanSlot))
  }

  override fun setDeskChairCollidersEnabled(enabled: Boolean) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetDeskChairCollidersEnabled(enabled))

  override fun setHoloChalkBoard(stateJson: String) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetHoloChalkBoard(stateJson))

  override fun clearHoloChalkBoard() =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildClearHoloChalkBoard())

  override fun pointAtHoloChalk(side: String, bulletIndex: Int, durationSec: Float) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildPointAtHoloChalk(side, bulletIndex, durationSec))

  override fun setLivePoseFrame(frameJson: String) {
    // Check readiness BEFORE sanitizing/building envelope so unready 20-30Hz live frames incur zero JSON parse work
    if (!synchronized(lock) { bridgeReady }) return
    sendTransientIfReady(UnityCommandEnvelopeBuilder.buildSetLivePoseFrame(frameJson))
  }

  override fun clearLivePose() =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildClearLivePose())

  override fun applyLookDevProfileJson(profileJson: String) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildApplyLookDevProfile(profileJson))

  override fun resetLookDevProfile() =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildResetLookDevProfile())

  override fun rebakeFaceSdf(forceRebake: Boolean) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildRebakeFaceSdf(forceRebake))

  override fun setLumenMirrorConfigJson(configJson: String) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetLumenMirrorConfig(configJson))

  override fun setMoodWeatherStateJson(stateJson: String) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetMoodWeatherState(stateJson))

  override fun setSleepSanctuaryStateJson(stateJson: String) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetSleepSanctuaryState(stateJson))

  override fun setRealityLockStateJson(stateJson: String) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetRealityLockState(stateJson))

  override fun setDeskWindow3DStateJson(stateJson: String) {
    if (!synchronized(lock) { bridgeReady }) return
    sendTransientIfReady(UnityCommandEnvelopeBuilder.buildSetDeskWindow3DState(stateJson))
  }

  override fun clearDeskWindow3D() =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildClearDeskWindow3D())

  override fun setArDepthSurfaceJson(surfaceJson: String) {
    if (!synchronized(lock) { bridgeReady }) return
    sendTransientIfReady(UnityCommandEnvelopeBuilder.buildSetArDepthSurface(surfaceJson))
  }

  override fun clearArDepthSurface() =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildClearArDepthSurface())

  override fun evaluateCinemaCameraJson(cameraJson: String) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildEvaluateCinemaCamera(cameraJson))

  override fun clearCinemaCamera() =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildClearCinemaCamera())

  override fun setCinemaExposureBias(ev: Float) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildSetCinemaExposureBias(ev))

  override fun captureCinemaFrame(maxDim: Int, quality: Float) =
    enqueueOrSend(UnityCommandEnvelopeBuilder.buildCaptureCinemaFrame(maxDim, quality))

  internal fun onHostStart() {
    UnityPlayerSingletonHolder.ensureStarted()
  }

  internal fun onHostStop() {
    UnityPlayerSingletonHolder.ensureStopped()
  }

  override fun onHostPause() {
    UnityPlayerSingletonHolder.ensurePaused()
  }

  override fun onHostResume() {
    UnityPlayerSingletonHolder.ensureResumed()
  }

  override fun onHostWindowFocusChanged(hasFocus: Boolean) {
    runCatching { UnityPlayerSingletonHolder.currentOrNull()?.windowFocusChanged(hasFocus) }
  }

  override fun onHostConfigurationChanged(newConfig: Configuration) {
    runCatching { UnityPlayerSingletonHolder.currentOrNull()?.configurationChanged(newConfig) }
  }

  override fun onHostLowMemory() {
    runCatching {
      UnityPlayerSingletonHolder.currentOrNull()
        ?.onTrimMemory(UnityPlayerForActivityOrService.MemoryUsage.Critical)
    }
  }

  internal fun attachPlayerToContainer(container: FrameLayout, context: Context) {
    val player = UnityPlayerSingletonHolder.getOrCreate(context)
    val frame = player.frameLayout ?: return
    (frame.parent as? ViewGroup)?.removeView(frame)
    container.removeAllViews()
    container.addView(
      frame,
      FrameLayout.LayoutParams(
        ViewGroup.LayoutParams.MATCH_PARENT,
        ViewGroup.LayoutParams.MATCH_PARENT
      )
    )
    UnityPlayerSingletonHolder.ensureResumed(player)
    runCatching { player.windowFocusChanged(true) }
    if (UnityPlayerSingletonHolder.isBridgeReady()) {
      onUnityBridgeReady()
    }
  }

  internal fun detachPlayerFromContainer(container: FrameLayout) {
    val player = UnityPlayerSingletonHolder.currentOrNull()
    val frame = player?.frameLayout
    if (frame != null && frame.parent === container) {
      container.removeView(frame)
    }
    // Never call player.destroy() or player.quit() — Unity 6 UaaL cannot re-init in the same process.
    UnityPlayerSingletonHolder.ensureStopped()
  }
}

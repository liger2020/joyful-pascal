package com.joyfulpascal.companion.ui.components

import android.webkit.WebView
import com.joyfulpascal.companion.data.BodyProportions
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json

@Serializable
data class SnapshotCapturedPayload(
  val dataUrl: String = "",
  val width: Int = 0,
  val height: Int = 0,
  val stage: String = "Cozy Study Desk",
  val emotion: String = "neutral",
  val gesture: String = "Idle",
  val poseFrozen: Boolean = false
)

@Serializable
private data class VrmaDanceStatePayload(
  val playing: Boolean = false,
  val name: String = ""
)

@Serializable
private data class ArWalkStatePayload(
  val state: String = "",
  val x: Float = 0f,
  val z: Float = 0f
)

/**
 * Unified 3D viewport controller delegating all scene commands through a single active
 * [MiyukiViewportBackend] (defaulting to [ThreeJsWebViewBackend], swappable to the opt-in
 * Unity Vulkan backend without changing any caller).
 */
class VrmViewportController @JvmOverloads constructor(
  internal val defaultWebViewBackend: ThreeJsWebViewBackend = ThreeJsWebViewBackend()
) {
  private val lock = Any()
  private val bridgeJson = Json { ignoreUnknownKeys = true }
  private var activeBackend: MiyukiViewportBackend = defaultWebViewBackend
  private var lastPerformanceTier: String? = null

  @Volatile var onVrmaDanceStateChangedListener: ((playing: Boolean, name: String) -> Unit)? = null
  @Volatile var onVrmaDanceErrorListener: ((errorMsg: String) -> Unit)? = null
  @Volatile var onGroupDanceClearedListener: (() -> Unit)? = null
  @Volatile var onSnapshotCapturedListener: ((SnapshotCapturedPayload) -> Unit)? = null
  @Volatile var onViewportPausedListener: (() -> Unit)? = null
  @Volatile var onArWalkStateChangedListener: ((state: String, x: Float, z: Float) -> Unit)? = null
  @Volatile var onDeskMemorySlotTappedListener: ((slotKind: String) -> Unit)? = null

  fun notifyDeskMemorySlotTapped(slotKind: String) {
    val clean = MiyukiBridgeScriptBuilder.normalizeDeskMemorySlotKind(slotKind) ?: return
    onDeskMemorySlotTappedListener?.invoke(clean)
  }

  fun notifyGroupDanceCleared() {
    onGroupDanceClearedListener?.invoke()
  }

  fun notifyViewportPaused() {
    onViewportPausedListener?.invoke()
  }

  fun notifyArWalkStateChanged(payloadJson: String) {
    if (payloadJson.length > MiyukiBridgeScriptBuilder.MAX_BRIDGE_CALLBACK_CHARS) return
    val payload = runCatching { bridgeJson.decodeFromString<ArWalkStatePayload>(payloadJson) }.getOrNull() ?: return
    val state = payload.state.trim().take(32)
    val x = MiyukiBridgeScriptBuilder.sanitizeFloat(payload.x, -MiyukiBridgeScriptBuilder.AR_WALK_MAX_X, MiyukiBridgeScriptBuilder.AR_WALK_MAX_X, 0f)
    val z = MiyukiBridgeScriptBuilder.sanitizeFloat(payload.z, -MiyukiBridgeScriptBuilder.AR_WALK_MAX_Z, MiyukiBridgeScriptBuilder.AR_WALK_MAX_Z, 0f)
    onArWalkStateChangedListener?.invoke(state, x, z)
  }

  fun notifySnapshotCaptured(payloadJson: String) {
    if (payloadJson.length > MiyukiBridgeScriptBuilder.MAX_BRIDGE_SNAPSHOT_CHARS) {
      onSnapshotCapturedListener?.invoke(SnapshotCapturedPayload())
      return
    }
    val payload = if (payloadJson.isBlank()) {
      SnapshotCapturedPayload()
    } else {
      runCatching { bridgeJson.decodeFromString<SnapshotCapturedPayload>(payloadJson) }
        .getOrDefault(SnapshotCapturedPayload())
    }
    onSnapshotCapturedListener?.invoke(payload)
  }

  fun notifyVrmaDanceStateChanged(payloadJson: String) {
    if (payloadJson.length > MiyukiBridgeScriptBuilder.MAX_BRIDGE_CALLBACK_CHARS) return
    val payload = if (payloadJson.isBlank()) {
      null
    } else {
      runCatching { bridgeJson.decodeFromString<VrmaDanceStatePayload>(payloadJson) }.getOrNull()
    }
    val playing = payload?.playing ?: false
    val name = payload?.name.orEmpty().take(256)
    onVrmaDanceStateChangedListener?.invoke(playing, name)
  }

  fun notifyVrmaDanceError(errorMsg: String) {
    val clean = errorMsg.take(MiyukiBridgeScriptBuilder.MAX_BRIDGE_CALLBACK_CHARS)
      .trim()
      .ifEmpty { "Unknown .vrma playback error" }
    onVrmaDanceErrorListener?.invoke(clean)
  }

  internal var webView: WebView?
    get() = defaultWebViewBackend.webView
    set(value) {
      defaultWebViewBackend.webView = value
    }

  internal val pendingScripts: MutableList<String>
    get() = defaultWebViewBackend.pendingScripts

  fun attachWebView(view: WebView) = defaultWebViewBackend.attachWebView(view)

  fun detachWebView() = defaultWebViewBackend.detachWebView()

  fun clearPendingScripts() = defaultWebViewBackend.clearPendingScripts()

  internal fun onPageReady() = defaultWebViewBackend.onPageReady()

  val activeBackendKind: MiyukiViewportKind
    get() = synchronized(lock) { activeBackend.kind }

  fun setBackend(backend: MiyukiViewportBackend?) {
    val resolved = backend ?: defaultWebViewBackend
    val tierToReplay = synchronized(lock) {
      val changed = activeBackend !== resolved
      activeBackend = resolved
      if (changed) lastPerformanceTier else null
    }
    if (tierToReplay != null) {
      resolved.setPerformanceTier(tierToReplay)
    }
  }

  fun attachBackend(backend: MiyukiViewportBackend) = setBackend(backend)

  fun detachBackend(backend: MiyukiViewportBackend? = null) {
    val tierToReplay = synchronized(lock) {
      if (backend != null && activeBackend !== backend) return@synchronized null
      val changed = activeBackend !== defaultWebViewBackend
      activeBackend = defaultWebViewBackend
      if (changed) lastPerformanceTier else null
    }
    if (tierToReplay != null) {
      defaultWebViewBackend.setPerformanceTier(tierToReplay)
    }
  }

  private fun currentBackend(): MiyukiViewportBackend = synchronized(lock) { activeBackend }

  fun setExpression(emotion: String) = currentBackend().setExpression(emotion)

  fun setGesture(gesture: String, durationSec: Float = 0f) = currentBackend().setGesture(gesture, durationSec)

  fun setViseme(vowel: String?, weight: Float = 0.85f) = currentBackend().setViseme(vowel, weight)

  fun setSpeaking(speaking: Boolean) = currentBackend().setSpeaking(speaking)

  fun setBodyProportions(bust: Float, waist: Float, hip: Float, thigh: Float) =
    currentBackend().setBodyProportions(bust, waist, hip, thigh)

  fun applyBodyProportions(props: BodyProportions) =
    setBodyProportions(props.bustSize, props.waistSlim, props.hipWidth, props.thighFull)

  fun setCameraPreset(preset: String) = currentBackend().setCameraPreset(preset)

  fun setEnvironmentPreset(preset: String) = currentBackend().setEnvironmentPreset(preset)

  fun setLookAtTarget(normX: Float, normY: Float, active: Boolean) =
    currentBackend().setLookAtTarget(normX, normY, active)

  fun setArPassthrough(enabled: Boolean) = currentBackend().setArPassthrough(enabled)

  fun setLiveliness(preset: String) = currentBackend().setLiveliness(preset)

  fun setListening(listening: Boolean, intensity: Float = 0.5f) =
    currentBackend().setListening(listening, intensity)

  fun setThinking(thinking: Boolean) = currentBackend().setThinking(thinking)

  fun setWorkPeriod(period: String) = currentBackend().setWorkPeriod(period)

  fun setWeatherPreset(preset: String) = currentBackend().setWeatherPreset(preset)

  fun setActivity(activity: String) = currentBackend().setActivity(activity)

  fun setRenderStyle(style: String) = currentBackend().setRenderStyle(style)

  fun setRoomStage(stage: String) = currentBackend().setRoomStage(stage)

  fun setRoomRealismBlend(blend01: Float) = currentBackend().setRoomRealismBlend(blend01)

  fun setBodyMorph(name: String, value: Float) = currentBackend().setBodyMorph(name, value)

  fun resetBodyMorphs() = currentBackend().resetBodyMorphs()

  fun setOutline(enabled: Boolean) = currentBackend().setOutline(enabled)

  fun setTheme(theme: String) = currentBackend().setTheme(theme)

  fun loadModelUrl(url: String, displayName: String) {
    if (!MiyukiBridgeScriptBuilder.isValidModelUrl(url)) return
    currentBackend().loadModelUrl(url, displayName)
  }

  fun loadVrmaDance(url: String, displayName: String, loop: Boolean = true) {
    if (!MiyukiBridgeScriptBuilder.isValidCustomDanceUrl(url)) return
    currentBackend().loadVrmaDance(url, displayName, loop)
  }

  fun stopVrmaDance() = currentBackend().stopVrmaDance()

  fun setVrmaDanceSpeed(speed: Float) = currentBackend().setVrmaDanceSpeed(speed)

  fun setGroupDanceSquad(squadJson: String) = currentBackend().setGroupDanceSquad(squadJson)

  fun setGroupFormation(formation: String) = currentBackend().setGroupFormation(formation)

  fun setGroupSyncPattern(pattern: String, canonBeatLag: Float = 0.5f) =
    currentBackend().setGroupSyncPattern(pattern, canonBeatLag)

  fun stopGroupDance() = currentBackend().stopGroupDance()

  fun setDanceMirror(enabled: Boolean) = currentBackend().setDanceMirror(enabled)

  fun setSoloPracticeDance(active: Boolean) = currentBackend().setSoloPracticeDance(active)

  fun setPoseFrozen(frozen: Boolean) = currentBackend().setPoseFrozen(frozen)

  fun captureSnapshot(maxDim: Int = 720, quality: Float = 0.86f) =
    currentBackend().captureSnapshot(maxDim, quality)

  fun loadGaussianSplat(url: String) {
    if (!MiyukiBridgeScriptBuilder.isValidCustomSplatUrl(url)) return
    currentBackend().loadGaussianSplat(url)
  }

  fun clearGaussianSplat() = currentBackend().clearGaussianSplat()

  fun setArLightEstimate(luxNormalized: Float, r: Float, g: Float, b: Float) =
    currentBackend().setArLightEstimate(luxNormalized, r, g, b)

  fun setPerformanceTier(tier: String) {
    val normalized = MiyukiBridgeScriptBuilder.normalizePerformanceTier(tier)
    synchronized(lock) {
      lastPerformanceTier = normalized
    }
    currentBackend().setPerformanceTier(normalized)
  }

  fun triggerTouchZone(zone: String) = currentBackend().triggerTouchZone(zone)

  fun setActiveToy(toyKind: String) = currentBackend().setActiveToy(toyKind)

  fun updateToyPointer(ndcX: Float, ndcY: Float) = currentBackend().updateToyPointer(ndcX, ndcY)

  fun handProp(propKind: String) = currentBackend().handProp(propKind)

  fun walkToArPoint(worldX: Float, worldZ: Float) = currentBackend().walkToArPoint(worldX, worldZ)

  fun cancelArWalk() = currentBackend().cancelArWalk()

  fun setDeviceTilt(tiltX: Float, tiltY: Float) = currentBackend().setDeviceTilt(tiltX, tiltY)

  fun triggerPhoneShake(intensity: Float = 0.7f) = currentBackend().triggerPhoneShake(intensity)

  fun setDeskWallArtDataUrl(dataUrl: String) {
    val clean = dataUrl.trim()
    if (!MiyukiBridgeScriptBuilder.isValidWallArtDataUrl(clean)) return
    currentBackend().setDeskWallArtDataUrl(clean)
  }

  fun setDeskKeepsakeVisual(slotId: String) {
    val clean = MiyukiBridgeScriptBuilder.normalizeKeepsakeSlot(slotId)
    currentBackend().setDeskKeepsakeVisual(clean)
  }

  fun setDeskTeacupStyle(styleId: String) {
    val clean = MiyukiBridgeScriptBuilder.normalizeTeacupStyle(styleId)
    currentBackend().setDeskTeacupStyle(clean)
  }

  fun setSpeechArticulationFrame(frameJson: String) = currentBackend().setSpeechArticulationFrame(frameJson)

  fun setFabricStudioProfile(profileJson: String) {
    val safeJson = MiyukiBridgeScriptBuilder.sanitizeFabricStudioProfileJson(profileJson)
    currentBackend().setFabricStudioProfile(safeJson)
  }

  fun setModularAccessory(slot: String, idOrUrl: String) {
    val cleanSlot = MiyukiBridgeScriptBuilder.normalizeWardrobeSlot(slot) ?: return
    val trimmed = idOrUrl.trim()
    val builtIn = MiyukiBridgeScriptBuilder.normalizeBuiltInAccessory(trimmed)
    val safeTarget = when {
      builtIn != null -> {
        if (!MiyukiBridgeScriptBuilder.isBuiltInAllowedForSlot(cleanSlot, builtIn)) return
        builtIn
      }
      MiyukiBridgeScriptBuilder.isValidCustomAccessoryUrl(trimmed) -> trimmed
      else -> return
    }
    currentBackend().setModularAccessory(cleanSlot, safeTarget)
  }

  fun clearModularAccessory(slot: String) {
    val cleanSlot = MiyukiBridgeScriptBuilder.normalizeWardrobeSlot(slot) ?: return
    currentBackend().clearModularAccessory(cleanSlot)
  }

  fun setDeskChairCollidersEnabled(enabled: Boolean) =
    currentBackend().setDeskChairCollidersEnabled(enabled)

  fun setHoloChalkBoard(stateJson: String) {
    val safeJson = MiyukiBridgeScriptBuilder.sanitizeHoloChalkBoardJson(stateJson)
    currentBackend().setHoloChalkBoard(safeJson)
  }

  fun clearHoloChalkBoard() = currentBackend().clearHoloChalkBoard()

  fun pointAtHoloChalk(side: String, bulletIndex: Int = 0, durationSec: Float = 2.8f) {
    val cleanSide = MiyukiBridgeScriptBuilder.normalizeHoloChalkSide(side)
    val safeIdx = bulletIndex.coerceIn(0, 2)
    val safeDur = MiyukiBridgeScriptBuilder.sanitizeFloat(durationSec, 0.4f, 8.0f, 2.8f)
    currentBackend().pointAtHoloChalk(cleanSide, safeIdx, safeDur)
  }

  fun setLivePoseFrame(frameJson: String) = currentBackend().setLivePoseFrame(frameJson)

  fun clearLivePose() = currentBackend().clearLivePose()

  fun applyLookDevProfileJson(profileJson: String) = currentBackend().applyLookDevProfileJson(profileJson)

  fun resetLookDevProfile() = currentBackend().resetLookDevProfile()

  fun rebakeFaceSdf(forceRebake: Boolean = true) = currentBackend().rebakeFaceSdf(forceRebake)

  fun setLumenMirrorConfigJson(configJson: String) = currentBackend().setLumenMirrorConfigJson(configJson)

  fun setMoodWeatherStateJson(stateJson: String) = currentBackend().setMoodWeatherStateJson(stateJson)

  fun setSleepSanctuaryStateJson(stateJson: String) = currentBackend().setSleepSanctuaryStateJson(stateJson)

  fun setRealityLockStateJson(stateJson: String) = currentBackend().setRealityLockStateJson(stateJson)

  fun setDeskWindow3DStateJson(stateJson: String) = currentBackend().setDeskWindow3DStateJson(stateJson)

  fun clearDeskWindow3D() = currentBackend().clearDeskWindow3D()

  fun setArDepthSurfaceJson(surfaceJson: String) = currentBackend().setArDepthSurfaceJson(surfaceJson)

  fun clearArDepthSurface() = currentBackend().clearArDepthSurface()

  fun evaluateCinemaCameraJson(cameraJson: String) = currentBackend().evaluateCinemaCameraJson(cameraJson)

  fun clearCinemaCamera() = currentBackend().clearCinemaCamera()

  fun setCinemaExposureBias(ev: Float) = currentBackend().setCinemaExposureBias(ev)

  fun captureCinemaFrame(maxDim: Int = 1280, quality: Float = 0.92f) =
    currentBackend().captureCinemaFrame(maxDim, quality)
}

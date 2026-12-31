package com.joyfulpascal.companion.ui.components

import android.content.res.Configuration
import com.joyfulpascal.companion.data.ModelStats
import java.io.File
import java.lang.ref.WeakReference
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject

enum class MiyukiViewportKind {
  THREE_JS_WEBVIEW,
  UNITY_VULKAN
}

data class MiyukiViewportCallbacks(
  val onModelLoaded: (ModelStats) -> Unit,
  val onModelError: (String) -> Unit,
  val onAvatarTouched: (String) -> Unit,
  val onVrmaDanceStateChanged: (String) -> Unit = {},
  val onVrmaDanceError: (String) -> Unit = {},
  val onSnapshotCaptured: (String) -> Unit = {},
  val onDeskMemorySlotTapped: (String) -> Unit = {}
)

/**
 * Backend-agnostic 3D viewport contract supporting both the default offline Three.js WebGL2
 * WebView renderer and the opt-in Unity 6 ARM64 Vulkan URP Unity-as-a-Library backend.
 */
interface MiyukiViewportBackend {
  val kind: MiyukiViewportKind
  val isReady: Boolean

  fun setExpression(emotion: String)
  fun setGesture(gesture: String, durationSec: Float = 0f)
  fun setViseme(vowel: String?, weight: Float = 0.85f)
  fun setSpeaking(speaking: Boolean)
  fun setBodyProportions(bust: Float, waist: Float, hip: Float, thigh: Float)
  fun setCameraPreset(preset: String)
  fun setEnvironmentPreset(preset: String)
  fun setLookAtTarget(normX: Float, normY: Float, active: Boolean)
  fun setArPassthrough(enabled: Boolean)
  fun setLiveliness(preset: String)
  fun setListening(listening: Boolean, intensity: Float = 0.5f)
  fun setThinking(thinking: Boolean)
  fun setWorkPeriod(period: String)
  fun setWeatherPreset(preset: String)
  fun setActivity(activity: String)
  fun setRenderStyle(style: String)
  fun setRoomStage(stage: String)
  fun setRoomRealismBlend(blend01: Float)
  fun setBodyMorph(name: String, value: Float)
  fun resetBodyMorphs()
  fun setOutline(enabled: Boolean)
  fun setTheme(theme: String)
  fun loadModelUrl(url: String, displayName: String)
  fun loadVrmaDance(url: String, displayName: String, loop: Boolean = true)
  fun stopVrmaDance()
  fun setVrmaDanceSpeed(speed: Float)
  fun setGroupDanceSquad(squadJson: String)
  fun setGroupFormation(formation: String)
  fun setGroupSyncPattern(pattern: String, canonBeatLag: Float = 0.5f)
  fun stopGroupDance()
  fun setDanceMirror(enabled: Boolean)
  fun setSoloPracticeDance(active: Boolean)
  fun setPoseFrozen(frozen: Boolean)
  fun captureSnapshot(maxDim: Int = 720, quality: Float = 0.86f)
  fun loadGaussianSplat(url: String)
  fun clearGaussianSplat()
  fun setArLightEstimate(luxNormalized: Float, r: Float, g: Float, b: Float)
  fun setPerformanceTier(tier: String)

  // Phase 3A Phone-First Mobile & AR Play extensions (safe default no-ops for legacy test doubles)
  fun triggerTouchZone(zone: String) {}
  fun setActiveToy(toyKind: String) {}
  fun updateToyPointer(ndcX: Float, ndcY: Float) {}
  fun handProp(propKind: String) {}
  fun walkToArPoint(worldX: Float, worldZ: Float) {}
  fun cancelArWalk() {}
  fun setDeviceTilt(tiltX: Float, tiltY: Float) {}
  fun triggerPhoneShake(intensity: Float = 0.7f) {}

  // Living Photo-Wall & Keepsake Memory Triggers (C4)
  fun setDeskWallArtDataUrl(dataUrl: String) {}
  fun setDeskKeepsakeVisual(slotId: String) {}
  fun setDeskTeacupStyle(styleId: String) {}

  // Audio-Driven ARKit-52 Lip-Sync & Micro-Expression Co-Articulation (U8)
  fun setSpeechArticulationFrame(frameJson: String) {}

  // Layered Modular glTF Wardrobe 2.0, Live Fabric Studio & SpringBone Colliders (U1)
  fun setFabricStudioProfile(profileJson: String) {}
  fun setModularAccessory(slot: String, idOrUrl: String) {}
  fun clearModularAccessory(slot: String) {}
  fun setDeskChairCollidersEnabled(enabled: Boolean) {}

  // Socratic Chalkboard Debate Team (C1)
  fun setHoloChalkBoard(stateJson: String) {}
  fun clearHoloChalkBoard() {}
  fun pointAtHoloChalk(side: String, bulletIndex: Int = 0, durationSec: Float = 2.8f) {}

  // Live 30-Finger & ARKit-52 Webcam / Practice Mocap Mirror 2.0 (U5)
  fun setLivePoseFrame(frameJson: String) {}
  fun clearLivePose() {}

  // Live Dual-Style Shader Lab & Runtime Face SDF Baker (U4)
  fun applyLookDevProfileJson(profileJson: String) {}
  fun resetLookDevProfile() {}
  fun rebakeFaceSdf(forceRebake: Boolean = true) {}

  // Hybrid SH3 Probe-Grid & Cel/PBR Relighting "Lumen Mirror Light" (F6)
  fun setLumenMirrorConfigJson(configJson: String) {}
  fun setMoodWeatherStateJson(stateJson: String) {}
  // Feature #17 (C6): Bio-Synchronized ASMR Sleep Sanctuary breathing & warm dim entrainment
  fun setSleepSanctuaryStateJson(stateJson: String) {}
  // Feature #16 (C5): Digital Twin Reality Lock (+ Wave 3.1 Chameleon Light)
  fun setRealityLockStateJson(stateJson: String) {}
  // Feature #21 (F1): Head-Tracked 3D Desk Window & Optional Light-Field Parallax
  fun setDeskWindow3DStateJson(stateJson: String) {}
  fun clearDeskWindow3D() {}
  // U7: CPU Motion Matching & ARCore Depth Contact IK
  fun setArDepthSurfaceJson(surfaceJson: String) {}
  fun clearArDepthSurface() {}
  // U16: Non-Linear Cinema MV Timeline 2.0 & Photo Studio 2.0 HDR Burst
  fun evaluateCinemaCameraJson(cameraJson: String) {}
  fun clearCinemaCamera() {}
  fun setCinemaExposureBias(ev: Float) {}
  fun captureCinemaFrame(maxDim: Int = 1280, quality: Float = 0.92f) {}

  fun onHostPause() {}
  fun onHostResume() {}
  fun onHostWindowFocusChanged(hasFocus: Boolean) {}
  fun onHostConfigurationChanged(newConfig: Configuration) {}
  fun onHostLowMemory() {}
}

/**
 * Lightweight lifecycle bus allowing MainActivity to forward Activity callbacks
 * (window focus, configuration, low memory) to whichever MiyukiViewportBackend is mounted
 * without importing UnityPlayer in MainActivity.kt.
 */
object MiyukiViewportLifecycleBus {
  private val lock = Any()
  private var activeRef: WeakReference<MiyukiViewportBackend>? = null

  fun register(backend: MiyukiViewportBackend) {
    synchronized(lock) {
      activeRef = WeakReference(backend)
    }
  }

  fun unregister(backend: MiyukiViewportBackend) {
    synchronized(lock) {
      if (activeRef?.get() === backend) {
        activeRef = null
      }
    }
  }

  fun dispatchWindowFocusChanged(hasFocus: Boolean) {
    val backend = synchronized(lock) { activeRef?.get() }
    backend?.onHostWindowFocusChanged(hasFocus)
  }

  fun dispatchConfigurationChanged(newConfig: Configuration) {
    val backend = synchronized(lock) { activeRef?.get() }
    backend?.onHostConfigurationChanged(newConfig)
  }

  fun dispatchLowMemory() {
    val backend = synchronized(lock) { activeRef?.get() }
    backend?.onHostLowMemory()
  }
}

/**
 * Deterministic JSON envelope builder targeting unity-miyuki-mobile's
 * MiyukiMobileBridge.DispatchCommand(string jsonEnvelope), reusing 100% of
 * MiyukiBridgeScriptBuilder allowlists, clamping, and quoting rules.
 */
object UnityCommandEnvelopeBuilder {
  const val UNITY_BRIDGE_OBJECT = "MiyukiMobileBridge"
  const val UNITY_BRIDGE_METHOD = "DispatchCommand"

  private val payloadJson = Json { ignoreUnknownKeys = true }

  private fun normalizeEnumToken(raw: String): String {
    return raw.trim().replace(" ", "").replace("-", "").replace("_", "").lowercase()
  }

  fun buildEnvelope(
    cmd: String,
    strArg: String = "",
    strArg2: String = "",
    f0: Float = 0f,
    f1: Float = 0f,
    f2: Float = 0f,
    f3: Float = 0f,
    b0: Boolean = false,
    i0: Int = 0
  ): String {
    val qCmd = MiyukiBridgeScriptBuilder.quote(cmd)
    val qArg1 = MiyukiBridgeScriptBuilder.quote(strArg)
    val qArg2 = MiyukiBridgeScriptBuilder.quote(strArg2)
    val sf0 = if (f0.isFinite()) f0 else 0f
    val sf1 = if (f1.isFinite()) f1 else 0f
    val sf2 = if (f2.isFinite()) f2 else 0f
    val sf3 = if (f3.isFinite()) f3 else 0f
    return "{\"cmd\":$qCmd,\"strArg\":$qArg1,\"strArg2\":$qArg2,\"f0\":$sf0,\"f1\":$sf1,\"f2\":$sf2,\"f3\":$sf3,\"b0\":$b0,\"i0\":$i0}"
  }

  fun buildSetExpression(emotion: String): String {
    val clean = emotion.trim().lowercase()
    val validated = if (clean in MiyukiBridgeScriptBuilder.VALID_EMOTIONS) clean else "neutral"
    return buildEnvelope("setExpression", strArg = validated)
  }

  fun buildSetGesture(gesture: String, durationSec: Float): String {
    val trimmed = gesture.trim()
    val matched = MiyukiBridgeScriptBuilder.VALID_GESTURES.firstOrNull { it.equals(trimmed, ignoreCase = true) } ?: "Idle"
    val safeDuration = MiyukiBridgeScriptBuilder.sanitizeFloat(durationSec, 0f, 60f, 0f)
    return buildEnvelope("setGesture", strArg = matched, f0 = safeDuration)
  }

  fun buildSetViseme(vowel: String?, weight: Float): String {
    val safeWeight = MiyukiBridgeScriptBuilder.sanitizeFloat(weight, 0f, 1f, 0.85f)
    val clean = vowel?.trim()?.lowercase()
    return if (clean != null && clean in MiyukiBridgeScriptBuilder.VALID_VISEMES) {
      buildEnvelope("setViseme", strArg = clean, f0 = safeWeight)
    } else {
      buildEnvelope("setViseme", strArg = "", f0 = 0f)
    }
  }

  fun buildSetSpeaking(speaking: Boolean): String = buildEnvelope("setSpeaking", b0 = speaking)

  fun buildSetBodyProportions(bust: Float, waist: Float, hip: Float, thigh: Float): String {
    return buildEnvelope(
      "setBodyProportions",
      f0 = MiyukiBridgeScriptBuilder.sanitizeFloat(bust, 0f, 1.5f, 0f),
      f1 = MiyukiBridgeScriptBuilder.sanitizeFloat(waist, 0f, 1.5f, 0f),
      f2 = MiyukiBridgeScriptBuilder.sanitizeFloat(hip, 0f, 1.5f, 0f),
      f3 = MiyukiBridgeScriptBuilder.sanitizeFloat(thigh, 0f, 1.5f, 0f)
    )
  }

  fun buildSetCameraPreset(preset: String): String {
    val clean = preset.trim().lowercase()
    val validated = if (clean in MiyukiBridgeScriptBuilder.VALID_CAMERA_PRESETS) clean else "upper"
    return buildEnvelope("setCameraPreset", strArg = validated)
  }

  fun buildSetEnvironmentPreset(preset: String): String {
    val trimmed = preset.trim()
    val matched = MiyukiBridgeScriptBuilder.VALID_ENVIRONMENT_PRESETS.firstOrNull {
      it.equals(trimmed, ignoreCase = true) ||
        it.replace(" ", "-").equals(trimmed, ignoreCase = true) ||
        it.replace(" ", "_").equals(trimmed, ignoreCase = true)
    } ?: "Studio Dark"
    return buildEnvelope("setEnvironmentPreset", strArg = matched)
  }

  fun buildSetLookAtTarget(normX: Float, normY: Float, active: Boolean): String {
    return buildEnvelope(
      "setLookAtTarget",
      f0 = MiyukiBridgeScriptBuilder.sanitizeFloat(normX, -1f, 1f, 0f),
      f1 = MiyukiBridgeScriptBuilder.sanitizeFloat(normY, -1f, 1f, 0f),
      b0 = active
    )
  }

  fun buildSetArPassthrough(enabled: Boolean): String = buildEnvelope("setArPassthrough", b0 = enabled)

  fun buildSetLiveliness(preset: String): String {
    val clean = preset.trim().lowercase()
    val validated = if (clean in MiyukiBridgeScriptBuilder.VALID_LIVELINESS) clean else "natural"
    return buildEnvelope("setLiveliness", strArg = validated)
  }

  fun buildSetListening(listening: Boolean, intensity: Float = 0.5f): String {
    return buildEnvelope(
      "setListening",
      b0 = listening,
      f0 = MiyukiBridgeScriptBuilder.sanitizeFloat(intensity, 0f, 1f, 0.5f)
    )
  }

  fun buildSetThinking(thinking: Boolean): String = buildEnvelope("setThinking", b0 = thinking)

  fun buildSetWorkPeriod(period: String): String {
    val norm = normalizeEnumToken(period)
    val matched = MiyukiBridgeScriptBuilder.VALID_WORK_PERIODS.firstOrNull { normalizeEnumToken(it) == norm } ?: "Auto"
    return buildEnvelope("setWorkPeriod", strArg = matched)
  }

  fun buildSetWeatherPreset(preset: String): String {
    val norm = normalizeEnumToken(preset)
    val matched = MiyukiBridgeScriptBuilder.VALID_WEATHER_PRESETS.firstOrNull { normalizeEnumToken(it) == norm } ?: "Clear"
    return buildEnvelope("setWeatherPreset", strArg = matched)
  }

  fun buildSetActivity(activity: String): String {
    val norm = normalizeEnumToken(activity)
    val matched = MiyukiBridgeScriptBuilder.VALID_ACTIVITIES.firstOrNull { normalizeEnumToken(it) == norm } ?: "SeatedIdle"
    return buildEnvelope("setActivity", strArg = matched)
  }

  fun buildSetRenderStyle(style: String): String {
    return buildEnvelope("setRenderStyle", strArg = MiyukiBridgeScriptBuilder.normalizeRenderStyle(style))
  }

  fun buildSetRoomStage(stage: String): String {
    return buildEnvelope("setRoomStage", strArg = MiyukiBridgeScriptBuilder.normalizeRoomStage(stage))
  }

  fun buildSetRoomRealismBlend(blend01: Float): String {
    return buildEnvelope(
      "setRoomRealismBlend",
      f0 = MiyukiBridgeScriptBuilder.sanitizeFloat(blend01, 0f, 1f, 0f)
    )
  }

  fun buildSetBodyMorph(name: String, value: Float): String {
    return buildEnvelope(
      "setBodyMorph",
      strArg = name.trim(),
      f0 = MiyukiBridgeScriptBuilder.sanitizeFloat(value, 0f, 1.5f, 0f)
    )
  }

  fun buildResetBodyMorphs(): String = buildEnvelope("resetBodyMorphs")
  fun buildSetOutline(enabled: Boolean): String = buildEnvelope("setOutline", b0 = enabled)
  fun buildSetTheme(theme: String): String = buildEnvelope("setTheme", strArg = theme.trim())

  /**
   * Maps validated WebViewAssetLoader HTTPS URLs to safe Unity local/StreamingAssets paths.
   * Rejects any URL that fails MiyukiBridgeScriptBuilder allowlists.
   */
  fun resolveUnityAssetPath(url: String, filesDir: File?): String? {
    if (MiyukiBridgeScriptBuilder.isValidModelUrl(url)) {
      if (url.startsWith(MiyukiBridgeScriptBuilder.BUNDLED_MODEL_URL_PREFIX)) {
        val fileName = url.removePrefix(MiyukiBridgeScriptBuilder.BUNDLED_MODEL_URL_PREFIX)
        return "streamingAssets://models/$fileName"
      }
      if (url.startsWith(MiyukiBridgeScriptBuilder.CUSTOM_MODEL_URL_PREFIX) && filesDir != null) {
        val fileName = url.removePrefix(MiyukiBridgeScriptBuilder.CUSTOM_MODEL_URL_PREFIX).substringBefore('?')
        return File(File(filesDir, "custom_models"), fileName).absolutePath
      }
      return null
    }
    if (MiyukiBridgeScriptBuilder.isValidCustomDanceUrl(url) && filesDir != null) {
      val fileName = url.removePrefix(MiyukiBridgeScriptBuilder.CUSTOM_DANCE_URL_PREFIX)
      return File(File(filesDir, "custom_dances"), fileName).absolutePath
    }
    if (MiyukiBridgeScriptBuilder.isValidCustomSplatUrl(url) && filesDir != null) {
      val fileName = url.removePrefix(MiyukiBridgeScriptBuilder.CUSTOM_SPLAT_URL_PREFIX)
      return File(File(filesDir, "custom_splats"), fileName).absolutePath
    }
    if (MiyukiBridgeScriptBuilder.isValidCustomAccessoryUrl(url) && filesDir != null) {
      val fileName = url.removePrefix(MiyukiBridgeScriptBuilder.CUSTOM_ACCESSORY_URL_PREFIX).substringBefore('?')
      return File(File(filesDir, "custom_accessories"), fileName).absolutePath
    }
    return null
  }

  fun buildLoadModelUrl(resolvedPath: String, displayName: String): String {
    return buildEnvelope("loadModelUrl", strArg = resolvedPath, strArg2 = displayName.trim())
  }

  fun buildLoadVrmaDance(resolvedPath: String, displayName: String, loop: Boolean = true): String {
    val cleanName = displayName.replace("\r", " ").replace("\n", " ").trim().ifEmpty { "Custom Dance" }
    return buildEnvelope("loadVrmaDance", strArg = resolvedPath, strArg2 = cleanName, b0 = loop)
  }

  fun buildStopVrmaDance(): String = buildEnvelope("stopVrmaDance")

  fun buildSetVrmaDanceSpeed(speed: Float): String {
    return buildEnvelope(
      "setVrmaDanceSpeed",
      f0 = MiyukiBridgeScriptBuilder.sanitizeFloat(speed, 0.25f, 2.0f, 1.0f)
    )
  }

  fun buildSetGroupDanceSquad(squadJson: String): String {
    val parsed = runCatching { payloadJson.parseToJsonElement(squadJson) }.getOrNull()
    val safeJson = if (parsed is JsonArray || parsed is JsonObject) parsed.toString() else "[]"
    return buildEnvelope("setGroupDanceSquad", strArg = safeJson)
  }

  fun buildSetGroupFormation(formation: String): String {
    return buildEnvelope("setGroupFormation", strArg = MiyukiBridgeScriptBuilder.normalizeGroupFormation(formation))
  }

  fun buildSetGroupSyncPattern(pattern: String, canonBeatLag: Float = 0.5f): String {
    return buildEnvelope(
      "setGroupSyncPattern",
      strArg = MiyukiBridgeScriptBuilder.normalizeGroupSyncPattern(pattern),
      f0 = MiyukiBridgeScriptBuilder.sanitizeFloat(canonBeatLag, 0f, 2.0f, 0.5f)
    )
  }

  fun buildStopGroupDance(): String = buildEnvelope("stopGroupDance")
  fun buildSetDanceMirror(enabled: Boolean): String = buildEnvelope("setDanceMirror", b0 = enabled)
  fun buildSetSoloPracticeDance(active: Boolean): String = buildEnvelope("setSoloPracticeDance", b0 = active)
  fun buildSetPoseFrozen(frozen: Boolean): String = buildEnvelope("setPoseFrozen", b0 = frozen)

  fun buildCaptureSnapshot(maxDim: Int = 720, quality: Float = 0.86f): String {
    return buildEnvelope(
      "captureSnapshot",
      i0 = maxDim.coerceIn(128, 1920),
      f0 = MiyukiBridgeScriptBuilder.sanitizeFloat(quality, 0.3f, 0.98f, 0.86f)
    )
  }

  fun buildLoadGaussianSplat(resolvedPath: String): String = buildEnvelope("loadGaussianSplat", strArg = resolvedPath)
  fun buildClearGaussianSplat(): String = buildEnvelope("clearGaussianSplat")

  fun buildSetArLightEstimate(luxNormalized: Float, r: Float, g: Float, b: Float): String {
    return buildEnvelope(
      "setArLightEstimate",
      f0 = MiyukiBridgeScriptBuilder.sanitizeFloat(luxNormalized, 0f, 1f, 0.5f),
      f1 = MiyukiBridgeScriptBuilder.sanitizeFloat(r, 0.75f, 1.25f, 1.0f),
      f2 = MiyukiBridgeScriptBuilder.sanitizeFloat(g, 0.75f, 1.25f, 1.0f),
      f3 = MiyukiBridgeScriptBuilder.sanitizeFloat(b, 0.75f, 1.25f, 1.0f)
    )
  }

  fun buildSetPerformanceTier(tier: String): String {
    return buildEnvelope("setPerformanceTier", strArg = MiyukiBridgeScriptBuilder.normalizePerformanceTier(tier))
  }

  fun buildTriggerTouchZone(zone: String): String {
    return buildEnvelope("triggerTouchZone", strArg = MiyukiBridgeScriptBuilder.normalizeTouchZone(zone))
  }

  fun buildSetActiveToy(toyKind: String): String {
    return buildEnvelope("setActiveToy", strArg = MiyukiBridgeScriptBuilder.normalizeToyKind(toyKind))
  }

  fun buildUpdateToyPointer(ndcX: Float, ndcY: Float): String {
    return buildEnvelope(
      "updateToyPointer",
      f0 = MiyukiBridgeScriptBuilder.sanitizeFloat(ndcX, -1f, 1f, 0f),
      f1 = MiyukiBridgeScriptBuilder.sanitizeFloat(ndcY, -1f, 1f, 0f)
    )
  }

  fun buildHandProp(propKind: String): String {
    return buildEnvelope("handProp", strArg = MiyukiBridgeScriptBuilder.normalizePropKind(propKind))
  }

  fun buildWalkToArPoint(worldX: Float, worldZ: Float): String {
    return buildEnvelope(
      "walkToArPoint",
      f0 = MiyukiBridgeScriptBuilder.sanitizeFloat(worldX, -MiyukiBridgeScriptBuilder.AR_WALK_MAX_X, MiyukiBridgeScriptBuilder.AR_WALK_MAX_X, 0f),
      f1 = MiyukiBridgeScriptBuilder.sanitizeFloat(worldZ, -MiyukiBridgeScriptBuilder.AR_WALK_MAX_Z, MiyukiBridgeScriptBuilder.AR_WALK_MAX_Z, 0f)
    )
  }

  fun buildCancelArWalk(): String = buildEnvelope("cancelArWalk")

  fun buildSetDeviceTilt(tiltX: Float, tiltY: Float): String {
    return buildEnvelope(
      "setDeviceTilt",
      f0 = MiyukiBridgeScriptBuilder.sanitizeFloat(tiltX, -1f, 1f, 0f),
      f1 = MiyukiBridgeScriptBuilder.sanitizeFloat(tiltY, -1f, 1f, 0f)
    )
  }

  fun buildTriggerPhoneShake(intensity: Float = 0.7f): String {
    return buildEnvelope(
      "triggerPhoneShake",
      f0 = MiyukiBridgeScriptBuilder.sanitizeFloat(intensity, 0.1f, 1.0f, 0.7f)
    )
  }

  fun buildSetDeskWallArtDataUrl(dataUrl: String): String {
    val clean = dataUrl.trim()
    val safe = if (MiyukiBridgeScriptBuilder.isValidWallArtDataUrl(clean)) clean else ""
    return buildEnvelope("setDeskWallArtDataUrl", strArg = safe)
  }

  fun buildSetDeskKeepsakeVisual(slotId: String): String {
    return buildEnvelope("setDeskKeepsakeVisual", strArg = MiyukiBridgeScriptBuilder.normalizeKeepsakeSlot(slotId))
  }

  fun buildSetDeskTeacupStyle(styleId: String): String {
    return buildEnvelope("setDeskTeacupStyle", strArg = MiyukiBridgeScriptBuilder.normalizeTeacupStyle(styleId))
  }

  fun buildSetSpeechArticulationFrame(frameJson: String): String {
    val safeJson = MiyukiBridgeScriptBuilder.sanitizeSpeechArticulationJson(frameJson)
    return buildEnvelope("setSpeechArticulationFrame", strArg = safeJson)
  }

  fun buildSetFabricStudioProfile(profileJson: String): String {
    val safeJson = MiyukiBridgeScriptBuilder.sanitizeFabricStudioProfileJson(profileJson)
    return buildEnvelope("setFabricStudioProfile", strArg = safeJson)
  }

  fun buildSetModularAccessory(slot: String, idOrPath: String): String {
    val cleanSlot = MiyukiBridgeScriptBuilder.normalizeWardrobeSlot(slot)
      ?: throw IllegalArgumentException("Unsupported wardrobe slot: $slot")
    return buildEnvelope("setModularAccessory", strArg = cleanSlot, strArg2 = idOrPath.trim())
  }

  fun buildClearModularAccessory(slot: String): String {
    val cleanSlot = MiyukiBridgeScriptBuilder.normalizeWardrobeSlot(slot)
      ?: throw IllegalArgumentException("Unsupported wardrobe slot: $slot")
    return buildEnvelope("clearModularAccessory", strArg = cleanSlot)
  }

  fun buildSetDeskChairCollidersEnabled(enabled: Boolean): String {
    return buildEnvelope("setDeskChairCollidersEnabled", b0 = enabled)
  }

  fun buildSetHoloChalkBoard(stateJson: String): String {
    val safeJson = MiyukiBridgeScriptBuilder.sanitizeHoloChalkBoardJson(stateJson)
    return buildEnvelope("setHoloChalkBoard", strArg = safeJson)
  }

  fun buildClearHoloChalkBoard(): String {
    return buildEnvelope("clearHoloChalkBoard")
  }

  fun buildPointAtHoloChalk(side: String, bulletIndex: Int = 0, durationSec: Float = 2.8f): String {
    val cleanSide = MiyukiBridgeScriptBuilder.normalizeHoloChalkSide(side)
    val safeIndex = bulletIndex.coerceIn(0, 2)
    val safeDur = MiyukiBridgeScriptBuilder.sanitizeFloat(durationSec, 0.4f, 8.0f, 2.8f)
    return buildEnvelope("pointAtHoloChalk", strArg = cleanSide, i0 = safeIndex, f0 = safeDur)
  }

  fun buildSetLivePoseFrame(frameJson: String): String {
    val safeJson = MiyukiBridgeScriptBuilder.sanitizeLivePoseFrameJson(frameJson)
    return buildEnvelope("setLivePoseFrame", strArg = safeJson)
  }

  fun buildClearLivePose(): String {
    return buildEnvelope("clearLivePose")
  }

  fun buildApplyLookDevProfile(profileJson: String): String {
    val safeJson = MiyukiBridgeScriptBuilder.sanitizeLookDevProfileJson(profileJson)
    return buildEnvelope("applyLookDevProfile", strArg = safeJson)
  }

  fun buildResetLookDevProfile(): String {
    return buildEnvelope("resetLookDevProfile")
  }

  fun buildRebakeFaceSdf(forceRebake: Boolean = true): String {
    return buildEnvelope("rebakeFaceSdf", b0 = forceRebake)
  }

  fun buildSetLumenMirrorConfig(configJson: String): String {
    val safeJson = MiyukiBridgeScriptBuilder.sanitizeLumenMirrorConfigJson(configJson)
    return buildEnvelope("setLumenMirrorConfig", strArg = safeJson)
  }

  fun buildSetMoodWeatherState(stateJson: String): String {
    val safeJson = MiyukiBridgeScriptBuilder.sanitizeMoodWeatherStateJson(stateJson)
    return buildEnvelope("setMoodWeatherState", strArg = safeJson)
  }

  fun buildSetSleepSanctuaryState(stateJson: String): String {
    val safeJson = MiyukiBridgeScriptBuilder.sanitizeSleepSanctuaryStateJson(stateJson)
    return buildEnvelope("setSleepSanctuaryState", strArg = safeJson)
  }

  fun buildSetRealityLockState(stateJson: String): String {
    val safeJson = MiyukiBridgeScriptBuilder.sanitizeRealityLockStateJson(stateJson)
    return buildEnvelope("setRealityLockState", strArg = safeJson)
  }

  fun buildSetDeskWindow3DState(stateJson: String): String {
    val safeJson = MiyukiBridgeScriptBuilder.sanitizeDeskWindow3DStateJson(stateJson)
    return buildEnvelope("setDeskWindow3DState", strArg = safeJson)
  }

  fun buildClearDeskWindow3D(): String = buildEnvelope("clearDeskWindow3D")

  fun buildSetArDepthSurface(surfaceJson: String): String {
    val safeJson = MiyukiBridgeScriptBuilder.sanitizeArDepthSurfaceJson(surfaceJson)
    return buildEnvelope("setArDepthSurface", strArg = safeJson)
  }

  fun buildClearArDepthSurface(): String = buildEnvelope("clearArDepthSurface")

  fun buildEvaluateCinemaCamera(cameraJson: String): String {
    val safeJson = MiyukiBridgeScriptBuilder.sanitizeCinemaCameraJson(cameraJson)
    return buildEnvelope("evaluateCinemaCamera", strArg = safeJson)
  }

  fun buildClearCinemaCamera(): String = buildEnvelope("clearCinemaCamera")

  fun buildSetCinemaExposureBias(ev: Float): String {
    val safeEv = MiyukiBridgeScriptBuilder.sanitizeFloat(ev, -3.0f, 3.0f, 0.0f)
    return buildEnvelope("setCinemaExposureBias", f0 = safeEv)
  }

  fun buildCaptureCinemaFrame(maxDim: Int = 1280, quality: Float = 0.92f): String {
    val safeMax = maxDim.coerceIn(160, 2560)
    val safeQ = MiyukiBridgeScriptBuilder.sanitizeFloat(quality, 0.5f, 1.0f, 0.92f)
    return buildEnvelope("captureCinemaFrame", i0 = safeMax, f0 = safeQ)
  }
}

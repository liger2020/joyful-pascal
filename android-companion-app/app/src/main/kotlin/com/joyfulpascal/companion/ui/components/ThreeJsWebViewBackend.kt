package com.joyfulpascal.companion.ui.components

import android.os.Handler
import android.os.Looper
import android.webkit.WebView
import java.lang.ref.WeakReference

/**
 * Default offline Three.js WebGL2 WebView implementation of [MiyukiViewportBackend].
 * Owns the [WebView] weak reference, page-readiness gate, queued [pendingScripts], and
 * transient-frame drop semantics so high-frequency 20-30Hz payloads never flood the queue.
 */
class ThreeJsWebViewBackend : MiyukiViewportBackend {
  companion object {
    internal const val MAX_PENDING_SCRIPTS: Int = 128
  }

  override val kind: MiyukiViewportKind = MiyukiViewportKind.THREE_JS_WEBVIEW

  private val lock = Any()
  private val mainHandler = Handler(Looper.getMainLooper())
  private var webViewRef: WeakReference<WebView>? = null
  private var isPageLoaded: Boolean = false
  private var isDrainingReadyQueue: Boolean = false

  internal var isMainLooperProviderForTest: (() -> Boolean)? = null
  internal var mainPostForTest: ((Runnable) -> Unit)? = null
  internal var evaluateJavascriptForTest: ((WebView, String) -> Unit)? = null

  internal var webView: WebView?
    get() = synchronized(lock) { webViewRef?.get() }
    set(value) = synchronized(lock) {
      webViewRef = if (value != null) WeakReference(value) else null
    }

  internal val pendingScripts = mutableListOf<String>()

  override val isReady: Boolean
    get() = synchronized(lock) { webViewRef?.get() != null && isPageLoaded }

  fun attachWebView(view: WebView) {
    synchronized(lock) {
      if (webViewRef?.get() !== view) {
        webViewRef = WeakReference(view)
        isPageLoaded = false
        isDrainingReadyQueue = false
      }
    }
  }

  fun detachWebView() {
    synchronized(lock) {
      webViewRef?.clear()
      webViewRef = null
      isPageLoaded = false
      isDrainingReadyQueue = false
      pendingScripts.clear()
    }
  }

  fun clearPendingScripts() {
    synchronized(lock) {
      pendingScripts.clear()
    }
  }

  internal fun onPageReady() {
    val wvToDrain: WebView = synchronized(lock) {
      val currentWv = webViewRef?.get() ?: return
      if (isPageLoaded && pendingScripts.isEmpty()) {
        return
      }
      if (isDrainingReadyQueue) {
        return
      }
      isDrainingReadyQueue = true
      currentWv
    }
    if (isOnMainLooper()) {
      drainPendingScriptsOnMain(wvToDrain)
    } else {
      // Keep isPageLoaded = false until the Main-thread drain completes so immediate
      // Main-thread evalJs() calls queue behind pre-ready init commands (strict FIFO).
      postToMain {
        drainPendingScriptsOnMain(wvToDrain)
      }
    }
  }

  private fun drainPendingScriptsOnMain(expectedWv: WebView) {
    while (true) {
      val batch = synchronized(lock) {
        val currentWv = webViewRef?.get()
        if (currentWv !== expectedWv) {
          isDrainingReadyQueue = false
          return
        }
        if (pendingScripts.isEmpty()) {
          isPageLoaded = true
          isDrainingReadyQueue = false
          return
        }
        val copy = pendingScripts.toList()
        pendingScripts.clear()
        copy
      }
      for (script in batch) {
        if (webView !== expectedWv) {
          synchronized(lock) { isDrainingReadyQueue = false }
          return
        }
        evaluateJsOnWebView(expectedWv, script)
      }
    }
  }

  internal fun evalJs(script: String) {
    val wv = synchronized(lock) {
      val currentWv = webViewRef?.get()
      if (currentWv != null && isPageLoaded) {
        currentWv
      } else {
        while (pendingScripts.size >= MAX_PENDING_SCRIPTS) {
          pendingScripts.removeAt(0)
        }
        pendingScripts.add(script)
        null
      }
    }
    if (wv != null) {
      dispatchToWebView(wv, script)
    }
  }

  private inline fun evalTransientJsIfReady(buildScript: () -> String) {
    val wv = synchronized(lock) {
      val currentWv = webViewRef?.get()
      if (currentWv != null && isPageLoaded) currentWv else null
    } ?: return
    dispatchToWebView(wv, buildScript())
  }

  private fun isOnMainLooper(): Boolean {
    isMainLooperProviderForTest?.let { return it() }
    return runCatching {
      val main = Looper.getMainLooper()
      if (main == null) mainPostForTest == null else Looper.myLooper() === main
    }.getOrDefault(false)
  }

  private fun postToMain(block: () -> Unit) {
    val testPoster = mainPostForTest
    if (testPoster != null) {
      testPoster(Runnable { block() })
    } else {
      mainHandler.post(block)
    }
  }

  private fun evaluateJsOnWebView(wv: WebView, script: String) {
    val testEval = evaluateJavascriptForTest
    if (testEval != null) {
      testEval(wv, script)
    } else {
      wv.evaluateJavascript(script, null)
    }
  }

  private fun dispatchToWebView(wv: WebView, script: String) {
    if (isOnMainLooper()) {
      if (webView === wv) {
        evaluateJsOnWebView(wv, script)
      }
    } else {
      postToMain {
        if (webView === wv) {
          evaluateJsOnWebView(wv, script)
        }
      }
    }
  }

  override fun onHostPause() {
    webView?.onPause()
  }

  override fun onHostResume() {
    webView?.onResume()
  }

  override fun setExpression(emotion: String) =
    evalJs(MiyukiBridgeScriptBuilder.buildSetExpression(emotion))

  override fun setGesture(gesture: String, durationSec: Float) =
    evalJs(MiyukiBridgeScriptBuilder.buildSetGesture(gesture, durationSec))

  override fun setViseme(vowel: String?, weight: Float) {
    evalTransientJsIfReady { MiyukiBridgeScriptBuilder.buildSetViseme(vowel, weight) }
  }

  override fun setSpeaking(speaking: Boolean) =
    evalJs(MiyukiBridgeScriptBuilder.buildSetSpeaking(speaking))

  override fun setBodyProportions(bust: Float, waist: Float, hip: Float, thigh: Float) =
    evalJs(MiyukiBridgeScriptBuilder.buildSetBodyProportions(bust, waist, hip, thigh))

  override fun setCameraPreset(preset: String) =
    evalJs(MiyukiBridgeScriptBuilder.buildSetCameraPreset(preset))

  override fun setEnvironmentPreset(preset: String) =
    evalJs(MiyukiBridgeScriptBuilder.buildSetEnvironmentPreset(preset))

  override fun setLookAtTarget(normX: Float, normY: Float, active: Boolean) {
    evalTransientJsIfReady { MiyukiBridgeScriptBuilder.buildSetLookAtTarget(normX, normY, active) }
  }

  override fun setArPassthrough(enabled: Boolean) =
    evalJs(MiyukiBridgeScriptBuilder.buildSetArPassthrough(enabled))

  override fun setLiveliness(preset: String) =
    evalJs(MiyukiBridgeScriptBuilder.buildSetLiveliness(preset))

  override fun setListening(listening: Boolean, intensity: Float) =
    evalJs(MiyukiBridgeScriptBuilder.buildSetListening(listening, intensity))

  override fun setThinking(thinking: Boolean) =
    evalJs(MiyukiBridgeScriptBuilder.buildSetThinking(thinking))

  override fun setWorkPeriod(period: String) =
    evalJs(MiyukiBridgeScriptBuilder.buildSetWorkPeriod(period))

  override fun setWeatherPreset(preset: String) =
    evalJs(MiyukiBridgeScriptBuilder.buildSetWeatherPreset(preset))

  override fun setActivity(activity: String) =
    evalJs(MiyukiBridgeScriptBuilder.buildSetActivity(activity))

  override fun setRenderStyle(style: String) =
    evalJs(MiyukiBridgeScriptBuilder.buildSetRenderStyle(style))

  override fun setRoomStage(stage: String) =
    evalJs(MiyukiBridgeScriptBuilder.buildSetRoomStage(stage))

  override fun setRoomRealismBlend(blend01: Float) =
    evalJs(MiyukiBridgeScriptBuilder.buildSetRoomRealismBlend(blend01))

  override fun setBodyMorph(name: String, value: Float) =
    evalJs(MiyukiBridgeScriptBuilder.buildSetBodyMorph(name, value))

  override fun resetBodyMorphs() =
    evalJs(MiyukiBridgeScriptBuilder.buildResetBodyMorphs())

  override fun setOutline(enabled: Boolean) =
    evalJs(MiyukiBridgeScriptBuilder.buildSetOutline(enabled))

  override fun setTheme(theme: String) =
    evalJs(MiyukiBridgeScriptBuilder.buildSetTheme(theme))

  override fun loadModelUrl(url: String, displayName: String) {
    if (!MiyukiBridgeScriptBuilder.isValidModelUrl(url)) return
    evalJs(MiyukiBridgeScriptBuilder.buildLoadModelUrl(url, displayName))
  }

  override fun loadVrmaDance(url: String, displayName: String, loop: Boolean) {
    if (!MiyukiBridgeScriptBuilder.isValidCustomDanceUrl(url)) return
    evalJs(MiyukiBridgeScriptBuilder.buildLoadVrmaDance(url, displayName, loop))
  }

  override fun stopVrmaDance() =
    evalJs(MiyukiBridgeScriptBuilder.buildStopVrmaDance())

  override fun setVrmaDanceSpeed(speed: Float) =
    evalJs(MiyukiBridgeScriptBuilder.buildSetVrmaDanceSpeed(speed))

  override fun setGroupDanceSquad(squadJson: String) =
    evalJs(MiyukiBridgeScriptBuilder.buildSetGroupDanceSquad(squadJson))

  override fun setGroupFormation(formation: String) =
    evalJs(MiyukiBridgeScriptBuilder.buildSetGroupFormation(formation))

  override fun setGroupSyncPattern(pattern: String, canonBeatLag: Float) =
    evalJs(MiyukiBridgeScriptBuilder.buildSetGroupSyncPattern(pattern, canonBeatLag))

  override fun stopGroupDance() =
    evalJs(MiyukiBridgeScriptBuilder.buildStopGroupDance())

  override fun setDanceMirror(enabled: Boolean) =
    evalJs(MiyukiBridgeScriptBuilder.buildSetDanceMirror(enabled))

  override fun setSoloPracticeDance(active: Boolean) =
    evalJs(MiyukiBridgeScriptBuilder.buildSetSoloPracticeDance(active))

  override fun setPoseFrozen(frozen: Boolean) =
    evalJs(MiyukiBridgeScriptBuilder.buildSetPoseFrozen(frozen))

  override fun captureSnapshot(maxDim: Int, quality: Float) =
    evalJs(MiyukiBridgeScriptBuilder.buildCaptureSnapshot(maxDim, quality))

  override fun loadGaussianSplat(url: String) {
    if (!MiyukiBridgeScriptBuilder.isValidCustomSplatUrl(url)) return
    evalJs(MiyukiBridgeScriptBuilder.buildLoadGaussianSplat(url))
  }

  override fun clearGaussianSplat() =
    evalJs(MiyukiBridgeScriptBuilder.buildClearGaussianSplat())

  override fun setArLightEstimate(luxNormalized: Float, r: Float, g: Float, b: Float) {
    // Drop high-frequency sensor updates while page is not loaded so pendingScripts never floods
    evalTransientJsIfReady { MiyukiBridgeScriptBuilder.buildSetArLightEstimate(luxNormalized, r, g, b) }
  }

  override fun setPerformanceTier(tier: String) =
    evalJs(MiyukiBridgeScriptBuilder.buildSetPerformanceTier(tier))

  override fun triggerTouchZone(zone: String) =
    evalJs(MiyukiBridgeScriptBuilder.buildTriggerTouchZone(zone))

  override fun setActiveToy(toyKind: String) =
    evalJs(MiyukiBridgeScriptBuilder.buildSetActiveToy(toyKind))

  override fun updateToyPointer(ndcX: Float, ndcY: Float) {
    evalTransientJsIfReady { MiyukiBridgeScriptBuilder.buildUpdateToyPointer(ndcX, ndcY) }
  }

  override fun handProp(propKind: String) =
    evalJs(MiyukiBridgeScriptBuilder.buildHandProp(propKind))

  override fun walkToArPoint(worldX: Float, worldZ: Float) =
    evalJs(MiyukiBridgeScriptBuilder.buildWalkToArPoint(worldX, worldZ))

  override fun cancelArWalk() =
    evalJs(MiyukiBridgeScriptBuilder.buildCancelArWalk())

  override fun setDeviceTilt(tiltX: Float, tiltY: Float) {
    // Drop high-frequency tilt samples while page is not loaded so pendingScripts never floods
    evalTransientJsIfReady { MiyukiBridgeScriptBuilder.buildSetDeviceTilt(tiltX, tiltY) }
  }

  override fun triggerPhoneShake(intensity: Float) =
    evalJs(MiyukiBridgeScriptBuilder.buildTriggerPhoneShake(intensity))

  override fun setDeskWallArtDataUrl(dataUrl: String) {
    val clean = dataUrl.trim()
    if (!MiyukiBridgeScriptBuilder.isValidWallArtDataUrl(clean)) return
    evalJs(MiyukiBridgeScriptBuilder.buildSetDeskWallArtDataUrl(clean))
  }

  override fun setDeskKeepsakeVisual(slotId: String) =
    evalJs(MiyukiBridgeScriptBuilder.buildSetDeskKeepsakeVisual(slotId))

  override fun setDeskTeacupStyle(styleId: String) =
    evalJs(MiyukiBridgeScriptBuilder.buildSetDeskTeacupStyle(styleId))

  override fun setSpeechArticulationFrame(frameJson: String) {
    // Check readiness BEFORE sanitizing/building JS so unready 20-30Hz frames incur zero JSON parse work
    evalTransientJsIfReady { MiyukiBridgeScriptBuilder.buildSetSpeechArticulationFrame(frameJson) }
  }

  override fun setFabricStudioProfile(profileJson: String) =
    evalJs(MiyukiBridgeScriptBuilder.buildSetFabricStudioProfile(profileJson))

  override fun setModularAccessory(slot: String, idOrUrl: String) {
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
    evalJs(MiyukiBridgeScriptBuilder.buildSetModularAccessory(cleanSlot, safeTarget))
  }

  override fun clearModularAccessory(slot: String) {
    val cleanSlot = MiyukiBridgeScriptBuilder.normalizeWardrobeSlot(slot) ?: return
    evalJs(MiyukiBridgeScriptBuilder.buildClearModularAccessory(cleanSlot))
  }

  override fun setDeskChairCollidersEnabled(enabled: Boolean) =
    evalJs(MiyukiBridgeScriptBuilder.buildSetDeskChairCollidersEnabled(enabled))

  override fun setHoloChalkBoard(stateJson: String) =
    evalJs(MiyukiBridgeScriptBuilder.buildSetHoloChalkBoard(stateJson))

  override fun clearHoloChalkBoard() =
    evalJs(MiyukiBridgeScriptBuilder.buildClearHoloChalkBoard())

  override fun pointAtHoloChalk(side: String, bulletIndex: Int, durationSec: Float) =
    evalJs(MiyukiBridgeScriptBuilder.buildPointAtHoloChalk(side, bulletIndex, durationSec))

  override fun setLivePoseFrame(frameJson: String) {
    // Check readiness BEFORE sanitizing/building JS so unready 20-30Hz live frames incur zero JSON parse work
    evalTransientJsIfReady { MiyukiBridgeScriptBuilder.buildSetLivePoseFrame(frameJson) }
  }

  override fun clearLivePose() =
    evalJs(MiyukiBridgeScriptBuilder.buildClearLivePose())

  override fun applyLookDevProfileJson(profileJson: String) =
    evalJs(MiyukiBridgeScriptBuilder.buildApplyLookDevProfile(profileJson))

  override fun resetLookDevProfile() =
    evalJs(MiyukiBridgeScriptBuilder.buildResetLookDevProfile())

  override fun rebakeFaceSdf(forceRebake: Boolean) =
    evalJs(MiyukiBridgeScriptBuilder.buildRebakeFaceSdf(forceRebake))

  override fun setLumenMirrorConfigJson(configJson: String) =
    evalJs(MiyukiBridgeScriptBuilder.buildSetLumenMirrorConfig(configJson))

  override fun setMoodWeatherStateJson(stateJson: String) =
    evalJs(MiyukiBridgeScriptBuilder.buildSetMoodWeatherState(stateJson))

  override fun setSleepSanctuaryStateJson(stateJson: String) =
    evalJs(MiyukiBridgeScriptBuilder.buildSetSleepSanctuaryState(stateJson))

  override fun setRealityLockStateJson(stateJson: String) =
    evalJs(MiyukiBridgeScriptBuilder.buildSetRealityLockState(stateJson))

  override fun setDeskWindow3DStateJson(stateJson: String) {
    evalTransientJsIfReady { MiyukiBridgeScriptBuilder.buildSetDeskWindow3DState(stateJson) }
  }

  override fun clearDeskWindow3D() =
    evalJs(MiyukiBridgeScriptBuilder.buildClearDeskWindow3D())

  override fun setArDepthSurfaceJson(surfaceJson: String) {
    evalTransientJsIfReady { MiyukiBridgeScriptBuilder.buildSetArDepthSurface(surfaceJson) }
  }

  override fun clearArDepthSurface() =
    evalJs(MiyukiBridgeScriptBuilder.buildClearArDepthSurface())

  override fun evaluateCinemaCameraJson(cameraJson: String) {
    evalTransientJsIfReady { MiyukiBridgeScriptBuilder.buildEvaluateCinemaCamera(cameraJson) }
  }

  override fun clearCinemaCamera() =
    evalJs(MiyukiBridgeScriptBuilder.buildClearCinemaCamera())

  override fun setCinemaExposureBias(ev: Float) =
    evalJs(MiyukiBridgeScriptBuilder.buildSetCinemaExposureBias(ev))

  override fun captureCinemaFrame(maxDim: Int, quality: Float) =
    evalJs(MiyukiBridgeScriptBuilder.buildCaptureCinemaFrame(maxDim, quality))
}

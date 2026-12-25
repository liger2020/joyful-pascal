package com.joyfulpascal.companion.ui.components

import android.os.Handler
import android.os.Looper
import com.joyfulpascal.companion.data.ModelStats
import kotlinx.serialization.json.Json

/**
 * Static JNI receiver invoked from unity-miyuki-mobile's MiyukiMobileBridge.cs via AndroidJavaClass.
 * Kept intact under R8 via proguard-rules.pro section #8.
 */
object MiyukiUnityReceiver {
  private val mainHandler = Handler(Looper.getMainLooper())
  private val json = Json { ignoreUnknownKeys = true }

  @Volatile private var activeBackend: UnityViewportBackend? = null
  @Volatile private var activeController: VrmViewportController? = null
  @Volatile private var activeCallbacks: MiyukiViewportCallbacks? = null

  internal fun bind(
    backend: UnityViewportBackend,
    controller: VrmViewportController,
    callbacks: MiyukiViewportCallbacks
  ) {
    activeBackend = backend
    activeController = controller
    activeCallbacks = callbacks
  }

  internal fun unbind(backend: UnityViewportBackend) {
    if (activeBackend === backend) {
      activeBackend = null
      activeController = null
      activeCallbacks = null
    }
  }

  @JvmStatic
  fun onBridgeReady(@Suppress("UNUSED_PARAMETER") payload: String = "") {
    if (payload.length > MiyukiBridgeScriptBuilder.MAX_BRIDGE_CALLBACK_CHARS) return
    UnityPlayerSingletonHolder.markBridgeReady()
    mainHandler.post { activeBackend?.onUnityBridgeReady() }
  }

  @JvmStatic
  fun onModelLoaded(payloadJson: String) {
    if (payloadJson.length > MiyukiBridgeScriptBuilder.MAX_BRIDGE_CALLBACK_CHARS) return
    runCatching {
      val stats = json.decodeFromString<ModelStats>(payloadJson)
      mainHandler.post { activeCallbacks?.onModelLoaded?.invoke(stats) }
    }
  }

  @JvmStatic
  fun onModelError(errorMsg: String) {
    val bounded = errorMsg.take(MiyukiBridgeScriptBuilder.MAX_BRIDGE_CALLBACK_CHARS)
    mainHandler.post { activeCallbacks?.onModelError?.invoke(bounded) }
  }

  @JvmStatic
  fun onAvatarTouched(zone: String) {
    if (zone.length > MiyukiBridgeScriptBuilder.MAX_BRIDGE_CALLBACK_CHARS) return
    mainHandler.post { activeCallbacks?.onAvatarTouched?.invoke(zone) }
  }

  @JvmStatic
  fun touchZone(payloadJson: String) {
    if (payloadJson.length > MiyukiBridgeScriptBuilder.MAX_BRIDGE_CALLBACK_CHARS) return
    val cleanZone = MiyukiBridgeScriptBuilder.extractTouchZoneFromPayload(payloadJson)
    mainHandler.post { activeCallbacks?.onAvatarTouched?.invoke(cleanZone) }
  }

  @JvmStatic
  fun onArWalkStateChanged(payloadJson: String) {
    if (payloadJson.length > MiyukiBridgeScriptBuilder.MAX_BRIDGE_CALLBACK_CHARS) return
    mainHandler.post { activeController?.notifyArWalkStateChanged(payloadJson) }
  }

  @JvmStatic
  fun onVrmaDanceStateChanged(payloadJson: String) {
    if (payloadJson.length > MiyukiBridgeScriptBuilder.MAX_BRIDGE_CALLBACK_CHARS) return
    mainHandler.post {
      activeController?.notifyVrmaDanceStateChanged(payloadJson)
      activeCallbacks?.onVrmaDanceStateChanged?.invoke(payloadJson)
    }
  }

  @JvmStatic
  fun onVrmaDanceError(errorMsg: String) {
    val bounded = errorMsg.take(MiyukiBridgeScriptBuilder.MAX_BRIDGE_CALLBACK_CHARS)
    mainHandler.post {
      activeController?.notifyVrmaDanceError(bounded)
      activeCallbacks?.onVrmaDanceError?.invoke(bounded)
    }
  }

  @JvmStatic
  fun onSnapshotCaptured(payloadJson: String) {
    if (payloadJson.length > MiyukiBridgeScriptBuilder.MAX_BRIDGE_SNAPSHOT_CHARS) {
      mainHandler.post { activeController?.notifySnapshotCaptured("") }
      return
    }
    mainHandler.post {
      activeController?.notifySnapshotCaptured(payloadJson)
      activeCallbacks?.onSnapshotCaptured?.invoke(payloadJson)
    }
  }

  @JvmStatic
  fun onDeskMemorySlotTapped(slotKind: String) {
    if (slotKind.length > MiyukiBridgeScriptBuilder.MAX_BRIDGE_CALLBACK_CHARS) return
    val clean = MiyukiBridgeScriptBuilder.normalizeDeskMemorySlotKind(slotKind) ?: return
    mainHandler.post {
      activeController?.notifyDeskMemorySlotTapped(clean)
      activeCallbacks?.onDeskMemorySlotTapped?.invoke(clean)
    }
  }
}

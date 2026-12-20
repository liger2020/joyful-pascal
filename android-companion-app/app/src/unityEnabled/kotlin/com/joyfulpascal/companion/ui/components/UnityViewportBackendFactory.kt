package com.joyfulpascal.companion.ui.components

import android.view.ViewGroup
import android.widget.FrameLayout
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.ui.Modifier
import androidx.compose.ui.viewinterop.AndroidView
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import androidx.lifecycle.compose.LocalLifecycleOwner
import java.io.File

/**
 * Real Unity 6 ARM64 Vulkan UaaL factory compiled ONLY when `-PmiyukiEnableUnity=true`
 * and `:unityLibrary` is present.
 */
object UnityViewportBackendFactory {
  const val IS_UNITY_COMPILED_IN: Boolean = true

  fun createBackend(
    @Suppress("UNUSED_PARAMETER") controller: VrmViewportController,
    filesDir: File,
    callbacks: MiyukiViewportCallbacks
  ): MiyukiViewportBackend? {
    return UnityViewportBackend(filesDir, callbacks)
  }

  @Composable
  fun UnityViewportSurface(
    backend: MiyukiViewportBackend,
    controller: VrmViewportController,
    isTransparent: Boolean,
    modifier: Modifier = Modifier
  ) {
    val unityBackend = backend as? UnityViewportBackend ?: return
    val lifecycleOwner = LocalLifecycleOwner.current

    DisposableEffect(lifecycleOwner, unityBackend, controller) {
      unityBackend.callbacks?.let { cb ->
        MiyukiUnityReceiver.bind(unityBackend, controller, cb)
      }
      if (UnityPlayerSingletonHolder.isBridgeReady()) {
        unityBackend.onUnityBridgeReady()
      }
      val observer = LifecycleEventObserver { _, event ->
        when (event) {
          Lifecycle.Event.ON_START -> unityBackend.onHostStart()
          Lifecycle.Event.ON_RESUME -> unityBackend.onHostResume()
          Lifecycle.Event.ON_PAUSE -> {
            controller.stopGroupDance()
            controller.notifyGroupDanceCleared()
            controller.setSoloPracticeDance(false)
            controller.notifyViewportPaused()
            unityBackend.onHostPause()
          }
          Lifecycle.Event.ON_STOP -> unityBackend.onHostStop()
          else -> Unit
        }
      }
      lifecycleOwner.lifecycle.addObserver(observer)
      onDispose {
        lifecycleOwner.lifecycle.removeObserver(observer)
        MiyukiUnityReceiver.unbind(unityBackend)
      }
    }

    LaunchedEffect(unityBackend, isTransparent) {
      unityBackend.setArPassthrough(isTransparent)
    }

    AndroidView(
      modifier = modifier,
      factory = { context ->
        FrameLayout(context).apply {
          layoutParams = ViewGroup.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT,
            ViewGroup.LayoutParams.MATCH_PARENT
          )
          setBackgroundColor(if (isTransparent) android.graphics.Color.TRANSPARENT else 0xFF0D1322.toInt())
          unityBackend.attachPlayerToContainer(this, context)
        }
      },
      update = { container ->
        container.setBackgroundColor(if (isTransparent) android.graphics.Color.TRANSPARENT else 0xFF0D1322.toInt())
      },
      onRelease = { container ->
        unityBackend.detachPlayerFromContainer(container)
      }
    )
  }
}

package com.joyfulpascal.companion.ui.components

import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import com.joyfulpascal.companion.data.ModelStats

/**
 * Unified 3D viewport host composable.
 * - Default (Round 5 WebGL2 build): renders the lean offline Three.js + @pixiv/three-vrm WebView.
 * - Opt-in Unity 6 UaaL build (-PmiyukiEnableUnity=true): when [preferUnityBackend] is true and
 *   `:unityLibrary` is compiled in, hosts the native ARM64 Vulkan URP UnityPlayerForActivityOrService
 *   and binds it transparently to [controller].
 */
@Composable
fun MiyukiViewportHost(
  controller: VrmViewportController,
  onModelLoaded: (ModelStats) -> Unit,
  onModelError: (String) -> Unit,
  onAvatarTouched: (String) -> Unit,
  modifier: Modifier = Modifier,
  isTransparent: Boolean = false,
  preferUnityBackend: Boolean = UnityViewportBackendFactory.IS_UNITY_COMPILED_IN,
  onVrmaDanceStateChanged: (String) -> Unit = {},
  onVrmaDanceError: (String) -> Unit = {},
  onSnapshotCaptured: (String) -> Unit = {},
  onDeskMemorySlotTapped: (String) -> Unit = {}
) {
  val useUnity = UnityViewportBackendFactory.IS_UNITY_COMPILED_IN && preferUnityBackend
  if (!useUnity) {
    DisposableEffect(controller) {
      controller.setBackend(null)
      onDispose {}
    }
    VrmWebViewViewport(
      controller = controller,
      onModelLoaded = onModelLoaded,
      onModelError = onModelError,
      onAvatarTouched = onAvatarTouched,
      modifier = modifier,
      isTransparent = isTransparent,
      onVrmaDanceStateChanged = onVrmaDanceStateChanged,
      onVrmaDanceError = onVrmaDanceError,
      onSnapshotCaptured = onSnapshotCaptured,
      onDeskMemorySlotTapped = onDeskMemorySlotTapped
    )
    return
  }

  val context = LocalContext.current
  val currentOnModelLoaded = rememberUpdatedState(onModelLoaded)
  val currentOnModelError = rememberUpdatedState(onModelError)
  val currentOnAvatarTouched = rememberUpdatedState(onAvatarTouched)
  val currentOnVrmaState = rememberUpdatedState(onVrmaDanceStateChanged)
  val currentOnVrmaError = rememberUpdatedState(onVrmaDanceError)
  val currentOnSnapshot = rememberUpdatedState(onSnapshotCaptured)
  val currentOnDeskMemorySlotTapped = rememberUpdatedState(onDeskMemorySlotTapped)

  val callbacks = remember {
    MiyukiViewportCallbacks(
      onModelLoaded = { currentOnModelLoaded.value(it) },
      onModelError = { currentOnModelError.value(it) },
      onAvatarTouched = { currentOnAvatarTouched.value(it) },
      onVrmaDanceStateChanged = { currentOnVrmaState.value(it) },
      onVrmaDanceError = { currentOnVrmaError.value(it) },
      onSnapshotCaptured = { currentOnSnapshot.value(it) },
      onDeskMemorySlotTapped = { currentOnDeskMemorySlotTapped.value(it) }
    )
  }

  val unityBackend = remember(controller, context.filesDir) {
    UnityViewportBackendFactory.createBackend(
      controller = controller,
      filesDir = context.filesDir,
      callbacks = callbacks
    )
  }

  if (unityBackend == null) {
    DisposableEffect(controller) {
      controller.setBackend(null)
      onDispose {}
    }
    VrmWebViewViewport(
      controller = controller,
      onModelLoaded = onModelLoaded,
      onModelError = onModelError,
      onAvatarTouched = onAvatarTouched,
      modifier = modifier,
      isTransparent = isTransparent,
      onVrmaDanceStateChanged = onVrmaDanceStateChanged,
      onVrmaDanceError = onVrmaDanceError,
      onSnapshotCaptured = onSnapshotCaptured,
      onDeskMemorySlotTapped = onDeskMemorySlotTapped
    )
    return
  }

  DisposableEffect(controller, unityBackend) {
    controller.setBackend(unityBackend)
    MiyukiViewportLifecycleBus.register(unityBackend)
    onDispose {
      MiyukiViewportLifecycleBus.unregister(unityBackend)
      controller.setBackend(null)
    }
  }

  UnityViewportBackendFactory.UnityViewportSurface(
    backend = unityBackend,
    controller = controller,
    isTransparent = isTransparent,
    modifier = modifier
  )
}

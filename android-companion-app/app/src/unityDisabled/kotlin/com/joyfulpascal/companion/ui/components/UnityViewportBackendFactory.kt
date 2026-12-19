package com.joyfulpascal.companion.ui.components

import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import java.io.File

/**
 * Compile-time stub included when `-PmiyukiEnableUnity` is NOT enabled (default lean WebGL2 build).
 * Zero Unity dependencies, zero reflection, zero APK overhead.
 */
object UnityViewportBackendFactory {
  const val IS_UNITY_COMPILED_IN: Boolean = false

  fun createBackend(
    @Suppress("UNUSED_PARAMETER") controller: VrmViewportController,
    @Suppress("UNUSED_PARAMETER") filesDir: File,
    @Suppress("UNUSED_PARAMETER") callbacks: MiyukiViewportCallbacks
  ): MiyukiViewportBackend? = null

  @Composable
  fun UnityViewportSurface(
    @Suppress("UNUSED_PARAMETER") backend: MiyukiViewportBackend,
    @Suppress("UNUSED_PARAMETER") controller: VrmViewportController,
    @Suppress("UNUSED_PARAMETER") isTransparent: Boolean,
    @Suppress("UNUSED_PARAMETER") modifier: Modifier = Modifier
  ) {
    // No-op in WebGL2-only builds.
  }
}

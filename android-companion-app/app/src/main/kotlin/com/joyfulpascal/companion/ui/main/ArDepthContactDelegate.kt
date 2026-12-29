package com.joyfulpascal.companion.ui.main

import android.content.Context
import com.joyfulpascal.companion.ar.ArDepthFrameSnapshot
import com.joyfulpascal.companion.ar.ArDepthMath
import com.joyfulpascal.companion.ar.ArDepthSessionProvider
import com.joyfulpascal.companion.ui.components.VrmViewportController
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update

data class ArDepthContactUiState(
  val isArDeskActive: Boolean = false,
  val isDepthApiSupported: Boolean = false,
  val isDepthApiActive: Boolean = false,
  val thermalDepthHz: Float = 15.0f,
  val surfaceConfidence01: Float = 0f,
  val surfaceSlopeDeg: Float = 0f,
  val lastSnapshot: ArDepthFrameSnapshot = ArDepthFrameSnapshot.FLAT_FALLBACK
)

/**
 * Round 2 (#40 / U7): ViewModel delegate coordinating optional ARCore Depth Contact IK &amp;
 * real-world occlusion, thermal-tier rate throttling (15/10/5/0 Hz), and lifecycle teardown
 * without inflating MainScreenViewModel.kt.
 */
class ArDepthContactDelegate(
  private val viewportController: VrmViewportController,
  private val sessionProvider: ArDepthSessionProvider = ArDepthSessionProvider(null),
  private val clockMs: () -> Long = { System.currentTimeMillis() }
) {
  constructor(context: Context, viewportController: VrmViewportController) : this(
    viewportController = viewportController,
    sessionProvider = ArDepthSessionProvider(context.applicationContext)
  )

  private val _state = MutableStateFlow(ArDepthContactUiState())
  val state: StateFlow<ArDepthContactUiState> = _state.asStateFlow()

  private var thermalTier: String = "nominal"
  private var lastDispatchMs: Long = 0L

  fun onArDeskModeChanged(active: Boolean) {
    if (!active) {
      sessionProvider.stopAndRelease()
      lastDispatchMs = 0L
      viewportController.clearArDepthSurface()
      _state.update {
        it.copy(
          isArDeskActive = false,
          isDepthApiActive = false,
          surfaceConfidence01 = 0f,
          surfaceSlopeDeg = 0f,
          lastSnapshot = ArDepthFrameSnapshot.FLAT_FALLBACK
        )
      }
      return
    }

    val supported = sessionProvider.probeSupport()
    val hz = ArDepthMath.resolveTargetDepthHz(thermalTier)
    _state.update {
      it.copy(
        isArDeskActive = true,
        isDepthApiSupported = supported,
        thermalDepthHz = hz
      )
    }
    if (hz <= 0f) {
      viewportController.clearArDepthSurface()
    }
  }

  fun onLifecyclePaused() {
    sessionProvider.stopAndRelease()
    lastDispatchMs = 0L
    if (_state.value.isArDeskActive || _state.value.isDepthApiActive) {
      viewportController.clearArDepthSurface()
      _state.update {
        it.copy(
          isDepthApiActive = false,
          surfaceConfidence01 = 0f,
          surfaceSlopeDeg = 0f,
          lastSnapshot = ArDepthFrameSnapshot.FLAT_FALLBACK
        )
      }
    }
  }

  fun onThermalTierChanged(tier: String) {
    thermalTier = tier.trim().lowercase().ifBlank { "nominal" }
    val hz = ArDepthMath.resolveTargetDepthHz(thermalTier)
    _state.update { it.copy(thermalDepthHz = hz) }
    if (hz <= 0f) {
      sessionProvider.pause()
      viewportController.clearArDepthSurface()
      _state.update {
        it.copy(
          isDepthApiActive = false,
          surfaceConfidence01 = 0f,
          lastSnapshot = ArDepthFrameSnapshot.FLAT_FALLBACK
        )
      }
    }
  }

  /**
   * Publishes an ephemeral depth snapshot into the active 3D viewport (WebGL2 or Unity Vulkan),
   * strictly enforcing thermal Hz rate limiting and AR Desk Mode gating.
   */
  fun submitDepthSnapshot(snapshot: ArDepthFrameSnapshot): Boolean {
    val cur = _state.value
    if (!cur.isArDeskActive) return false
    val hz = ArDepthMath.resolveTargetDepthHz(thermalTier)
    if (hz <= 0f) {
      viewportController.clearArDepthSurface()
      return false
    }

    val now = clockMs()
    val minIntervalMs = (1000.0 / hz.toDouble()).toLong().coerceAtLeast(50L)
    if (lastDispatchMs > 0L && (now - lastDispatchMs) < minIntervalMs) {
      return false
    }
    lastDispatchMs = now

    val effective = if (snapshot.isDepthApiActive && snapshot.confidence01 > 0.05f) {
      snapshot
    } else {
      ArDepthFrameSnapshot.FLAT_FALLBACK
    }

    _state.update {
      it.copy(
        isDepthApiActive = effective.isDepthApiActive,
        surfaceConfidence01 = effective.confidence01,
        surfaceSlopeDeg = effective.surfaceSlopeDeg,
        lastSnapshot = effective
      )
    }
    if (effective.isDepthApiActive) {
      viewportController.setArDepthSurfaceJson(effective.toBridgeJson())
    } else {
      viewportController.clearArDepthSurface()
    }
    return true
  }

  fun dispose() {
    sessionProvider.stopAndRelease()
    viewportController.clearArDepthSurface()
  }
}

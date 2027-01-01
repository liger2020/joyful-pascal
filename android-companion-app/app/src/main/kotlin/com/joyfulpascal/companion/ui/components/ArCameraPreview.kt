package com.joyfulpascal.companion.ui.components

import android.Manifest
import android.annotation.SuppressLint
import android.content.Context
import android.content.pm.PackageManager
import android.graphics.SurfaceTexture
import android.hardware.Sensor
import android.hardware.SensorEvent
import android.hardware.SensorEventListener
import android.hardware.SensorManager
import android.hardware.camera2.CameraCaptureSession
import android.hardware.camera2.CameraCharacteristics
import android.hardware.camera2.CameraDevice
import android.hardware.camera2.CameraManager
import android.hardware.camera2.CaptureRequest
import android.hardware.camera2.CaptureResult
import android.hardware.camera2.TotalCaptureResult
import android.hardware.camera2.params.OutputConfiguration
import android.hardware.camera2.params.SessionConfiguration
import android.os.Handler
import android.os.HandlerThread
import android.os.Looper
import android.os.SystemClock
import android.view.Surface
import android.view.TextureView
import android.view.ViewGroup
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.ui.Modifier
import androidx.compose.ui.viewinterop.AndroidView
import androidx.core.content.ContextCompat
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import androidx.lifecycle.compose.LocalLifecycleOwner
import com.joyfulpascal.companion.ar.ArDepthFrameSnapshot
import com.joyfulpascal.companion.ar.ArDepthMath
import kotlin.math.ln

/**
 * High-performance rear camera preview pass-through layer for AR Desk Mode.
 *
 * Privacy & Security Guarantees:
 * 1. Zero Frame Storage: Preview frames are streamed strictly from the hardware camera sensor
 *    directly to the GPU-backed SurfaceTexture with NO ImageReader or CPU frame extraction.
 * 2. Zero Network Transmission: Preview frames are never dispatched over any network socket or IPC.
 * 3. Lifecycle Bounded: Camera sessions are strictly opened only while active in the foreground
 *    and are immediately closed and released on ON_PAUSE, ON_STOP, or mode exit.
 */
object ArLightEstimateMath {
  private val LN_2001 = ln(2001.0)
  const val MIN_EMIT_INTERVAL_MS = 250L

  /**
   * Maps ambient illuminance in lux into [0..1] via logarithmic curve `ln(1 + lux) / ln(2001)`.
   */
  fun normalizeLux(lux: Float): Float {
    if (!lux.isFinite() || lux < 0f) return 0.5f
    return (ln(1.0 + lux.toDouble()) / LN_2001).toFloat().coerceIn(0f, 1f)
  }

  /**
   * Inverts Camera2 AWB COLOR_CORRECTION_GAINS `(1/R, 1/G, 1/B)` to recover physical ambient light color,
   * mean-normalized and clamped to `[0.75f, 1.25f]` with `(1f, 1f, 1f)` fallback on invalid inputs.
   */
  fun computeInvertedColorTint(
    rGain: Float?,
    gEvenGain: Float?,
    gOddGain: Float?,
    bGain: Float?
  ): Triple<Float, Float, Float> {
    if (rGain == null || gEvenGain == null || gOddGain == null || bGain == null) {
      return Triple(1f, 1f, 1f)
    }
    val gGain = 0.5f * (gEvenGain + gOddGain)
    if (!rGain.isFinite() || !gGain.isFinite() || !bGain.isFinite() ||
      rGain <= 1e-4f || gGain <= 1e-4f || bGain <= 1e-4f
    ) {
      return Triple(1f, 1f, 1f)
    }
    val invR = 1f / rGain
    val invG = 1f / gGain
    val invB = 1f / bGain
    val mean = (invR + invG + invB) / 3f
    if (!mean.isFinite() || mean <= 1e-4f) {
      return Triple(1f, 1f, 1f)
    }
    return Triple(
      (invR / mean).coerceIn(0.75f, 1.25f),
      (invG / mean).coerceIn(0.75f, 1.25f),
      (invB / mean).coerceIn(0.75f, 1.25f)
    )
  }

  /**
   * Estimates approximate scene lux from Camera2 AE metadata (`exposureSec * (iso / 100f)`) when
   * `Sensor.TYPE_LIGHT` is absent or has not reported yet. Zero pixels are inspected or stored.
   */
  fun estimateLuxFromExposure(exposureTimeNs: Long?, iso: Int?): Float? {
    if (exposureTimeNs == null || exposureTimeNs <= 0L || iso == null || iso <= 0) return null
    val exposureSec = exposureTimeNs.toDouble() / 1_000_000_000.0
    val exposureProduct = exposureSec * (iso.toDouble() / 100.0)
    if (!exposureProduct.isFinite() || exposureProduct <= 1e-9) return null
    val estimatedLux = (4.0 / exposureProduct).toFloat()
    return if (estimatedLux.isFinite()) estimatedLux.coerceIn(0f, 50_000f) else null
  }
}

@Composable
fun ArCameraPreview(
  isArActive: Boolean,
  onCameraActiveChanged: (Boolean) -> Unit,
  onCameraError: (String) -> Unit,
  modifier: Modifier = Modifier,
  onLightEstimateChanged: (Float, Float, Float, Float) -> Unit = { _, _, _, _ -> },
  onDepthSurfaceChanged: (ArDepthFrameSnapshot) -> Unit = {},
  onArPaused: () -> Unit = {}
) {
  if (!isArActive) return

  val lifecycleOwner = LocalLifecycleOwner.current
  val mainHandler = remember { Handler(Looper.getMainLooper()) }
  val currentOnActiveChanged by rememberUpdatedState(onCameraActiveChanged)
  val currentOnError by rememberUpdatedState(onCameraError)
  val currentOnLightEstimateChanged by rememberUpdatedState(onLightEstimateChanged)
  val currentOnDepthSurfaceChanged by rememberUpdatedState(onDepthSurfaceChanged)
  val currentOnArPaused by rememberUpdatedState(onArPaused)

  val cameraController = remember {
    ArCameraController(
      mainHandler = mainHandler,
      onActiveChanged = { currentOnActiveChanged(it) },
      onError = { currentOnError(it) },
      onLightEstimateChanged = { lux, r, g, b -> currentOnLightEstimateChanged(lux, r, g, b) },
      onDepthSurfaceChanged = { snap -> currentOnDepthSurfaceChanged(snap) }
    )
  }

  DisposableEffect(lifecycleOwner, isArActive) {
    val observer = LifecycleEventObserver { _, event ->
      when (event) {
        Lifecycle.Event.ON_PAUSE, Lifecycle.Event.ON_STOP -> {
          cameraController.stopCamera()
          currentOnArPaused()
        }
        Lifecycle.Event.ON_RESUME -> {
          if (isArActive) {
            cameraController.startCameraIfReady()
          }
        }
        else -> Unit
      }
    }
    lifecycleOwner.lifecycle.addObserver(observer)
    onDispose {
      lifecycleOwner.lifecycle.removeObserver(observer)
      cameraController.stopCamera()
      currentOnArPaused()
    }
  }

  AndroidView(
    modifier = modifier,
    factory = { ctx ->
      TextureView(ctx).apply {
        layoutParams = ViewGroup.LayoutParams(
          ViewGroup.LayoutParams.MATCH_PARENT,
          ViewGroup.LayoutParams.MATCH_PARENT
        )
        surfaceTextureListener = object : TextureView.SurfaceTextureListener {
          override fun onSurfaceTextureAvailable(st: SurfaceTexture, width: Int, height: Int) {
            cameraController.onSurfaceReady(ctx, st, width, height)
          }

          override fun onSurfaceTextureSizeChanged(st: SurfaceTexture, width: Int, height: Int) {
            cameraController.onSurfaceSizeChanged(width, height)
          }

          override fun onSurfaceTextureDestroyed(st: SurfaceTexture): Boolean {
            cameraController.stopCamera()
            return true
          }

          override fun onSurfaceTextureUpdated(st: SurfaceTexture) {
            // Rendered directly to GPU
          }
        }
      }
    },
    onRelease = {
      cameraController.stopCamera()
    }
  )
}

internal class ArCameraController(
  private val mainHandler: Handler,
  private val onActiveChanged: (Boolean) -> Unit,
  private val onError: (String) -> Unit,
  private val onLightEstimateChanged: (Float, Float, Float, Float) -> Unit = { _, _, _, _ -> },
  private val onDepthSurfaceChanged: (ArDepthFrameSnapshot) -> Unit = {}
) {
  private val lock = Any()
  private var context: Context? = null
  private var surfaceTexture: SurfaceTexture? = null
  private var surfaceWidth: Int = 0
  private var surfaceHeight: Int = 0

  private var cameraDevice: CameraDevice? = null
  private var captureSession: CameraCaptureSession? = null
  private var backgroundThread: HandlerThread? = null
  private var backgroundHandler: Handler? = null
  private var isOpenRequested = false
  private var isSessionActive = false
  private var openGeneration: Long = 0L

  private var sensorManager: SensorManager? = null
  private var lightSensorListener: SensorEventListener? = null
  private var gravitySensorListener: SensorEventListener? = null
  @Volatile private var lastDepthEmitElapsedMs: Long = 0L
  @Volatile private var latestSensorLux: Float = -1f
  @Volatile private var latestTintR: Float = 1f
  @Volatile private var latestTintG: Float = 1f
  @Volatile private var latestTintB: Float = 1f
  @Volatile private var lastLightEmitElapsedMs: Long = -ArLightEstimateMath.MIN_EMIT_INTERVAL_MS
  @Volatile private var lightSessionGeneration: Long = 0L

  fun onSurfaceReady(ctx: Context, st: SurfaceTexture, width: Int, height: Int) {
    synchronized(lock) {
      context = ctx.applicationContext
      surfaceTexture = st
      surfaceWidth = width
      surfaceHeight = height
    }
    startCameraIfReady()
  }

  fun onSurfaceSizeChanged(width: Int, height: Int) {
    synchronized(lock) {
      surfaceWidth = width
      surfaceHeight = height
    }
  }

  @SuppressLint("MissingPermission")
  fun startCameraIfReady() {
    synchronized(lock) {
      val ctx = context ?: return
      val st = surfaceTexture ?: return
      if (isOpenRequested || cameraDevice != null || isSessionActive) return

      if (ContextCompat.checkSelfPermission(ctx, Manifest.permission.CAMERA) != PackageManager.PERMISSION_GRANTED) {
        postError("Camera permission not granted")
        return
      }

      val cameraManager = ctx.getSystemService(Context.CAMERA_SERVICE) as? CameraManager
      if (cameraManager == null) {
        postError("Camera service unavailable")
        return
      }

      val cameraId = try {
        cameraManager.cameraIdList.firstOrNull { id ->
          val chars = cameraManager.getCameraCharacteristics(id)
          chars.get(CameraCharacteristics.LENS_FACING) == CameraCharacteristics.LENS_FACING_BACK
        } ?: cameraManager.cameraIdList.firstOrNull()
      } catch (e: Exception) {
        postError("Failed to query camera devices: ${e.message}")
        return
      }

      if (cameraId == null) {
        postError("No camera device found on device")
        return
      }

      startBackgroundThread()
      registerLightSensorLocked(ctx)
      val gen = ++openGeneration
      isOpenRequested = true

      try {
        cameraManager.openCamera(
          cameraId,
          object : CameraDevice.StateCallback() {
            override fun onOpened(camera: CameraDevice) {
              handleCameraOpened(camera, st, gen)
            }

            override fun onDisconnected(camera: CameraDevice) {
              handleCameraLifecycleFailure(
                expectedGeneration = gen,
                isActiveCamera = { cameraDevice === camera },
                closeStaleCamera = { runCatching { camera.close() } },
                errorMessage = null
              )
            }

            override fun onError(camera: CameraDevice, error: Int) {
              handleCameraLifecycleFailure(
                expectedGeneration = gen,
                isActiveCamera = { cameraDevice === camera },
                closeStaleCamera = { runCatching { camera.close() } },
                errorMessage = "Camera device error: $error"
              )
            }
          },
          backgroundHandler
        )
      } catch (e: Exception) {
        stopCamera()
        postError("Exception opening camera: ${e.message}")
      }
    }
  }

  internal fun handleCameraOpened(camera: CameraDevice, st: SurfaceTexture, expectedGeneration: Long) {
    val shouldProceed = acceptOpenedCameraOrClose(
      expectedGeneration = expectedGeneration,
      assignCamera = { cameraDevice = camera },
      closeCamera = { runCatching { camera.close() } }
    )
    if (!shouldProceed) return
    createCameraPreviewSession(camera, st, expectedGeneration)
  }

  internal fun acceptOpenedCameraOrClose(
    expectedGeneration: Long,
    assignCamera: () -> Unit,
    closeCamera: () -> Unit
  ): Boolean {
    val shouldProceed = synchronized(lock) {
      if (!isOpenRequested || expectedGeneration != openGeneration) {
        false
      } else {
        assignCamera()
        true
      }
    }
    if (!shouldProceed) {
      closeCamera()
      return false
    }
    return true
  }

  internal fun handleCameraLifecycleFailure(
    expectedGeneration: Long,
    isActiveCamera: () -> Boolean,
    closeStaleCamera: () -> Unit,
    errorMessage: String?
  ): Boolean {
    val (isCurrent, needsDirectClose) = synchronized(lock) {
      val current = expectedGeneration == openGeneration && isOpenRequested
      val directClose = !current || !isActiveCamera()
      current to directClose
    }
    if (needsDirectClose) {
      closeStaleCamera()
    }
    if (!isCurrent) {
      return false
    }
    stopCamera()
    if (errorMessage != null) {
      postError(errorMessage)
    }
    return true
  }

  internal fun acceptConfiguredSessionOrClose(
    expectedGeneration: Long,
    matchesCamera: () -> Boolean,
    assignSession: () -> Unit,
    closeSession: () -> Unit
  ): Boolean {
    val shouldStartPreview = synchronized(lock) {
      if (!isOpenRequested || expectedGeneration != openGeneration || !matchesCamera() || backgroundHandler == null) {
        false
      } else {
        assignSession()
        true
      }
    }
    if (!shouldStartPreview) {
      closeSession()
      return false
    }
    return true
  }

  internal fun handleSessionConfigureFailed(
    expectedGeneration: Long,
    matchesCamera: () -> Boolean,
    isActiveSession: () -> Boolean,
    closeStaleSession: () -> Unit
  ): Boolean {
    val (isCurrent, needsDirectClose) = synchronized(lock) {
      val current = expectedGeneration == openGeneration && isOpenRequested && matchesCamera()
      val directClose = !current || !isActiveSession()
      current to directClose
    }
    if (needsDirectClose) {
      closeStaleSession()
    }
    if (!isCurrent) {
      return false
    }
    stopCamera()
    postError("Camera preview configuration failed")
    return true
  }

  internal fun handleSessionConfigured(
    camera: CameraDevice,
    session: CameraCaptureSession,
    previewRequestBuilder: CaptureRequest.Builder?,
    handler: Handler?,
    expectedGeneration: Long
  ): Boolean {
    val shouldStartPreview = acceptConfiguredSessionOrClose(
      expectedGeneration = expectedGeneration,
      matchesCamera = { cameraDevice === camera },
      assignSession = {
        captureSession = session
        isSessionActive = true
      },
      closeSession = { runCatching { session.close() } }
    )
    if (!shouldStartPreview) return false

    if (previewRequestBuilder != null && handler != null) {
      var failedMessage: String? = null
      synchronized(lock) {
        if (!isOpenRequested || expectedGeneration != openGeneration || captureSession !== session || backgroundHandler == null) {
          return false
        }
        try {
          val lightCaptureCallback = object : CameraCaptureSession.CaptureCallback() {
            override fun onCaptureCompleted(
              session: CameraCaptureSession,
              request: CaptureRequest,
              result: TotalCaptureResult
            ) {
              val gains = result.get(CaptureResult.COLOR_CORRECTION_GAINS)
              val (r, g, b) = if (gains != null) {
                ArLightEstimateMath.computeInvertedColorTint(
                  gains.red,
                  gains.greenEven,
                  gains.greenOdd,
                  gains.blue
                )
              } else {
                Triple(1f, 1f, 1f)
              }
              latestTintR = r
              latestTintG = g
              latestTintB = b

              val sensorLux = latestSensorLux
              val effectiveLux = if (sensorLux >= 0f) {
                sensorLux
              } else {
                ArLightEstimateMath.estimateLuxFromExposure(
                  result.get(CaptureResult.SENSOR_EXPOSURE_TIME),
                  result.get(CaptureResult.SENSOR_SENSITIVITY)
                )
              }
              val luxNorm = if (effectiveLux != null) ArLightEstimateMath.normalizeLux(effectiveLux) else 0.5f
              emitLightEstimateThrottled(luxNorm, r, g, b)
            }
          }
          session.setRepeatingRequest(previewRequestBuilder.build(), lightCaptureCallback, handler)
          postActive(true)
        } catch (e: Exception) {
          failedMessage = "Failed to start camera preview request: ${e.message}"
        }
      }
      if (failedMessage != null) {
        stopCamera()
        postError(failedMessage)
        return false
      }
    }
    return true
  }

  private var previewSurface: Surface? = null

  private fun createCameraPreviewSession(camera: CameraDevice, st: SurfaceTexture, expectedGeneration: Long) {
    synchronized(lock) {
      val handler = backgroundHandler
      if (!isOpenRequested || expectedGeneration != openGeneration || cameraDevice !== camera || handler == null) {
        if (cameraDevice !== camera) {
          runCatching { camera.close() }
        }
        return
      }
      try {
        st.setDefaultBufferSize(
          if (surfaceWidth > 0) surfaceWidth else 1920,
          if (surfaceHeight > 0) surfaceHeight else 1080
        )
        runCatching { previewSurface?.release() }
        val surface = Surface(st)
        previewSurface = surface
        val previewRequestBuilder = camera.createCaptureRequest(CameraDevice.TEMPLATE_PREVIEW).apply {
          addTarget(surface)
          set(CaptureRequest.CONTROL_AF_MODE, CaptureRequest.CONTROL_AF_MODE_CONTINUOUS_PICTURE)
        }

        val sessionCallback = object : CameraCaptureSession.StateCallback() {
          override fun onConfigured(session: CameraCaptureSession) {
            handleSessionConfigured(camera, session, previewRequestBuilder, handler, expectedGeneration)
          }

          override fun onConfigureFailed(session: CameraCaptureSession) {
            handleSessionConfigureFailed(
              expectedGeneration = expectedGeneration,
              matchesCamera = { cameraDevice === camera },
              isActiveSession = { captureSession === session },
              closeStaleSession = { runCatching { session.close() } }
            )
          }
        }
        val sessionConfig = SessionConfiguration(
          SessionConfiguration.SESSION_REGULAR,
          listOf(OutputConfiguration(surface)),
          { command -> handler.post(command) },
          sessionCallback
        )
        camera.createCaptureSession(sessionConfig)
      } catch (e: Exception) {
        stopCamera()
        postError("Failed to configure capture session: ${e.message}")
      }
    }
  }

  fun stopCamera() {
    val threadToJoin: HandlerThread?
    synchronized(lock) {
      openGeneration++
      isOpenRequested = false
      isSessionActive = false
      try {
        captureSession?.stopRepeating()
        captureSession?.close()
      } catch (e: Exception) {
        // Safe disposal
      }
      captureSession = null

      try {
        cameraDevice?.close()
      } catch (e: Exception) {
        // Safe disposal
      }
      cameraDevice = null

      try {
        previewSurface?.release()
      } catch (e: Exception) {
        // Safe disposal
      }
      previewSurface = null

      // Unregister SensorEventListener strictly BEFORE stopping the background HandlerThread
      unregisterLightSensorLocked()
      lightSessionGeneration++
      latestSensorLux = -1f
      latestTintR = 1f
      latestTintG = 1f
      latestTintB = 1f
      lastLightEmitElapsedMs = -ArLightEstimateMath.MIN_EMIT_INTERVAL_MS

      threadToJoin = stopBackgroundThreadLocked()
      postActive(false)
    }
    // Join strictly OUTSIDE synchronized(lock) so any Camera2 callback waiting on lock never deadlocks for 300ms.
    joinBackgroundThreadOutsideLock(threadToJoin)
  }

  private fun registerLightSensorLocked(ctx: Context) {
    val handler = backgroundHandler ?: return
    val sm = ctx.getSystemService(Context.SENSOR_SERVICE) as? SensorManager ?: return
    unregisterLightSensorLocked()
    sensorManager = sm

    val lightSensor = sm.getDefaultSensor(Sensor.TYPE_LIGHT)
    if (lightSensor != null) {
      val listener = object : SensorEventListener {
        override fun onSensorChanged(event: SensorEvent?) {
          val rawLux = event?.values?.firstOrNull() ?: return
          if (!rawLux.isFinite() || rawLux < 0f) return
          latestSensorLux = rawLux
          emitLightEstimateThrottled(
            ArLightEstimateMath.normalizeLux(rawLux),
            latestTintR,
            latestTintG,
            latestTintB
          )
        }

        override fun onAccuracyChanged(sensor: Sensor?, accuracy: Int) = Unit
      }
      lightSensorListener = listener
      runCatching {
        sm.registerListener(listener, lightSensor, SensorManager.SENSOR_DELAY_UI, handler)
      }
    }

    // Lifecycle-bounded gravity sensor feeds live tabletop slope contact IK with zero Camera2 contention
    val gravitySensor = sm.getDefaultSensor(Sensor.TYPE_GRAVITY)
    if (gravitySensor != null) {
      val gListener = object : SensorEventListener {
        override fun onSensorChanged(event: SensorEvent?) {
          val vals = event?.values ?: return
          if (vals.size < 3) return
          val nowMs = runCatching { SystemClock.elapsedRealtime() }.getOrElse { System.currentTimeMillis() }
          if (nowMs - lastDepthEmitElapsedMs < 80L) return
          lastDepthEmitElapsedMs = nowMs
          val snap = ArDepthMath.createSurfaceSnapshotFromGravity(vals[0], vals[1], vals[2])
          val gen = lightSessionGeneration
          mainHandler.post {
            if (lightSessionGeneration == gen) {
              onDepthSurfaceChanged(snap)
            }
          }
        }

        override fun onAccuracyChanged(sensor: Sensor?, accuracy: Int) = Unit
      }
      gravitySensorListener = gListener
      runCatching {
        sm.registerListener(gListener, gravitySensor, SensorManager.SENSOR_DELAY_UI, handler)
      }
    }
  }

  private fun unregisterLightSensorLocked() {
    val listener = lightSensorListener
    val gListener = gravitySensorListener
    val sm = sensorManager
    lightSensorListener = null
    gravitySensorListener = null
    sensorManager = null
    if (listener != null && sm != null) {
      runCatching { sm.unregisterListener(listener) }
    }
    if (gListener != null && sm != null) {
      runCatching { sm.unregisterListener(gListener) }
    }
  }

  private fun emitLightEstimateThrottled(luxNorm: Float, r: Float, g: Float, b: Float) {
    val gen = lightSessionGeneration
    val nowMs = runCatching { SystemClock.elapsedRealtime() }.getOrElse { System.currentTimeMillis() }
    if (nowMs - lastLightEmitElapsedMs < ArLightEstimateMath.MIN_EMIT_INTERVAL_MS) return
    lastLightEmitElapsedMs = nowMs
    mainHandler.post {
      if (lightSessionGeneration == gen) {
        onLightEstimateChanged(luxNorm, r, g, b)
      }
    }
  }

  private fun startBackgroundThread() {
    if (backgroundThread == null) {
      backgroundThread = HandlerThread("MiyukiArCamera").apply {
        start()
        backgroundHandler = Handler(looper)
      }
    }
  }

  private fun stopBackgroundThreadLocked(): HandlerThread? {
    val thread = backgroundThread
    backgroundThread = null
    backgroundHandler = null
    thread?.quitSafely()
    return thread
  }

  private fun joinBackgroundThreadOutsideLock(thread: HandlerThread?) {
    if (thread != null && Thread.currentThread() !== thread) {
      try {
        thread.join(300L)
      } catch (e: InterruptedException) {
        Thread.currentThread().interrupt()
      }
    }
  }

  internal fun isOpenRequestedForTest(): Boolean = synchronized(lock) { isOpenRequested }
  internal fun beginOpenRequestForTest(): Long = synchronized(lock) {
    isOpenRequested = true
    ++openGeneration
  }
  internal fun runUnderLockForTest(action: () -> Unit) = synchronized(lock) { action() }
  internal fun setBackgroundThreadForTest(thread: HandlerThread?) {
    synchronized(lock) { backgroundThread = thread }
  }

  private fun postActive(active: Boolean) {
    mainHandler.post { onActiveChanged(active) }
  }

  private fun postError(msg: String) {
    mainHandler.post {
      onActiveChanged(false)
      onError(msg)
    }
  }
}

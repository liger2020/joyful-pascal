package com.joyfulpascal.companion.camera

import android.Manifest
import android.annotation.SuppressLint
import android.content.Context
import android.content.pm.PackageManager
import android.graphics.ImageFormat
import android.hardware.camera2.CameraCaptureSession
import android.hardware.camera2.CameraCharacteristics
import android.hardware.camera2.CameraDevice
import android.hardware.camera2.CameraManager
import android.hardware.camera2.CaptureRequest
import android.hardware.camera2.params.OutputConfiguration
import android.hardware.camera2.params.SessionConfiguration
import android.hardware.camera2.params.StreamConfigurationMap
import android.media.ImageReader
import android.os.Handler
import android.os.HandlerThread
import android.os.Looper
import android.os.SystemClock
import java.nio.ByteBuffer
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.ui.platform.LocalContext
import androidx.core.content.ContextCompat
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import androidx.lifecycle.LifecycleOwner
import androidx.lifecycle.compose.LocalLifecycleOwner

/**
 * Abstract Camera2 session backend for deterministic JVM lifecycle teardown and mutual-exclusion testing.
 */
interface GestureMirrorCameraBackend {
  fun start(
    onLumaFrame: (luma: ByteArray, width: Int, height: Int, timestampMs: Long) -> Unit,
    onActiveChanged: (Boolean) -> Unit,
    onError: (String) -> Unit
  ): Boolean

  fun stopSynchronously()
  val isSessionOpen: Boolean
}

/**
 * Pure JVM-testable RAM-only Camera2 Y-plane luma size selector and upright-rotation downsampler.
 * Ensures Pixel front-camera sensors mounted at 270/90 degrees produce upright portrait 160x120 luma
 * buffers so horizontal Wave and vertical Nod are never swapped 90 degrees on real devices.
 */
object GestureMirrorLumaExtractor {
  fun chooseOptimalLumaSize(
    supportedSizes: List<Pair<Int, Int>>,
    targetW: Int = GestureMirrorAnalyzer.FRAME_WIDTH,
    targetH: Int = GestureMirrorAnalyzer.FRAME_HEIGHT
  ): Pair<Int, Int> {
    if (supportedSizes.isEmpty()) return targetW to targetH
    supportedSizes.firstOrNull { it.first == targetW && it.second == targetH }?.let { return it }
    val covering = supportedSizes.filter { it.first >= targetW && it.second >= targetH }
    if (covering.isNotEmpty()) {
      return covering.minBy { it.first.toLong() * it.second.toLong() }
    }
    return supportedSizes.maxBy { it.first.toLong() * it.second.toLong() }
  }

  /**
   * Downsamples and rotates a raw Camera2 Y-plane ByteBuffer strictly in RAM into an upright
   * `destW x destH` luma ByteArray (respecting rowStride, pixelStride, and SENSOR_ORIENTATION).
   */
  fun extractRotatedYPlane(
    buf: ByteBuffer,
    srcW: Int,
    srcH: Int,
    rowStride: Int,
    pixelStride: Int,
    sensorOrientationDeg: Int,
    destW: Int = GestureMirrorAnalyzer.FRAME_WIDTH,
    destH: Int = GestureMirrorAnalyzer.FRAME_HEIGHT,
    dest: ByteArray
  ): Boolean {
    if (srcW <= 0 || srcH <= 0 || rowStride <= 0 || pixelStride <= 0) return false
    if (destW <= 0 || destH <= 0 || dest.size < destW * destH) return false
    val rot = ((sensorOrientationDeg % 360) + 360) % 360

    if (rot == 0 && srcW == destW && srcH == destH && pixelStride == 1 && rowStride == destW && buf.remaining() >= destW * destH) {
      val savedPos = buf.position()
      buf.rewind()
      buf.get(dest, 0, destW * destH)
      buf.position(savedPos)
      return true
    }

    val cap = buf.capacity()
    for (y in 0 until destH) {
      val dstRow = y * destW
      for (x in 0 until destW) {
        val srcX: Int
        val srcY: Int
        when (rot) {
          90 -> {
            srcX = ((y * srcW) / destH).coerceIn(0, srcW - 1)
            srcY = (((destW - 1 - x) * srcH) / destW).coerceIn(0, srcH - 1)
          }
          180 -> {
            srcX = (((destW - 1 - x) * srcW) / destW).coerceIn(0, srcW - 1)
            srcY = (((destH - 1 - y) * srcH) / destH).coerceIn(0, srcH - 1)
          }
          270 -> {
            srcX = (((destH - 1 - y) * srcW) / destH).coerceIn(0, srcW - 1)
            srcY = ((x * srcH) / destW).coerceIn(0, srcH - 1)
          }
          else -> {
            srcX = ((x * srcW) / destW).coerceIn(0, srcW - 1)
            srcY = ((y * srcH) / destH).coerceIn(0, srcH - 1)
          }
        }
        val srcIdx = srcY * rowStride + srcX * pixelStride
        dest[dstRow + x] = if (srcIdx in 0 until cap) buf.get(srcIdx) else 0
      }
    }
    return true
  }
}

/**
 * Privacy-Hardened Camera2 front-camera Y-plane luma capture backend.
 *
 * Strict Privacy Guarantees:
 * 1. Strictly opt-in (never opened automatically).
 * 2. Low-resolution 160x120 YUV_420_888 ImageReader (maxImages = 2); ONLY plane 0 (Y luma)
 *    is copied into a single pre-allocated RAM buffer inside `image.use { ... }` and immediately closed.
 * 3. Zero disk I/O, zero network calls, zero Bitmap allocation or persistence.
 * 4. Synchronous teardown of CameraCaptureSession, CameraDevice, and ImageReader BEFORE stopping HandlerThread.
 */
class AndroidFrontCameraGestureBackend(
  private val appContext: Context,
  private val mainHandler: Handler = Handler(Looper.getMainLooper())
) : GestureMirrorCameraBackend {

  companion object {
    const val CAPTURE_WIDTH: Int = GestureMirrorAnalyzer.FRAME_WIDTH
    const val CAPTURE_HEIGHT: Int = GestureMirrorAnalyzer.FRAME_HEIGHT
    const val IMAGE_READER_MAX_IMAGES: Int = 2
    private const val MIN_ANALYSIS_INTERVAL_MS: Long = 60L
    private const val CAMERA_IN_USE_RETRY_DELAY_MS: Long = 180L
  }

  private val lock = Any()
  private val lumaLock = Any()
  private val lumaScratch = ByteArray(CAPTURE_WIDTH * CAPTURE_HEIGHT)
  private var cameraDevice: CameraDevice? = null
  private var captureSession: CameraCaptureSession? = null
  private var imageReader: ImageReader? = null
  private var backgroundThread: HandlerThread? = null
  private var backgroundHandler: Handler? = null
  private var sensorOrientationDeg: Int = 270
  private var retriedCameraInUse: Boolean = false
  @Volatile private var lastAnalyzedMs: Long = Long.MIN_VALUE
  @Volatile private var openFlag: Boolean = false

  override val isSessionOpen: Boolean
    get() = openFlag

  @SuppressLint("MissingPermission")
  override fun start(
    onLumaFrame: (ByteArray, Int, Int, Long) -> Unit,
    onActiveChanged: (Boolean) -> Unit,
    onError: (String) -> Unit
  ): Boolean {
    synchronized(lock) {
      if (cameraDevice != null || openFlag) return true

      if (ContextCompat.checkSelfPermission(appContext, Manifest.permission.CAMERA) != PackageManager.PERMISSION_GRANTED) {
        mainHandler.post {
          onActiveChanged(false)
          onError("Camera permission required for Front-Camera Gesture Mirror.")
        }
        return false
      }

      val cameraManager = appContext.getSystemService(Context.CAMERA_SERVICE) as? CameraManager
      if (cameraManager == null) {
        mainHandler.post {
          onActiveChanged(false)
          onError("Camera service unavailable.")
        }
        return false
      }

      val frontCameraId = try {
        cameraManager.cameraIdList.firstOrNull { id ->
          val chars = cameraManager.getCameraCharacteristics(id)
          chars.get(CameraCharacteristics.LENS_FACING) == CameraCharacteristics.LENS_FACING_FRONT
        }
      } catch (e: Exception) {
        mainHandler.post {
          onActiveChanged(false)
          onError("Failed to query front camera: ${e.message}")
        }
        return false
      }

      if (frontCameraId == null) {
        mainHandler.post {
          onActiveChanged(false)
          onError("No front camera available on this device.")
        }
        return false
      }

      val frontCameraChars = runCatching { cameraManager.getCameraCharacteristics(frontCameraId) }.getOrNull()
      sensorOrientationDeg = frontCameraChars?.get(CameraCharacteristics.SENSOR_ORIENTATION) ?: 270
      val supportedYuvSizes = runCatching {
        val map: StreamConfigurationMap? = frontCameraChars?.get(CameraCharacteristics.SCALER_STREAM_CONFIGURATION_MAP)
        map?.getOutputSizes(ImageFormat.YUV_420_888)?.map { it.width to it.height }.orEmpty()
      }.getOrDefault(emptyList())
      val (readerW, readerH) = GestureMirrorLumaExtractor.chooseOptimalLumaSize(
        supportedYuvSizes,
        targetW = CAPTURE_WIDTH,
        targetH = CAPTURE_HEIGHT
      )

      startBackgroundThreadLocked()
      val bgHandler = backgroundHandler ?: return false
      lastAnalyzedMs = Long.MIN_VALUE
      retriedCameraInUse = false

      val reader = ImageReader.newInstance(
        readerW,
        readerH,
        ImageFormat.YUV_420_888,
        IMAGE_READER_MAX_IMAGES
      )
      reader.setOnImageAvailableListener({ r ->
        val acquired = runCatching { r.acquireLatestImage() }.getOrNull() ?: return@setOnImageAvailableListener
        acquired.use { img ->
          if (!openFlag) return@use
          val nowMs = runCatching { SystemClock.elapsedRealtime() }.getOrElse { System.currentTimeMillis() }
          if (lastAnalyzedMs != Long.MIN_VALUE && (nowMs - lastAnalyzedMs) < MIN_ANALYSIS_INTERVAL_MS) {
            return@use
          }
          lastAnalyzedMs = nowMs
          synchronized(lumaLock) {
            if (!openFlag) return@use
            if (extractYPlaneToScratch(img, lumaScratch)) {
              onLumaFrame(lumaScratch, CAPTURE_WIDTH, CAPTURE_HEIGHT, nowMs)
            }
          }
        }
      }, bgHandler)
      imageReader = reader
      openFlag = true

      return openFrontCameraLocked(cameraManager, frontCameraId, reader, bgHandler, onActiveChanged, onError)
    }
  }

  @SuppressLint("MissingPermission")
  private fun openFrontCameraLocked(
    cameraManager: CameraManager,
    frontCameraId: String,
    reader: ImageReader,
    bgHandler: Handler,
    onActiveChanged: (Boolean) -> Unit,
    onError: (String) -> Unit
  ): Boolean {
    try {
      cameraManager.openCamera(
        frontCameraId,
        object : CameraDevice.StateCallback() {
          override fun onOpened(camera: CameraDevice) {
            synchronized(lock) {
              if (!openFlag) {
                runCatching { camera.close() }
                return
              }
              cameraDevice = camera
              createLumaSessionLocked(camera, reader, bgHandler, onActiveChanged, onError)
            }
          }

          override fun onDisconnected(camera: CameraDevice) {
            stopSynchronously()
            mainHandler.post { onActiveChanged(false) }
          }

          override fun onError(camera: CameraDevice, error: Int) {
            val isTransientBusy = (
              error == CameraDevice.StateCallback.ERROR_CAMERA_IN_USE ||
                error == CameraDevice.StateCallback.ERROR_MAX_CAMERAS_IN_USE
              )
            val shouldRetry = synchronized(lock) {
              if (openFlag && isTransientBusy && !retriedCameraInUse) {
                retriedCameraInUse = true
                runCatching { camera.close() }
                cameraDevice = null
                true
              } else {
                false
              }
            }
            if (shouldRetry) {
              bgHandler.postDelayed({
                synchronized(lock) {
                  if (!openFlag || imageReader !== reader) return@postDelayed
                  openFrontCameraLocked(cameraManager, frontCameraId, reader, bgHandler, onActiveChanged, onError)
                }
              }, CAMERA_IN_USE_RETRY_DELAY_MS)
              return
            }
            stopSynchronously()
            mainHandler.post {
              onActiveChanged(false)
              onError("Front camera error: $error")
            }
          }
        },
        bgHandler
      )
      return true
    } catch (e: Exception) {
      stopSynchronously()
      mainHandler.post {
        onActiveChanged(false)
        onError("Failed to open front camera: ${e.message}")
      }
      return false
    }
  }

  private fun createLumaSessionLocked(
    camera: CameraDevice,
    reader: ImageReader,
    bgHandler: Handler,
    onActiveChanged: (Boolean) -> Unit,
    onError: (String) -> Unit
  ) {
    try {
      val surface = reader.surface
      val requestBuilder = camera.createCaptureRequest(CameraDevice.TEMPLATE_PREVIEW).apply {
        addTarget(surface)
        set(CaptureRequest.CONTROL_AF_MODE, CaptureRequest.CONTROL_AF_MODE_CONTINUOUS_VIDEO)
        set(CaptureRequest.CONTROL_AE_MODE, CaptureRequest.CONTROL_AE_MODE_ON)
      }
      val sessionCallback = object : CameraCaptureSession.StateCallback() {
        override fun onConfigured(session: CameraCaptureSession) {
          var configError: Exception? = null
          synchronized(lock) {
            if (!openFlag || cameraDevice == null) {
              runCatching { session.close() }
              return
            }
            captureSession = session
            try {
              session.setRepeatingRequest(requestBuilder.build(), null, bgHandler)
              mainHandler.post { onActiveChanged(true) }
            } catch (e: Exception) {
              configError = e
            }
          }
          val err = configError
          if (err != null) {
            stopSynchronously()
            mainHandler.post {
              onActiveChanged(false)
              onError("Failed to start gesture mirror capture: ${err.message}")
            }
          }
        }

        override fun onConfigureFailed(session: CameraCaptureSession) {
          stopSynchronously()
          mainHandler.post {
            onActiveChanged(false)
            onError("Front camera gesture mirror configuration failed.")
          }
        }
      }
      val sessionConfig = SessionConfiguration(
        SessionConfiguration.SESSION_REGULAR,
        listOf(OutputConfiguration(surface)),
        { command -> bgHandler.post(command) },
        sessionCallback
      )
      camera.createCaptureSession(sessionConfig)
    } catch (e: Exception) {
      stopSynchronously()
      mainHandler.post {
        onActiveChanged(false)
        onError("Failed to configure front camera session: ${e.message}")
      }
    }
  }

  override fun stopSynchronously() {
    val threadToJoin: HandlerThread?
    synchronized(lock) {
      openFlag = false
      runCatching { captureSession?.stopRepeating() }
      runCatching { captureSession?.close() }
      captureSession = null

      runCatching { cameraDevice?.close() }
      cameraDevice = null

      runCatching { imageReader?.setOnImageAvailableListener(null, null) }
      runCatching { imageReader?.close() }
      imageReader = null

      lastAnalyzedMs = Long.MIN_VALUE

      // Stop background HandlerThread strictly AFTER closing Camera2 resources; join OUTSIDE synchronized(lock).
      threadToJoin = stopBackgroundThreadLocked()
    }
    // Join strictly OUTSIDE synchronized(lock) so Camera2 callbacks waiting on lock never deadlock for 300ms.
    joinBackgroundThreadOutsideLock(threadToJoin)
    // Wipe in-RAM scratch buffer after join completes and under lumaLock so no frame bytes persist or race.
    synchronized(lumaLock) {
      if (!openFlag) {
        lumaScratch.fill(0)
      }
    }
  }

  private fun extractYPlaneToScratch(image: android.media.Image, dest: ByteArray): Boolean {
    val planes = image.planes
    if (planes.isEmpty()) return false
    val yPlane = planes[0]
    val buf = yPlane.buffer ?: return false
    return GestureMirrorLumaExtractor.extractRotatedYPlane(
      buf = buf,
      srcW = image.width,
      srcH = image.height,
      rowStride = yPlane.rowStride,
      pixelStride = yPlane.pixelStride,
      sensorOrientationDeg = sensorOrientationDeg,
      destW = CAPTURE_WIDTH,
      destH = CAPTURE_HEIGHT,
      dest = dest
    )
  }

  private fun startBackgroundThreadLocked() {
    if (backgroundThread == null) {
      backgroundThread = HandlerThread("MiyukiGestureMirror").apply {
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
    // Never self-join when Camera2 error/disconnect callbacks invoke stopSynchronously() on bgHandler
    if (thread != null && Thread.currentThread() !== thread) {
      try {
        thread.join(300L)
      } catch (_: InterruptedException) {
        Thread.currentThread().interrupt()
      }
    }
  }

  internal fun runUnderLockForTest(action: () -> Unit) = synchronized(lock) { action() }
  internal fun setBackgroundThreadForTest(thread: HandlerThread?) {
    synchronized(lock) { backgroundThread = thread }
  }
  internal fun fillLumaScratchForTest(value: Byte) {
    synchronized(lumaLock) { lumaScratch.fill(value) }
  }
  internal fun isLumaScratchZeroedForTest(): Boolean =
    synchronized(lumaLock) { lumaScratch.all { it == 0.toByte() } }
}

/**
 * Lifecycle-bounded orchestrator for the strictly opt-in Front-Camera Gesture Mirror.
 * Enforces:
 * - Default OFF (never starts until [updateState] explicitly enables it in foreground).
 * - Immediate synchronous teardown on `ON_PAUSE` / `ON_STOP` / `ON_DESTROY`.
 * - Strict mutual exclusion with rear AR Desk camera (`isArDeskActive == true` stops immediately).
 * - Severe thermal auto-pause (`isSevereThermal == true` stops immediately).
 */
class OnDeviceGestureMirrorController(
  private val backend: GestureMirrorCameraBackend,
  private val analyzer: GestureMirrorAnalyzer = GestureMirrorAnalyzer(),
  private val onGestureDetected: (GestureMirrorDetection) -> Unit,
  private val onActiveChanged: (Boolean) -> Unit = {},
  private val onError: (String) -> Unit = {},
  private val onLivePoseFrame: ((String) -> Unit)? = null,
  private val onLivePoseSample: ((LiveMirrorPoseSample) -> Unit)? = null
) : LifecycleEventObserver {

  private val lock = Any()
  @Volatile private var userOptedIn: Boolean = false
  @Volatile private var livePracticeMirrorOptedIn: Boolean = false
  @Volatile private var coachSampleOptedIn: Boolean = false
  @Volatile private var isArDeskActive: Boolean = false
  @Volatile private var isSevereThermal: Boolean = false
  @Volatile private var isResumed: Boolean = false
  @Volatile var isRunning: Boolean = false
    private set

  fun updateState(
    userOptedIn: Boolean,
    isArDeskActive: Boolean,
    isSevereThermal: Boolean,
    livePracticeMirrorOptedIn: Boolean = false,
    coachSampleOptedIn: Boolean = false
  ) {
    synchronized(lock) {
      this.userOptedIn = userOptedIn
      this.livePracticeMirrorOptedIn = livePracticeMirrorOptedIn
      this.coachSampleOptedIn = coachSampleOptedIn
      this.isArDeskActive = isArDeskActive
      this.isSevereThermal = isSevereThermal
    }
    reconcile()
  }

  override fun onStateChanged(source: LifecycleOwner, event: Lifecycle.Event) {
    when (event) {
      Lifecycle.Event.ON_RESUME -> {
        synchronized(lock) { isResumed = true }
        reconcile()
      }
      Lifecycle.Event.ON_PAUSE,
      Lifecycle.Event.ON_STOP,
      Lifecycle.Event.ON_DESTROY -> {
        synchronized(lock) { isResumed = false }
        stopSynchronously()
      }
      else -> Unit
    }
  }

  private fun reconcile() {
    val shouldRun = synchronized(lock) {
      (userOptedIn || livePracticeMirrorOptedIn || coachSampleOptedIn) && !isArDeskActive && !isSevereThermal && isResumed
    }
    if (shouldRun) {
      startIfNeeded()
    } else {
      stopSynchronously()
    }
  }

  private fun startIfNeeded() {
    synchronized(lock) {
      if (isRunning) return
      analyzer.reset()
      val started = backend.start(
        onLumaFrame = { luma, w, h, ts ->
          val (detection, liveSample, emitLiveJson) = synchronized(lock) {
            if (!isRunning) {
              Triple(null, null, false)
            } else {
              val det = if (userOptedIn) analyzer.analyzeLumaFrame(luma, w, h, ts) else null
              val needSample = (livePracticeMirrorOptedIn && onLivePoseFrame != null) ||
                (coachSampleOptedIn && onLivePoseSample != null)
              val sample = if (needSample) {
                analyzer.analyzeLivePracticeMirrorFrame(luma, w, h, ts)
              } else {
                null
              }
              Triple(det, sample, livePracticeMirrorOptedIn && onLivePoseFrame != null)
            }
          }
          if (detection != null) {
            onGestureDetected(detection)
          }
          if (liveSample != null) {
            if (coachSampleOptedIn && onLivePoseSample != null) {
              onLivePoseSample.invoke(liveSample)
            }
            if (emitLiveJson) {
              onLivePoseFrame?.invoke(liveSample.toLivePoseJson())
            }
          }
        },
        onActiveChanged = { active ->
          onActiveChanged(active)
        },
        onError = { msg ->
          synchronized(lock) { isRunning = false }
          onError(msg)
        }
      )
      isRunning = started
    }
  }

  /**
   * Immediately and synchronously closes CameraCaptureSession, CameraDevice, and ImageReader,
   * wipes in-RAM luma scratch memory, and resets analyzer state.
   */
  fun stopSynchronously() {
    val wasRunning = synchronized(lock) {
      val prev = isRunning || backend.isSessionOpen
      isRunning = false
      prev
    }
    backend.stopSynchronously()
    synchronized(lock) {
      if (!isRunning) {
        analyzer.reset()
      }
    }
    if (wasRunning) {
      onActiveChanged(false)
    }
  }
}

@Composable
fun FrontCameraGestureMirrorEffect(
  enabled: Boolean,
  isArDeskActive: Boolean,
  isSevereThermal: Boolean,
  onGestureDetected: (GestureMirrorDetection) -> Unit,
  onActiveChanged: (Boolean) -> Unit,
  onError: (String) -> Unit,
  livePracticeMirrorEnabled: Boolean = false,
  onLivePoseFrame: ((String) -> Unit)? = null,
  coachSampleEnabled: Boolean = false,
  onLivePoseSample: ((LiveMirrorPoseSample) -> Unit)? = null
) {
  val context = LocalContext.current
  val lifecycleOwner = LocalLifecycleOwner.current
  val currentOnGesture by rememberUpdatedState(onGestureDetected)
  val currentOnActive by rememberUpdatedState(onActiveChanged)
  val currentOnError by rememberUpdatedState(onError)
  val currentOnLivePose by rememberUpdatedState(onLivePoseFrame)
  val currentOnLiveSample by rememberUpdatedState(onLivePoseSample)

  val controller = remember(context) {
    OnDeviceGestureMirrorController(
      backend = AndroidFrontCameraGestureBackend(context.applicationContext),
      onGestureDetected = { currentOnGesture(it) },
      onActiveChanged = { currentOnActive(it) },
      onError = { currentOnError(it) },
      onLivePoseFrame = { json -> currentOnLivePose?.invoke(json) },
      onLivePoseSample = { sample -> currentOnLiveSample?.invoke(sample) }
    )
  }

  LaunchedEffect(controller, enabled, livePracticeMirrorEnabled, coachSampleEnabled, isArDeskActive, isSevereThermal) {
    controller.updateState(
      userOptedIn = enabled,
      isArDeskActive = isArDeskActive,
      isSevereThermal = isSevereThermal,
      livePracticeMirrorOptedIn = livePracticeMirrorEnabled,
      coachSampleOptedIn = coachSampleEnabled
    )
  }

  DisposableEffect(lifecycleOwner, controller) {
    lifecycleOwner.lifecycle.addObserver(controller)
    if (lifecycleOwner.lifecycle.currentState.isAtLeast(Lifecycle.State.RESUMED)) {
      controller.onStateChanged(lifecycleOwner, Lifecycle.Event.ON_RESUME)
    }
    onDispose {
      lifecycleOwner.lifecycle.removeObserver(controller)
      controller.stopSynchronously()
    }
  }
}

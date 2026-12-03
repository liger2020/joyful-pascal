package com.joyfulpascal.companion.ui.components

import android.Manifest
import android.annotation.SuppressLint
import android.content.Context
import android.content.pm.PackageManager
import android.graphics.SurfaceTexture
import android.hardware.camera2.CameraCaptureSession
import android.hardware.camera2.CameraCharacteristics
import android.hardware.camera2.CameraDevice
import android.hardware.camera2.CameraManager
import android.hardware.camera2.CaptureRequest
import android.os.Handler
import android.os.HandlerThread
import android.os.Looper
import android.util.Size
import android.view.Surface
import android.view.TextureView
import android.view.ViewGroup
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import androidx.compose.ui.viewinterop.AndroidView
import androidx.core.content.ContextCompat
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import androidx.lifecycle.compose.LocalLifecycleOwner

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
@Composable
fun ArCameraPreview(
  isArActive: Boolean,
  onCameraActiveChanged: (Boolean) -> Unit,
  onCameraError: (String) -> Unit,
  modifier: Modifier = Modifier
) {
  if (!isArActive) return

  val lifecycleOwner = LocalLifecycleOwner.current
  val mainHandler = remember { Handler(Looper.getMainLooper()) }

  val cameraController = remember {
    ArCameraController(
      mainHandler = mainHandler,
      onActiveChanged = onCameraActiveChanged,
      onError = onCameraError
    )
  }

  DisposableEffect(lifecycleOwner, isArActive) {
    val observer = LifecycleEventObserver { _, event ->
      when (event) {
        Lifecycle.Event.ON_PAUSE, Lifecycle.Event.ON_STOP -> {
          cameraController.stopCamera()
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
  private val onError: (String) -> Unit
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
  private var isSessionActive = false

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
      if (cameraDevice != null || isSessionActive) return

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

      try {
        cameraManager.openCamera(
          cameraId,
          object : CameraDevice.StateCallback() {
            override fun onOpened(camera: CameraDevice) {
              synchronized(lock) {
                cameraDevice = camera
              }
              createCameraPreviewSession(camera, st)
            }

            override fun onDisconnected(camera: CameraDevice) {
              stopCamera()
            }

            override fun onError(camera: CameraDevice, error: Int) {
              stopCamera()
              postError("Camera device error: $error")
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

  private fun createCameraPreviewSession(camera: CameraDevice, st: SurfaceTexture) {
    synchronized(lock) {
      val handler = backgroundHandler ?: return
      try {
        st.setDefaultBufferSize(
          if (surfaceWidth > 0) surfaceWidth else 1920,
          if (surfaceHeight > 0) surfaceHeight else 1080
        )
        val surface = Surface(st)
        val previewRequestBuilder = camera.createCaptureRequest(CameraDevice.TEMPLATE_PREVIEW).apply {
          addTarget(surface)
          set(CaptureRequest.CONTROL_AF_MODE, CaptureRequest.CONTROL_AF_MODE_CONTINUOUS_PICTURE)
        }

        camera.createCaptureSession(
          listOf(surface),
          object : CameraCaptureSession.StateCallback() {
            override fun onConfigured(session: CameraCaptureSession) {
              synchronized(lock) {
                if (cameraDevice == null) return
                captureSession = session
                isSessionActive = true
                try {
                  session.setRepeatingRequest(previewRequestBuilder.build(), null, handler)
                  postActive(true)
                } catch (e: Exception) {
                  postError("Failed to start camera preview request: ${e.message}")
                }
              }
            }

            override fun onConfigureFailed(session: CameraCaptureSession) {
              stopCamera()
              postError("Camera preview configuration failed")
            }
          },
          handler
        )
      } catch (e: Exception) {
        stopCamera()
        postError("Failed to configure capture session: ${e.message}")
      }
    }
  }

  fun stopCamera() {
    synchronized(lock) {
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

      stopBackgroundThread()
      postActive(false)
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

  private fun stopBackgroundThread() {
    backgroundThread?.quitSafely()
    try {
      backgroundThread?.join(300L)
    } catch (e: InterruptedException) {
      Thread.currentThread().interrupt()
    }
    backgroundThread = null
    backgroundHandler = null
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

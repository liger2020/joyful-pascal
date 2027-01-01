package com.joyfulpascal.companion.ui.components

import android.annotation.SuppressLint
import android.os.Handler
import android.os.Looper
import android.view.ViewGroup
import android.webkit.JavascriptInterface
import android.webkit.RenderProcessGoneDetail
import android.webkit.WebResourceRequest
import android.webkit.WebResourceResponse
import android.webkit.WebSettings
import android.webkit.WebView
import android.webkit.WebViewClient
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.viewinterop.AndroidView
import androidx.core.graphics.toColorInt
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.webkit.WebViewAssetLoader
import com.joyfulpascal.companion.data.ModelStats
import java.io.ByteArrayInputStream
import java.io.File
import kotlinx.serialization.json.Json

internal class MiyukiAndroidBridge(
  private val mainHandler: Handler,
  private val json: Json,
  private val controller: VrmViewportController,
  private val onModelLoaded: (ModelStats) -> Unit,
  private val onModelError: (String) -> Unit,
  private val onAvatarTouched: (String) -> Unit,
  private val onVrmaDanceStateChanged: (String) -> Unit = {},
  private val onVrmaDanceError: (String) -> Unit = {},
  private val onSnapshotCaptured: (String) -> Unit = {},
  private val onDeskMemorySlotTapped: (String) -> Unit = {}
) {
  @JavascriptInterface
  @JvmOverloads
  fun onBridgeReady(@Suppress("UNUSED_PARAMETER") payload: String = "") {
    if (payload.length > MiyukiBridgeScriptBuilder.MAX_BRIDGE_CALLBACK_CHARS) return
    mainHandler.post { controller.onPageReady() }
  }

  @JavascriptInterface
  fun onModelLoaded(payloadJson: String) {
    if (payloadJson.length > MiyukiBridgeScriptBuilder.MAX_BRIDGE_CALLBACK_CHARS) return
    runCatching {
      val stats = json.decodeFromString<ModelStats>(payloadJson)
      mainHandler.post { onModelLoaded(stats) }
    }
  }

  @JavascriptInterface
  fun onModelError(errorMsg: String) {
    val bounded = errorMsg.take(MiyukiBridgeScriptBuilder.MAX_BRIDGE_CALLBACK_CHARS)
    mainHandler.post { onModelError(bounded) }
  }

  @JavascriptInterface
  fun onAvatarTouched(zone: String) {
    if (zone.length > MiyukiBridgeScriptBuilder.MAX_BRIDGE_CALLBACK_CHARS) return
    mainHandler.post { onAvatarTouched(zone) }
  }

  @JavascriptInterface
  fun touchZone(payloadJson: String) {
    if (payloadJson.length > MiyukiBridgeScriptBuilder.MAX_BRIDGE_CALLBACK_CHARS) return
    val cleanZone = MiyukiBridgeScriptBuilder.extractTouchZoneFromPayload(payloadJson)
    mainHandler.post { onAvatarTouched(cleanZone) }
  }

  @JavascriptInterface
  @JvmOverloads
  fun onArWalkStateChanged(payloadJson: String = "") {
    if (payloadJson.length > MiyukiBridgeScriptBuilder.MAX_BRIDGE_CALLBACK_CHARS) return
    mainHandler.post { controller.notifyArWalkStateChanged(payloadJson) }
  }

  @JavascriptInterface
  @JvmOverloads
  fun onVrmaDanceStateChanged(payloadJson: String = "") {
    if (payloadJson.length > MiyukiBridgeScriptBuilder.MAX_BRIDGE_CALLBACK_CHARS) return
    mainHandler.post {
      controller.notifyVrmaDanceStateChanged(payloadJson)
      onVrmaDanceStateChanged(payloadJson)
    }
  }

  @JavascriptInterface
  @JvmOverloads
  fun onVrmaDanceError(errorMsg: String = "") {
    val bounded = errorMsg.take(MiyukiBridgeScriptBuilder.MAX_BRIDGE_CALLBACK_CHARS)
    mainHandler.post {
      controller.notifyVrmaDanceError(bounded)
      onVrmaDanceError(bounded)
    }
  }

  @JavascriptInterface
  @JvmOverloads
  fun onSnapshotCaptured(payloadJson: String = "") {
    if (payloadJson.length > MiyukiBridgeScriptBuilder.MAX_BRIDGE_SNAPSHOT_CHARS) {
      mainHandler.post {
        controller.notifySnapshotCaptured("")
      }
      return
    }
    mainHandler.post {
      controller.notifySnapshotCaptured(payloadJson)
      onSnapshotCaptured(payloadJson)
    }
  }

  @JavascriptInterface
  @JvmOverloads
  fun onDeskMemorySlotTapped(slotKind: String = "") {
    if (slotKind.length > MiyukiBridgeScriptBuilder.MAX_BRIDGE_CALLBACK_CHARS) return
    val clean = MiyukiBridgeScriptBuilder.normalizeDeskMemorySlotKind(slotKind) ?: return
    mainHandler.post {
      controller.notifyDeskMemorySlotTapped(clean)
      onDeskMemorySlotTapped(clean)
    }
  }
}

@SuppressLint("SetJavaScriptEnabled")
@Composable
fun VrmWebViewViewport(
  controller: VrmViewportController,
  onModelLoaded: (ModelStats) -> Unit,
  onModelError: (String) -> Unit,
  onAvatarTouched: (String) -> Unit,
  modifier: Modifier = Modifier,
  isTransparent: Boolean = false,
  onVrmaDanceStateChanged: (String) -> Unit = {},
  onVrmaDanceError: (String) -> Unit = {},
  onSnapshotCaptured: (String) -> Unit = {},
  onDeskMemorySlotTapped: (String) -> Unit = {}
) {
  val json = remember { Json { ignoreUnknownKeys = true } }
  val mainHandler = remember { Handler(Looper.getMainLooper()) }
  var webViewRebuildKey by remember { mutableIntStateOf(0) }

  val currentOnModelLoaded by rememberUpdatedState(onModelLoaded)
  val currentOnModelError by rememberUpdatedState(onModelError)
  val currentOnAvatarTouched by rememberUpdatedState(onAvatarTouched)
  val currentOnVrmaDanceStateChanged by rememberUpdatedState(onVrmaDanceStateChanged)
  val currentOnVrmaDanceError by rememberUpdatedState(onVrmaDanceError)
  val currentOnSnapshotCaptured by rememberUpdatedState(onSnapshotCaptured)
  val currentOnDeskMemorySlotTapped by rememberUpdatedState(onDeskMemorySlotTapped)

  val lifecycleOwner = LocalLifecycleOwner.current
  DisposableEffect(lifecycleOwner, controller) {
    val observer = LifecycleEventObserver { _, event ->
      when (event) {
        Lifecycle.Event.ON_RESUME -> controller.webView?.onResume()
        Lifecycle.Event.ON_PAUSE -> {
          controller.stopGroupDance()
          controller.notifyGroupDanceCleared()
          controller.setSoloPracticeDance(false)
          controller.notifyViewportPaused()
          controller.webView?.onPause()
        }
        else -> Unit
      }
    }
    lifecycleOwner.lifecycle.addObserver(observer)
    onDispose {
      lifecycleOwner.lifecycle.removeObserver(observer)
    }
  }

  key(webViewRebuildKey) {
    AndroidView(
      modifier = modifier,
      factory = { context ->
        val customModelsDir = File(context.filesDir, "custom_models").apply { mkdirs() }
        val customDancesDir = File(context.filesDir, "custom_dances").apply { mkdirs() }
        val customSplatsDir = File(context.filesDir, "custom_splats").apply { mkdirs() }
        val customAccessoriesDir = File(context.filesDir, "custom_accessories").apply { mkdirs() }
        val assetLoader = WebViewAssetLoader.Builder()
          .addPathHandler("/assets/", WebViewAssetLoader.AssetsPathHandler(context))
          .addPathHandler(
            "/custom-models/",
            WebViewAssetLoader.InternalStoragePathHandler(context, customModelsDir)
          )
          .addPathHandler(
            "/custom-dances/",
            WebViewAssetLoader.InternalStoragePathHandler(context, customDancesDir)
          )
          .addPathHandler(
            "/custom-splats/",
            WebViewAssetLoader.InternalStoragePathHandler(context, customSplatsDir)
          )
          .addPathHandler(
            "/custom-accessories/",
            WebViewAssetLoader.InternalStoragePathHandler(context, customAccessoriesDir)
          )
          .build()

        WebView(context).apply {
          layoutParams = ViewGroup.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT,
            ViewGroup.LayoutParams.MATCH_PARENT
          )
          setBackgroundColor(if (isTransparent) android.graphics.Color.TRANSPARENT else "#0D1322".toColorInt())

          settings.apply {
            javaScriptEnabled = true
            domStorageEnabled = false
            allowFileAccess = false
            allowContentAccess = false
            mediaPlaybackRequiresUserGesture = false
            cacheMode = WebSettings.LOAD_NO_CACHE
          }

          addJavascriptInterface(
            MiyukiAndroidBridge(
              mainHandler = mainHandler,
              json = json,
              controller = controller,
              onModelLoaded = { currentOnModelLoaded(it) },
              onModelError = { currentOnModelError(it) },
              onAvatarTouched = { currentOnAvatarTouched(it) },
              onVrmaDanceStateChanged = { currentOnVrmaDanceStateChanged(it) },
              onVrmaDanceError = { currentOnVrmaDanceError(it) },
              onSnapshotCaptured = { currentOnSnapshotCaptured(it) },
              onDeskMemorySlotTapped = { currentOnDeskMemorySlotTapped(it) }
            ),
            "AndroidBridge"
          )

          webViewClient = object : WebViewClient() {
            override fun shouldOverrideUrlLoading(
              view: WebView,
              request: WebResourceRequest
            ): Boolean {
              return !MiyukiWebViewOriginGuard.isAllowedNavigationUrl(request.url?.toString())
            }

            override fun shouldInterceptRequest(
              view: WebView,
              request: WebResourceRequest
            ): WebResourceResponse {
              if (!MiyukiWebViewOriginGuard.isAllowedRequestUri(request.url)) {
                return WebResourceResponse(
                  "text/plain",
                  "utf-8",
                  403,
                  "Forbidden",
                  mapOf("Cache-Control" to "no-store"),
                  ByteArrayInputStream(ByteArray(0))
                )
              }
              val response = assetLoader.shouldInterceptRequest(request.url)
                ?: return WebResourceResponse(
                  "text/plain",
                  "utf-8",
                  404,
                  "Not Found",
                  mapOf("Cache-Control" to "no-store"),
                  ByteArrayInputStream(ByteArray(0))
                )
              val reqPath = request.url?.path?.lowercase().orEmpty()
              val fixedMime = when {
                reqPath.endsWith(".wasm") -> "application/wasm"
                reqPath.endsWith(".ktx2") -> "image/ktx2"
                reqPath.endsWith(".hdr") -> "application/octet-stream"
                reqPath.endsWith(".glb") || reqPath.endsWith(".vrm") -> "model/gltf-binary"
                else -> null
              }
              return if (fixedMime != null) {
                WebResourceResponse(
                  fixedMime,
                  null,
                  200,
                  "OK",
                  mapOf(
                    "X-Content-Type-Options" to "nosniff",
                    "Cache-Control" to "no-store"
                  ),
                  response.data
                )
              } else {
                response
              }
            }

            override fun onPageFinished(view: WebView?, url: String?) {
              super.onPageFinished(view, url)
              if (view != null &&
                view == controller.webView &&
                url?.startsWith("https://appassets.androidplatform.net/assets/viewer/index.html") == true
              ) {
                controller.onPageReady()
              }
            }

            override fun onRenderProcessGone(
              view: WebView,
              detail: RenderProcessGoneDetail
            ): Boolean {
              controller.detachWebView()
              controller.notifyGroupDanceCleared()
              runCatching { view.destroy() }
              webViewRebuildKey++
              currentOnModelError("3D renderer recovered after memory pressure")
              return true
            }
          }

          controller.attachWebView(this)
          loadUrl("https://appassets.androidplatform.net/assets/viewer/index.html")
        }
      },
      update = { webView ->
        controller.attachWebView(webView)
        webView.setBackgroundColor(if (isTransparent) android.graphics.Color.TRANSPARENT else "#0D1322".toColorInt())
      },
      onRelease = { webView ->
        // BP-24: Detach controller BEFORE destroying WebView (matching onRenderProcessGone)
        // so concurrent evaluateJavascript calls never target a destroyed WebView.
        controller.detachWebView()
        runCatching {
          webView.removeJavascriptInterface("AndroidBridge")
          webView.loadUrl("about:blank")
          webView.stopLoading()
          webView.destroy()
        }
      }
    )
  }
}

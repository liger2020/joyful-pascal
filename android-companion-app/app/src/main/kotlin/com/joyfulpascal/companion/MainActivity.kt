package com.joyfulpascal.companion

import android.content.Intent
import android.content.res.Configuration
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.material3.Surface
import androidx.compose.runtime.mutableStateOf
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.lifecycle.ViewModelProvider
import com.joyfulpascal.companion.ui.components.MiyukiViewportLifecycleBus
import com.joyfulpascal.companion.ui.main.MainScreen
import com.joyfulpascal.companion.ui.main.MainScreenViewModel
import com.joyfulpascal.companion.ui.main.MainScreenViewModelFactory
import com.joyfulpascal.companion.ui.theme.MiyukiCompanionTheme
import com.joyfulpascal.companion.widget.MiyukiQuickWidgetProvider

class MainActivity : ComponentActivity() {

  companion object {
    internal fun parseValidatedWidgetUri(
      scheme: String?,
      host: String?,
      pathSegments: List<String>?
    ): String? {
      if (!scheme.equals("miyuki-widget", ignoreCase = true) ||
        !host.equals("action", ignoreCase = true) ||
        pathSegments?.size != 1
      ) {
        return null
      }
      return MiyukiQuickWidgetProvider.sanitizeWidgetAction(pathSegments.firstOrNull())
    }

    /**
     * Strictly whitelists an incoming widget action from Intent extras or `miyuki-widget://action/<token>` URI.
     * Consumes and strips the extra from [intent] to prevent replay across configuration changes.
     */
    fun consumeValidatedWidgetAction(intent: Intent?): String? {
      if (intent == null) return null
      val fromExtra = intent.getStringExtra(MiyukiQuickWidgetProvider.EXTRA_WIDGET_ACTION)
      val fromUri = intent.data?.let { parseValidatedWidgetUri(it.scheme, it.host, it.pathSegments) }
      val validated = MiyukiQuickWidgetProvider.sanitizeWidgetAction(fromExtra ?: fromUri)
      intent.removeExtra(MiyukiQuickWidgetProvider.EXTRA_WIDGET_ACTION)
      if (fromUri != null) {
        intent.data = null
      }
      return validated
    }
  }

  private val viewModel: MainScreenViewModel by lazy {
    ViewModelProvider(this, MainScreenViewModelFactory(application))[MainScreenViewModel::class.java]
  }

  private val pendingWidgetAction = mutableStateOf<String?>(null)

  override fun onCreate(savedInstanceState: Bundle?) {
    super.onCreate(savedInstanceState)

    if (savedInstanceState == null) {
      pendingWidgetAction.value = consumeValidatedWidgetAction(intent)
    }

    enableEdgeToEdge(
      statusBarStyle = SystemBarStyle.dark(android.graphics.Color.TRANSPARENT),
      navigationBarStyle = SystemBarStyle.dark(android.graphics.Color.TRANSPARENT)
    )

    setContent {
      MiyukiCompanionTheme(darkTheme = true, dynamicColor = false) {
        Surface(
          modifier = Modifier.fillMaxSize(),
          color = Color(0xFF0A0F1D)
        ) {
          MainScreen(
            viewModel = viewModel,
            widgetActionToken = pendingWidgetAction.value,
            onWidgetActionConsumed = { pendingWidgetAction.value = null }
          )
        }
      }
    }
  }

  override fun onNewIntent(intent: Intent) {
    super.onNewIntent(intent)
    setIntent(intent)
    consumeValidatedWidgetAction(intent)?.let { token ->
      pendingWidgetAction.value = token
    }
  }

  override fun onStart() {
    super.onStart()
    viewModel.onAppForegrounded()
  }

  override fun onStop() {
    super.onStop()
    viewModel.onAppBackgrounded()
  }

  override fun onWindowFocusChanged(hasFocus: Boolean) {
    super.onWindowFocusChanged(hasFocus)
    MiyukiViewportLifecycleBus.dispatchWindowFocusChanged(hasFocus)
  }

  override fun onConfigurationChanged(newConfig: Configuration) {
    super.onConfigurationChanged(newConfig)
    MiyukiViewportLifecycleBus.dispatchConfigurationChanged(newConfig)
  }

  @Deprecated("Deprecated in Java")
  override fun onLowMemory() {
    @Suppress("DEPRECATION")
    super.onLowMemory()
    MiyukiViewportLifecycleBus.dispatchLowMemory()
  }
}

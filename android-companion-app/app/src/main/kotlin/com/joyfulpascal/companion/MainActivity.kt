package com.joyfulpascal.companion

import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.material3.Surface
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.lifecycle.ViewModelProvider
import com.joyfulpascal.companion.ui.main.MainScreen
import com.joyfulpascal.companion.ui.main.MainScreenViewModel
import com.joyfulpascal.companion.ui.main.MainScreenViewModelFactory
import com.joyfulpascal.companion.ui.theme.MiyukiCompanionTheme

class MainActivity : ComponentActivity() {
  private val viewModel: MainScreenViewModel by lazy {
    ViewModelProvider(this, MainScreenViewModelFactory(application))[MainScreenViewModel::class.java]
  }

  override fun onCreate(savedInstanceState: Bundle?) {
    super.onCreate(savedInstanceState)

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
          MainScreen(viewModel = viewModel)
        }
      }
    }
  }

  override fun onStop() {
    super.onStop()
    viewModel.onAppBackgrounded()
  }
}

package com.joyfulpascal.companion.ui.main

import android.app.Application
import androidx.lifecycle.ViewModel
import androidx.lifecycle.ViewModelProvider
import com.joyfulpascal.companion.ai.GeminiNanoEngine
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.sync.LanSyncClient
import com.joyfulpascal.companion.ui.components.VrmViewportController

/**
 * Dependency-injectable [ViewModelProvider.Factory] for [MainScreenViewModel].
 */
class MainScreenViewModelFactory(
  private val application: Application,
  private val repositoryFactory: () -> DataRepository = { DataRepository(application.applicationContext) },
  private val engineFactory: () -> GeminiNanoEngine = { GeminiNanoEngine() },
  private val syncClientFactory: () -> LanSyncClient = { LanSyncClient() },
  private val viewportControllerFactory: () -> VrmViewportController = { VrmViewportController() }
) : ViewModelProvider.Factory {

  @Suppress("UNCHECKED_CAST")
  override fun <T : ViewModel> create(modelClass: Class<T>): T {
    if (modelClass.isAssignableFrom(MainScreenViewModel::class.java)) {
      return MainScreenViewModel(
        application = application,
        repository = repositoryFactory(),
        geminiNanoEngine = engineFactory(),
        lanSyncClient = syncClientFactory(),
        viewportController = viewportControllerFactory()
      ) as T
    }
    throw IllegalArgumentException("Unknown ViewModel class: ${modelClass.name}")
  }
}

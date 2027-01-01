package com.joyfulpascal.companion.ui.main

import android.app.Application
import androidx.lifecycle.ViewModel
import androidx.lifecycle.ViewModelProvider
import com.joyfulpascal.companion.ai.GeminiNanoEngine
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.sync.LanSyncClient
import com.joyfulpascal.companion.ui.components.VrmViewportController
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers

private class OwnedDefaultRepositoryFactory(
  private val app: Application
) : () -> DataRepository {
  override fun invoke(): DataRepository = DataRepository(app.applicationContext)
}

/**
 * Dependency-injectable [ViewModelProvider.Factory] for [MainScreenViewModel].
 */
class MainScreenViewModelFactory(
  private val application: Application,
  private val repositoryFactory: () -> DataRepository = OwnedDefaultRepositoryFactory(application),
  private val engineFactory: () -> GeminiNanoEngine = { GeminiNanoEngine() },
  private val syncClientFactory: () -> LanSyncClient = { LanSyncClient() },
  private val viewportControllerFactory: () -> VrmViewportController = { VrmViewportController() },
  private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO
) : ViewModelProvider.Factory {

  @Suppress("UNCHECKED_CAST")
  override fun <T : ViewModel> create(modelClass: Class<T>): T {
    if (modelClass.isAssignableFrom(MainScreenViewModel::class.java)) {
      return MainScreenViewModel(
        application = application,
        repository = repositoryFactory(),
        geminiNanoEngine = engineFactory(),
        lanSyncClient = syncClientFactory(),
        viewportController = viewportControllerFactory(),
        ioDispatcher = ioDispatcher,
        closeRepositoryOnCleared = repositoryFactory is OwnedDefaultRepositoryFactory
      ) as T
    }
    throw IllegalArgumentException("Unknown ViewModel class: ${modelClass.name}")
  }
}

package com.joyfulpascal.companion.ui.main

import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.data.LookDevShaderLabProfile
import com.joyfulpascal.companion.ui.components.VrmViewportController
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json

data class LookDevLabUiState(
  val profile: LookDevShaderLabProfile = LookDevShaderLabProfile.createCalibratedDefault(),
  val sdfSourceLabel: String = "Default",
  val statusMessage: String = "Non-destructive Dual-Style Lab"
)

/**
 * ViewModel delegate owning Round 2 (#25 / U4) Live Dual-Style Shader Lab state & commands
 * so [MainScreenViewModel] stays well below its strict 1,350-line architectural ceiling.
 */
class LookDevShaderLabDelegate(
  private val scope: CoroutineScope,
  private val ioDispatcher: CoroutineDispatcher,
  private val repository: DataRepository,
  private val viewportController: VrmViewportController,
  private val onStatusBanner: (String) -> Unit
) {

  private val json = Json { encodeDefaults = true; ignoreUnknownKeys = true }
  private val _state = MutableStateFlow(LookDevLabUiState())
  val state: StateFlow<LookDevLabUiState> = _state.asStateFlow()
  private var persistJob: Job? = null

  fun hydrateFromDisk() {
    scope.launch(ioDispatcher) {
      val loaded = repository.loadLookDevShaderLabProfile()
      _state.update { it.copy(profile = loaded) }
      withContext(Dispatchers.Main) {
        reapplyVisualsToViewport()
      }
    }
  }

  fun reapplyVisualsToViewport() {
    val profile = _state.value.profile
    viewportController.applyLookDevProfileJson(json.encodeToString(profile))
  }

  fun selectPreset(presetId: String) {
    val currentTier = _state.value.profile.lumenMirrorTier
    val next = LookDevShaderLabProfile.createPreset(presetId).copy(lumenMirrorTier = currentTier)
    applyAndPersist(next, "Applied preset: ${LookDevShaderLabProfile.displayLabel(next.presetId)}", debounceMs = 0L)
  }

  fun updateProfile(transform: (LookDevShaderLabProfile) -> LookDevShaderLabProfile) {
    val next = LookDevShaderLabProfile.sanitize(
      transform(_state.value.profile).copy(presetId = LookDevShaderLabProfile.PRESET_CUSTOM)
    )
    applyAndPersist(next, "Custom Shader Lab tuning active", debounceMs = 150L)
  }

  fun resetToCalibrated() {
    val currentTier = _state.value.profile.lumenMirrorTier
    val def = LookDevShaderLabProfile.createCalibratedDefault().copy(lumenMirrorTier = currentTier)
    _state.update { it.copy(profile = def, statusMessage = "Restored calibrated Miyuki defaults") }
    viewportController.resetLookDevProfile()
    schedulePersist(def, debounceMs = 0L)
    onStatusBanner("Shader Lab reset to calibrated defaults.")
  }

  fun rebakeFaceSdf() {
    viewportController.rebakeFaceSdf(forceRebake = true)
    _state.update {
      it.copy(
        sdfSourceLabel = "Auto-Baked (128px)",
        statusMessage = "Re-baked runtime Face SDF (128px)"
      )
    }
    onStatusBanner("Runtime Face SDF re-baked.")
  }

  fun setLumenMirrorTier(tier: String) {
    val norm = LookDevShaderLabProfile.normalizeLumenTier(tier)
    val next = LookDevShaderLabProfile.sanitize(_state.value.profile.copy(lumenMirrorTier = norm))
    _state.update {
      it.copy(
        profile = next,
        statusMessage = "Lumen Mirror tier: ${LookDevShaderLabProfile.lumenTierDisplayLabel(norm)}"
      )
    }
    viewportController.setLumenMirrorConfigJson("""{"tier":"$norm","enabled":${norm != "EcoOff"}}""")
    schedulePersist(next, debounceMs = 0L)
  }

  private fun applyAndPersist(profile: LookDevShaderLabProfile, message: String, debounceMs: Long) {
    val safe = LookDevShaderLabProfile.sanitize(profile)
    _state.update { it.copy(profile = safe, statusMessage = message) }
    viewportController.applyLookDevProfileJson(json.encodeToString(safe))
    schedulePersist(safe, debounceMs)
  }

  private fun schedulePersist(profile: LookDevShaderLabProfile, debounceMs: Long) {
    persistJob?.cancel()
    persistJob = scope.launch(ioDispatcher) {
      if (debounceMs > 0L) delay(debounceMs)
      runCatching { repository.saveLookDevShaderLabProfile(profile) }
    }
  }
}

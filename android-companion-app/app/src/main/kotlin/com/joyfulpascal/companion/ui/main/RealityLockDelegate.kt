package com.joyfulpascal.companion.ui.main

import android.content.Context
import android.hardware.Sensor
import android.hardware.SensorEvent
import android.hardware.SensorEventListener
import android.hardware.SensorManager
import com.joyfulpascal.companion.ai.ChameleonLightSource
import com.joyfulpascal.companion.ai.RealityLockEffectiveState
import com.joyfulpascal.companion.ai.RealityLockPreferences
import com.joyfulpascal.companion.ai.RealityLockScalarSample
import com.joyfulpascal.companion.ai.RealityLockSolver
import com.joyfulpascal.companion.ai.RoomAcousticPreset
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.ui.components.ArLightEstimateMath
import com.joyfulpascal.companion.ui.components.VrmViewportController
import com.joyfulpascal.companion.voice.MiyukiSoundscapeEngine
import com.joyfulpascal.companion.voice.VoiceAndLipSyncManager
import java.util.concurrent.atomic.AtomicBoolean
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

data class RealityLockUiState(
  val preferences: RealityLockPreferences = RealityLockPreferences(),
  val effectiveState: RealityLockEffectiveState = RealityLockEffectiveState.INACTIVE,
  val hasAmbientLightSensor: Boolean = false
)

/**
 * Feature #16 (C5) Android Digital Twin Reality Lock (+ Wave 3.1 Chameleon Light & Whisper-to-Room
 * Acoustics) delegate hosted inside [SpatialImmersionCoordinatorDelegate].
 * - Zero camera frames persisted; uses zero-permission Sensor.TYPE_LIGHT + cel-clamped AR AWB scalars.
 * - Strictly clamps combined external bounce tint to [0.82, 1.18] (+/-18% cel-safe gamut).
 * - Enforces Option 1 ASMR intimate acoustics clamp and purges ephemeral RAM state on pause/opt-out.
 */
class RealityLockDelegate(
  private val appContext: Context,
  private val scope: CoroutineScope,
  private val ioDispatcher: CoroutineDispatcher,
  private val repository: DataRepository,
  private val viewportController: VrmViewportController,
  private val soundscapeEngine: MiyukiSoundscapeEngine,
  private val voiceManager: VoiceAndLipSyncManager?,
  private val onPushEphemeralLanRealityScalars: (String) -> Unit,
  private val isAsmrActiveProvider: () -> Boolean = { false },
  private val isSplatStageActiveProvider: () -> Boolean = { false },
  private val onStatusBanner: (String) -> Unit = {}
) {
  companion object {
    private const val MIN_SENSOR_PUSH_INTERVAL_MS = 1000L
  }

  private val _state = MutableStateFlow(RealityLockUiState())
  val state: StateFlow<RealityLockUiState> = _state.asStateFlow()

  private val userMutated = AtomicBoolean(false)
  @Volatile private var latestSample: RealityLockScalarSample? = null
  @Volatile private var lastLanPushMs: Long = 0L
  @Volatile private var isSensorRegistered: Boolean = false
  @Volatile private var isHostPaused: Boolean = false

  private val sensorManager: SensorManager? = runCatching {
    appContext.getSystemService(Context.SENSOR_SERVICE) as? SensorManager
  }.getOrNull()
  private val lightSensor: Sensor? = runCatching {
    sensorManager?.getDefaultSensor(Sensor.TYPE_LIGHT)
  }.getOrNull()

  private val lightListener = object : SensorEventListener {
    override fun onSensorChanged(event: SensorEvent?) {
      val lux = event?.values?.firstOrNull() ?: return
      if (!lux.isFinite() || lux < 0f) return
      val luxNorm = ArLightEstimateMath.normalizeLux(lux)
      // Gentle warm indoor bias at low lux, neutral-cool daylight at high lux (purely scalar, zero camera!)
      val estKelvin = (3200f + 3800f * luxNorm).coerceIn(RealityLockSolver.MIN_KELVIN, RealityLockSolver.MAX_KELVIN)
      val tint = RealityLockSolver.kelvinToCelSafeTint(estKelvin, 1f)
      ingestEphemeralScalarSample(
        RealityLockScalarSample(
          luxNormalized01 = luxNorm,
          rawTintR = tint.first,
          rawTintG = tint.second,
          rawTintB = tint.third,
          kelvin = estKelvin,
          roomVolumeM3 = 18f,
          source = ChameleonLightSource.AndroidLightSensorLan,
          utcTimestampMs = System.currentTimeMillis()
        )
      )
    }

    override fun onAccuracyChanged(sensor: Sensor?, accuracy: Int) {}
  }

  init {
    _state.update { it.copy(hasAmbientLightSensor = lightSensor != null) }
    scope.launch {
      val loaded = withContext(ioDispatcher) {
        runCatching { repository.loadRealityLockPreferences() }
          .getOrElse { RealityLockPreferences().sanitized() }
      }
      if (!userMutated.get()) {
        _state.update { cur -> if (userMutated.get()) cur else cur.copy(preferences = loaded) }
        if (!userMutated.get()) {
          syncLightSensorRegistration()
          recomputeAndApply(pushLan = false)
        }
      }
    }
  }

  fun setMasterEnabled(enabled: Boolean) {
    userMutated.set(true)
    if (!enabled) {
      unregisterLightSensor()
      latestSample = null
    }
    updatePrefs { it.copy(masterEnabled = enabled, updatedAtUtcMs = System.currentTimeMillis()) }
    onStatusBanner(if (enabled) "Digital Twin Reality Lock enabled (+/-18% cel-safe)." else "Reality Lock disabled.")
  }

  fun setLightSource(source: ChameleonLightSource) {
    userMutated.set(true)
    if (source == ChameleonLightSource.Off) {
      unregisterLightSensor()
      latestSample = null
    }
    updatePrefs { it.copy(chameleonLightSource = source.wire, updatedAtUtcMs = System.currentTimeMillis()) }
  }

  fun setChameleonStrength(strength01: Float) {
    userMutated.set(true)
    val safe = RealityLockSolver.safeClamp(strength01, 0f, 1f, 0.75f)
    updatePrefs { it.copy(chameleonStrength01 = safe, updatedAtUtcMs = System.currentTimeMillis()) }
  }

  fun setManualKelvin(kelvin: Float) {
    userMutated.set(true)
    val safe = RealityLockSolver.safeClamp(kelvin, RealityLockSolver.MIN_KELVIN, RealityLockSolver.MAX_KELVIN, 5200f)
    updatePrefs { it.copy(manualKelvin = safe, updatedAtUtcMs = System.currentTimeMillis()) }
  }

  fun setAcousticPreset(preset: RoomAcousticPreset) {
    userMutated.set(true)
    updatePrefs { it.copy(acousticsPreset = preset.wire, updatedAtUtcMs = System.currentTimeMillis()) }
  }

  fun setAcousticsWetScale(wetScale01: Float) {
    userMutated.set(true)
    val safe = RealityLockSolver.safeClamp(wetScale01, 0f, 1f, 0.65f)
    updatePrefs { it.copy(acousticsWetScale01 = safe, updatedAtUtcMs = System.currentTimeMillis()) }
  }

  fun setLanScalarSyncEnabled(enabled: Boolean) {
    userMutated.set(true)
    updatePrefs { it.copy(lanScalarSyncEnabled = enabled, updatedAtUtcMs = System.currentTimeMillis()) }
  }

  /**
   * Accepts scalar-only AR light estimate (from ArCameraPreview AWB/lux metadata, zero pixels),
   * strictly narrowing Android's [0.75, 1.25] AR estimate to cel-safe [0.82, 1.18] before applying.
   */
  fun onArLightEstimateScalars(luxNormalized: Float, rawR: Float, rawG: Float, rawB: Float) {
    val prefs = _state.value.preferences
    if (!prefs.masterEnabled) return
    val clamped = RealityLockSolver.clampChameleonTint(rawR, rawG, rawB, 1f)
    val kelvin = RealityLockSolver.estimateKelvinFromTint(clamped.first, clamped.second, clamped.third)
    ingestEphemeralScalarSample(
      RealityLockScalarSample(
        luxNormalized01 = RealityLockSolver.safeClamp(luxNormalized, 0f, 1f, 0.5f),
        rawTintR = clamped.first,
        rawTintG = clamped.second,
        rawTintB = clamped.third,
        kelvin = kelvin,
        roomVolumeM3 = 18f,
        source = ChameleonLightSource.AndroidLightSensorLan,
        utcTimestampMs = System.currentTimeMillis()
      )
    )
  }

  fun onAsmrModeChanged(isAsmr: Boolean) {
    recomputeAndApply(pushLan = false)
  }

  fun onRoomStageChanged() {
    recomputeAndApply(pushLan = false)
  }

  fun onHostPaused() {
    isHostPaused = true
    unregisterLightSensor()
    latestSample = null
    soundscapeEngine.clearRoomAcousticProfile()
    voiceManager?.clearRoomAcousticProfile()
  }

  fun onHostResumed() {
    isHostPaused = false
    syncLightSensorRegistration()
    recomputeAndApply(pushLan = false)
  }

  fun cancelJobs() {
    unregisterLightSensor()
    latestSample = null
    soundscapeEngine.clearRoomAcousticProfile()
    voiceManager?.clearRoomAcousticProfile()
  }

  private fun ingestEphemeralScalarSample(sample: RealityLockScalarSample) {
    latestSample = sample
    recomputeAndApply(pushLan = true)
  }

  private fun updatePrefs(transform: (RealityLockPreferences) -> RealityLockPreferences) {
    val updated = transform(_state.value.preferences).sanitized()
    _state.update { it.copy(preferences = updated) }
    scope.launch(ioDispatcher) {
      runCatching { repository.saveRealityLockPreferences(updated) }
    }
    syncLightSensorRegistration()
    recomputeAndApply(pushLan = true)
  }

  private fun syncLightSensorRegistration() {
    val prefs = _state.value.preferences
    val shouldListen = !isHostPaused &&
      prefs.masterEnabled &&
      ChameleonLightSource.parse(prefs.chameleonLightSource) == ChameleonLightSource.AndroidLightSensorLan &&
      lightSensor != null
    if (shouldListen && !isSensorRegistered) {
      val registered = runCatching {
        sensorManager?.registerListener(lightListener, lightSensor, SensorManager.SENSOR_DELAY_NORMAL) == true
      }.getOrDefault(false)
      isSensorRegistered = registered
    } else if (!shouldListen && isSensorRegistered) {
      unregisterLightSensor()
    }
  }

  private fun unregisterLightSensor() {
    if (!isSensorRegistered) return
    runCatching { sensorManager?.unregisterListener(lightListener) }
    isSensorRegistered = false
  }

  private fun recomputeAndApply(pushLan: Boolean) {
    val prefs = _state.value.preferences
    val isAsmr = isAsmrActiveProvider()
    val hasSplat = isSplatStageActiveProvider()
    val eff = RealityLockSolver.evaluate(
      prefs = prefs,
      externalSample = latestSample,
      hasSplatRoom = hasSplat,
      isAsmrActive = isAsmr
    )
    _state.update { it.copy(effectiveState = eff) }

    viewportController.setRealityLockStateJson(RealityLockSolver.buildViewportStateJson(eff))
    if (eff.isActive && eff.acoustics.isActive) {
      soundscapeEngine.setRoomAcousticProfile(eff.acoustics)
    } else {
      soundscapeEngine.clearRoomAcousticProfile()
    }
    voiceManager?.setRoomAcousticProfile(eff.acoustics, isAsmr)

    if (pushLan && eff.isActive && prefs.lanScalarSyncEnabled) {
      val now = System.currentTimeMillis()
      if (now - lastLanPushMs >= MIN_SENSOR_PUSH_INTERVAL_MS) {
        lastLanPushMs = now
        onPushEphemeralLanRealityScalars(RealityLockSolver.buildScalarWireJson(eff, now))
      }
    }
  }
}

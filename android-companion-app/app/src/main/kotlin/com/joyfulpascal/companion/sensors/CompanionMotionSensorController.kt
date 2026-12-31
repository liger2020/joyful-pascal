package com.joyfulpascal.companion.sensors

import android.content.Context
import android.hardware.Sensor
import android.hardware.SensorEvent
import android.hardware.SensorEventListener
import android.hardware.SensorManager
import android.os.SystemClock
import android.os.VibrationEffect
import android.os.VibratorManager
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.ui.platform.LocalContext
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import androidx.lifecycle.LifecycleOwner
import androidx.lifecycle.compose.LocalLifecycleOwner
import kotlin.math.abs
import kotlin.math.sqrt

data class TiltReading(
  val tiltX: Float,
  val tiltY: Float,
  val timestampMs: Long
)

data class ShakeEvent(
  val intensity: Float,
  val peakG: Float,
  val timestampMs: Long
)

data class AccelerometerSampleResult(
  val tilt: TiltReading?,
  val shake: ShakeEvent?
)

enum class HapticPulseKind {
  TICK,
  DOUBLE_CLICK
}

enum class QuietPulseHapticCode(val code: Int) {
  NONE(0),
  SOFT_HEARTBEAT(1),
  POMODORO_FOCUS_START(2),
  POMODORO_BREAK_WAVE(3),
  GENTLE_CHECK_IN(4),
  QUIET_BOOKMARK_ACK(5),
  ASMR_BREATH_PULSE(6);

  companion object {
    fun fromCode(code: Int): QuietPulseHapticCode = entries.firstOrNull { it.code == code } ?: NONE
  }
}

fun interface HapticsDispatcher {
  fun trigger(kind: HapticPulseKind)
}

fun interface QuietPulseHapticsDispatcher {
  fun triggerQuietPulse(code: QuietPulseHapticCode, intensity01: Float, breathHz: Float)
}

/**
 * Pixel tactile haptics wrapper using Android 12+ VibratorManager:
 * - Preserves existing crisp EFFECT_TICK / EFFECT_DOUBLE_CLICK waveforms.
 * - Adds Roadmap #22 (F2) Quiet Pulse rich primitive compositions (PRIMITIVE_LOW_TICK,
 *   PRIMITIVE_SLOW_RISE, PRIMITIVE_QUICK_FALL, PRIMITIVE_THUD) with automatic
 *   areAllPrimitivesSupported fallback to VibrationEffect.createWaveform.
 */
class PixelHapticsFeedback(
  context: Context?,
  private val dispatcher: HapticsDispatcher? = null
) {
  private var quietPulseDispatcher: QuietPulseHapticsDispatcher? = null

  constructor(
    context: Context?,
    dispatcher: HapticsDispatcher? = null,
    quietPulseDispatcher: QuietPulseHapticsDispatcher?
  ) : this(context, dispatcher) {
    this.quietPulseDispatcher = quietPulseDispatcher
  }
  private val vibrator = runCatching {
    val vm = context?.getSystemService(Context.VIBRATOR_MANAGER_SERVICE) as? VibratorManager
    vm?.defaultVibrator
  }.getOrNull()

  fun play(kind: HapticPulseKind, hapticsEnabled: Boolean): Boolean {
    if (!hapticsEnabled) return false
    if (dispatcher != null) {
      dispatcher.trigger(kind)
      return true
    }
    val vib = vibrator ?: return false
    val effectId = when (kind) {
      HapticPulseKind.TICK -> VibrationEffect.EFFECT_TICK
      HapticPulseKind.DOUBLE_CLICK -> VibrationEffect.EFFECT_DOUBLE_CLICK
    }
    return runCatching {
      if (!vib.hasVibrator()) return@runCatching false
      vib.vibrate(VibrationEffect.createPredefined(effectId))
      true
    }.getOrDefault(false)
  }

  fun playQuietPulse(
    code: QuietPulseHapticCode,
    intensity01: Float,
    hapticsEnabled: Boolean,
    breathHz: Float = 0f
  ): Boolean {
    if (!hapticsEnabled || code == QuietPulseHapticCode.NONE) return false
    val safeScale = if (intensity01.isFinite()) intensity01.coerceIn(0.15f, 1.0f) else 0.75f
    val safeHz = if (breathHz.isFinite()) breathHz.coerceIn(0f, 0.50f) else 0f
    val qpDispatcher = quietPulseDispatcher
    if (qpDispatcher != null) {
      qpDispatcher.triggerQuietPulse(code, safeScale, safeHz)
      return true
    }
    val vib = vibrator ?: return false
    return runCatching {
      if (!vib.hasVibrator()) return@runCatching false
      val effect = buildQuietPulseVibrationEffect(vib, code, safeScale, safeHz) ?: return@runCatching false
      vib.vibrate(effect)
      true
    }.getOrDefault(false)
  }

  private fun buildQuietPulseVibrationEffect(
    vib: android.os.Vibrator,
    code: QuietPulseHapticCode,
    scale: Float,
    breathHz: Float
  ): VibrationEffect? {
    val primsSupported = runCatching {
      when (code) {
        QuietPulseHapticCode.SOFT_HEARTBEAT -> vib.areAllPrimitivesSupported(
          VibrationEffect.Composition.PRIMITIVE_LOW_TICK,
          VibrationEffect.Composition.PRIMITIVE_THUD
        )
        QuietPulseHapticCode.POMODORO_FOCUS_START -> vib.areAllPrimitivesSupported(
          VibrationEffect.Composition.PRIMITIVE_SLOW_RISE,
          VibrationEffect.Composition.PRIMITIVE_LOW_TICK
        )
        QuietPulseHapticCode.POMODORO_BREAK_WAVE -> vib.areAllPrimitivesSupported(
          VibrationEffect.Composition.PRIMITIVE_SLOW_RISE,
          VibrationEffect.Composition.PRIMITIVE_QUICK_FALL
        )
        QuietPulseHapticCode.GENTLE_CHECK_IN -> vib.areAllPrimitivesSupported(
          VibrationEffect.Composition.PRIMITIVE_LOW_TICK
        )
        QuietPulseHapticCode.QUIET_BOOKMARK_ACK -> vib.areAllPrimitivesSupported(
          VibrationEffect.Composition.PRIMITIVE_LOW_TICK,
          VibrationEffect.Composition.PRIMITIVE_QUICK_FALL
        )
        QuietPulseHapticCode.ASMR_BREATH_PULSE -> vib.areAllPrimitivesSupported(
          VibrationEffect.Composition.PRIMITIVE_SLOW_RISE,
          VibrationEffect.Composition.PRIMITIVE_LOW_TICK
        )
        QuietPulseHapticCode.NONE -> return null
      }
    }.getOrDefault(false)
    if (primsSupported) {
      val comp = VibrationEffect.startComposition()
      when (code) {
        QuietPulseHapticCode.SOFT_HEARTBEAT -> {
          comp.addPrimitive(VibrationEffect.Composition.PRIMITIVE_LOW_TICK, scale * 0.72f, 0)
          comp.addPrimitive(VibrationEffect.Composition.PRIMITIVE_THUD, scale * 0.58f, 150)
        }
        QuietPulseHapticCode.POMODORO_FOCUS_START -> {
          comp.addPrimitive(VibrationEffect.Composition.PRIMITIVE_SLOW_RISE, scale * 0.75f, 0)
          comp.addPrimitive(VibrationEffect.Composition.PRIMITIVE_LOW_TICK, scale * 0.85f, 80)
        }
        QuietPulseHapticCode.POMODORO_BREAK_WAVE -> {
          comp.addPrimitive(VibrationEffect.Composition.PRIMITIVE_SLOW_RISE, scale * 0.70f, 0)
          comp.addPrimitive(VibrationEffect.Composition.PRIMITIVE_QUICK_FALL, scale * 0.65f, 120)
        }
        QuietPulseHapticCode.GENTLE_CHECK_IN -> {
          comp.addPrimitive(VibrationEffect.Composition.PRIMITIVE_LOW_TICK, scale * 0.60f, 0)
        }
        QuietPulseHapticCode.QUIET_BOOKMARK_ACK -> {
          comp.addPrimitive(VibrationEffect.Composition.PRIMITIVE_LOW_TICK, scale * 0.65f, 0)
          comp.addPrimitive(VibrationEffect.Composition.PRIMITIVE_QUICK_FALL, scale * 0.55f, 90)
        }
        QuietPulseHapticCode.ASMR_BREATH_PULSE -> {
          val gentle = (scale * 0.48f).coerceIn(0.15f, 0.55f)
          val delayMs = if (breathHz > 0.05f) ((0.45f / breathHz) * 1000f).toInt().coerceIn(200, 900) else 450
          comp.addPrimitive(VibrationEffect.Composition.PRIMITIVE_SLOW_RISE, gentle, 0)
          comp.addPrimitive(VibrationEffect.Composition.PRIMITIVE_LOW_TICK, gentle * 0.8f, delayMs)
        }
        QuietPulseHapticCode.NONE -> return null
      }
      return comp.compose()
    }

    // Automatic waveform fallback when any primitive is unsupported
    val amp = (scale * 190f).toInt().coerceIn(32, 220)
    val (timings, amps) = when (code) {
      QuietPulseHapticCode.SOFT_HEARTBEAT -> longArrayOf(0, 28, 120, 38) to intArrayOf(0, amp, 0, (amp * 0.75f).toInt())
      QuietPulseHapticCode.POMODORO_FOCUS_START -> longArrayOf(0, 45, 70, 30) to intArrayOf(0, (amp * 0.7f).toInt(), 0, amp)
      QuietPulseHapticCode.POMODORO_BREAK_WAVE -> longArrayOf(0, 55, 90, 45) to intArrayOf(0, (amp * 0.65f).toInt(), 0, (amp * 0.55f).toInt())
      QuietPulseHapticCode.GENTLE_CHECK_IN -> longArrayOf(0, 24) to intArrayOf(0, (amp * 0.65f).toInt())
      QuietPulseHapticCode.QUIET_BOOKMARK_ACK -> longArrayOf(0, 22, 75, 22) to intArrayOf(0, (amp * 0.70f).toInt(), 0, (amp * 0.60f).toInt())
      QuietPulseHapticCode.ASMR_BREATH_PULSE -> longArrayOf(0, 65, 220, 40) to intArrayOf(0, (amp * 0.45f).toInt(), 0, (amp * 0.35f).toInt())
      QuietPulseHapticCode.NONE -> return null
    }
    return VibrationEffect.createWaveform(timings, amps, -1)
  }
}

/**
 * Pure JVM-testable phone motion signal processor:
 * 1. Gravity tilt: low-pass filtered normalized (tiltX, tiltY) in [-1f, 1f] with deadzone & rate throttling.
 * 2. Accelerometer fallback: isolates gravity via low-pass filter and computes linear acceleration via high-pass.
 * 3. Debounced gentle shake detector: 1.8g..3.5g peak linear-acceleration window with >= 2.2s cooldown.
 */
class MotionSensorSignalProcessor(
  private val tiltLowPassAlpha: Float = DEFAULT_TILT_LOW_PASS_ALPHA,
  private val gravitySeparationAlpha: Float = DEFAULT_GRAVITY_SEPARATION_ALPHA,
  private val tiltDeadzone: Float = DEFAULT_TILT_DEADZONE,
  private val minTiltEmitIntervalMs: Long = DEFAULT_MIN_TILT_INTERVAL_MS,
  private val tiltChangeEpsilon: Float = DEFAULT_TILT_CHANGE_EPSILON,
  private val shakeMinG: Float = SHAKE_MIN_G,
  private val shakeMaxG: Float = SHAKE_MAX_G,
  private val shakeCooldownMs: Long = SHAKE_COOLDOWN_MS
) {
  companion object {
    const val STANDARD_GRAVITY: Float = 9.80665f
    const val DEFAULT_TILT_LOW_PASS_ALPHA: Float = 0.22f
    const val DEFAULT_GRAVITY_SEPARATION_ALPHA: Float = 0.80f
    const val DEFAULT_TILT_DEADZONE: Float = 0.04f
    const val DEFAULT_MIN_TILT_INTERVAL_MS: Long = 33L
    const val DEFAULT_TILT_CHANGE_EPSILON: Float = 0.015f
    const val SHAKE_MIN_G: Float = 1.8f
    const val SHAKE_MAX_G: Float = 3.5f
    const val SHAKE_COOLDOWN_MS: Long = 2_200L
  }

  private var filteredTiltX: Float = 0f
  private var filteredTiltY: Float = 0f
  private var lastEmittedTiltX: Float = Float.NaN
  private var lastEmittedTiltY: Float = Float.NaN
  private var lastTiltEmitMs: Long = Long.MIN_VALUE

  private var hasGravityEstimate: Boolean = false
  private var estGravityX: Float = 0f
  private var estGravityY: Float = STANDARD_GRAVITY
  private var estGravityZ: Float = 0f

  private var lastShakeTimestampMs: Long = Long.MIN_VALUE

  fun reset() {
    filteredTiltX = 0f
    filteredTiltY = 0f
    lastEmittedTiltX = Float.NaN
    lastEmittedTiltY = Float.NaN
    lastTiltEmitMs = Long.MIN_VALUE
    hasGravityEstimate = false
    estGravityX = 0f
    estGravityY = STANDARD_GRAVITY
    estGravityZ = 0f
    lastShakeTimestampMs = Long.MIN_VALUE
  }

  /**
   * Processes a `Sensor.TYPE_GRAVITY` reading (m/s^2) into throttled, deadzoned, low-pass filtered
   * normalized tilt `(tiltX, tiltY)` in `[-1f, 1f]`.
   */
  fun processGravitySample(gx: Float, gy: Float, gz: Float, timestampMs: Long): TiltReading? {
    if (!gx.isFinite() || !gy.isFinite() || !gz.isFinite()) return null

    // Portrait handheld convention: tilting phone right yields negative gx, tilting forward/back tilts gz
    val rawX = (-gx / STANDARD_GRAVITY).coerceIn(-1f, 1f)
    val rawY = (gz / STANDARD_GRAVITY).coerceIn(-1f, 1f)

    filteredTiltX += tiltLowPassAlpha * (rawX - filteredTiltX)
    filteredTiltY += tiltLowPassAlpha * (rawY - filteredTiltY)

    val outX = applyDeadzone(filteredTiltX).coerceIn(-1f, 1f)
    val outY = applyDeadzone(filteredTiltY).coerceIn(-1f, 1f)

    val elapsed = if (lastTiltEmitMs == Long.MIN_VALUE) Long.MAX_VALUE else (timestampMs - lastTiltEmitMs)
    if (elapsed < minTiltEmitIntervalMs) return null

    val changedEnough = lastEmittedTiltX.isNaN() ||
      abs(outX - lastEmittedTiltX) >= tiltChangeEpsilon ||
      abs(outY - lastEmittedTiltY) >= tiltChangeEpsilon ||
      (outX == 0f && lastEmittedTiltX != 0f) ||
      (outY == 0f && lastEmittedTiltY != 0f)

    if (!changedEnough) return null

    lastEmittedTiltX = outX
    lastEmittedTiltY = outY
    lastTiltEmitMs = timestampMs
    return TiltReading(tiltX = outX, tiltY = outY, timestampMs = timestampMs)
  }

  /**
   * Processes a linear acceleration vector (m/s^2, gravity removed) against the 1.8g..3.5g gentle-shake window
   * with strict >= 2.2s debounce cooldown.
   */
  fun processLinearAccelerationSample(lx: Float, ly: Float, lz: Float, timestampMs: Long): ShakeEvent? {
    if (!lx.isFinite() || !ly.isFinite() || !lz.isFinite()) return null
    val magMps2 = sqrt((lx * lx + ly * ly + lz * lz).toDouble()).toFloat()
    val peakG = magMps2 / STANDARD_GRAVITY
    if (!peakG.isFinite() || peakG < shakeMinG || peakG > shakeMaxG) {
      return null
    }
    if (lastShakeTimestampMs != Long.MIN_VALUE && (timestampMs - lastShakeTimestampMs) < shakeCooldownMs) {
      return null
    }
    lastShakeTimestampMs = timestampMs
    val span = (shakeMaxG - shakeMinG).coerceAtLeast(0.1f)
    val normalizedIntensity = (0.25f + 0.75f * ((peakG - shakeMinG) / span)).coerceIn(0.25f, 1.0f)
    return ShakeEvent(intensity = normalizedIntensity, peakG = peakG, timestampMs = timestampMs)
  }

  /**
   * Accelerometer fallback when `Sensor.TYPE_GRAVITY` is absent:
   * separates gravity (low-pass) for tilt and linear acceleration (high-pass) for gentle shake detection.
   */
  fun processAccelerometerSample(ax: Float, ay: Float, az: Float, timestampMs: Long): AccelerometerSampleResult {
    if (!ax.isFinite() || !ay.isFinite() || !az.isFinite()) {
      return AccelerometerSampleResult(tilt = null, shake = null)
    }
    if (!hasGravityEstimate) {
      hasGravityEstimate = true
      estGravityX = ax
      estGravityY = ay
      estGravityZ = az
      val tilt = processGravitySample(estGravityX, estGravityY, estGravityZ, timestampMs)
      return AccelerometerSampleResult(tilt = tilt, shake = null)
    }

    val gAlpha = gravitySeparationAlpha.coerceIn(0.5f, 0.95f)
    estGravityX = gAlpha * estGravityX + (1f - gAlpha) * ax
    estGravityY = gAlpha * estGravityY + (1f - gAlpha) * ay
    estGravityZ = gAlpha * estGravityZ + (1f - gAlpha) * az

    val lx = ax - estGravityX
    val ly = ay - estGravityY
    val lz = az - estGravityZ

    val tilt = processGravitySample(estGravityX, estGravityY, estGravityZ, timestampMs)
    val shake = processLinearAccelerationSample(lx, ly, lz, timestampMs)
    return AccelerometerSampleResult(tilt = tilt, shake = shake)
  }

  /**
   * High-pass accelerometer shake separator used when `TYPE_GRAVITY` is present (driving tilt)
   * but `TYPE_LINEAR_ACCELERATION` is absent — isolates linear acceleration for gentle shake
   * detection WITHOUT double-filtering or polluting the tilt stream.
   */
  fun processAccelerometerShakeOnly(ax: Float, ay: Float, az: Float, timestampMs: Long): ShakeEvent? {
    if (!ax.isFinite() || !ay.isFinite() || !az.isFinite()) return null
    if (!hasGravityEstimate) {
      hasGravityEstimate = true
      estGravityX = ax
      estGravityY = ay
      estGravityZ = az
      return null
    }
    val gAlpha = gravitySeparationAlpha.coerceIn(0.5f, 0.95f)
    estGravityX = gAlpha * estGravityX + (1f - gAlpha) * ax
    estGravityY = gAlpha * estGravityY + (1f - gAlpha) * ay
    estGravityZ = gAlpha * estGravityZ + (1f - gAlpha) * az

    val lx = ax - estGravityX
    val ly = ay - estGravityY
    val lz = az - estGravityZ
    return processLinearAccelerationSample(lx, ly, lz, timestampMs)
  }

  private fun applyDeadzone(value: Float): Float {
    val mag = abs(value)
    if (mag <= tiltDeadzone) return 0f
    val rescaled = ((mag - tiltDeadzone) / (1f - tiltDeadzone)).coerceIn(0f, 1f)
    return if (value < 0f) -rescaled else rescaled
  }
}

/**
 * Abstraction over Android SensorManager registration so lifecycle register/unregister
 * and TYPE_GRAVITY -> TYPE_ACCELEROMETER fallback can be deterministically unit-tested on JVM.
 */
interface MotionSensorBackend {
  fun register(
    samplingPeriodUs: Int,
    onGravity: (gx: Float, gy: Float, gz: Float, timestampMs: Long) -> Unit,
    onLinearAccel: (lx: Float, ly: Float, lz: Float, timestampMs: Long) -> Unit,
    onAccelerometerFallback: (ax: Float, ay: Float, az: Float, timestampMs: Long) -> Unit,
    onAccelerometerShakeOnly: (ax: Float, ay: Float, az: Float, timestampMs: Long) -> Unit = { _, _, _, _ -> }
  ): Boolean

  fun unregister()
  val isUsingAccelerometerFallback: Boolean
}

class AndroidMotionSensorBackend(
  private val sensorManager: SensorManager?
) : MotionSensorBackend {
  private val lock = Any()
  private var activeListener: SensorEventListener? = null
  @Volatile override var isUsingAccelerometerFallback: Boolean = false
    private set

  override fun register(
    samplingPeriodUs: Int,
    onGravity: (Float, Float, Float, Long) -> Unit,
    onLinearAccel: (Float, Float, Float, Long) -> Unit,
    onAccelerometerFallback: (Float, Float, Float, Long) -> Unit,
    onAccelerometerShakeOnly: (Float, Float, Float, Long) -> Unit
  ): Boolean = synchronized(lock) {
    val sm = sensorManager ?: return false
    unregisterLocked()

    val gravitySensor = sm.getDefaultSensor(Sensor.TYPE_GRAVITY)
    val linearSensor = sm.getDefaultSensor(Sensor.TYPE_LINEAR_ACCELERATION)
    val accelSensor = sm.getDefaultSensor(Sensor.TYPE_ACCELEROMETER)

    val useFallback = gravitySensor == null
    if (useFallback && accelSensor == null) return false

    isUsingAccelerometerFallback = useFallback
    val listener = object : SensorEventListener {
      override fun onSensorChanged(event: SensorEvent?) {
        val values = event?.values ?: return
        if (values.size < 3) return
        val nowMs = runCatching { SystemClock.elapsedRealtime() }.getOrElse { System.currentTimeMillis() }
        when (event.sensor?.type) {
          Sensor.TYPE_GRAVITY -> onGravity(values[0], values[1], values[2], nowMs)
          Sensor.TYPE_LINEAR_ACCELERATION -> onLinearAccel(values[0], values[1], values[2], nowMs)
          Sensor.TYPE_ACCELEROMETER -> {
            if (useFallback) {
              onAccelerometerFallback(values[0], values[1], values[2], nowMs)
            } else if (linearSensor == null) {
              // Gravity sensor drives tilt; use accelerometer strictly for high-pass shake separation
              onAccelerometerShakeOnly(values[0], values[1], values[2], nowMs)
            }
          }
        }
      }

      override fun onAccuracyChanged(sensor: Sensor?, accuracy: Int) = Unit
    }

    var registeredAny = false
    if (gravitySensor != null) {
      registeredAny = runCatching { sm.registerListener(listener, gravitySensor, samplingPeriodUs) }.getOrDefault(false)
      val shakeSensor = linearSensor ?: accelSensor
      if (shakeSensor != null) {
        runCatching { sm.registerListener(listener, shakeSensor, samplingPeriodUs) }
      }
    } else if (accelSensor != null) {
      registeredAny = runCatching { sm.registerListener(listener, accelSensor, samplingPeriodUs) }.getOrDefault(false)
    }

    if (registeredAny) {
      activeListener = listener
    } else {
      runCatching { sm.unregisterListener(listener) }
    }
    registeredAny
  }

  override fun unregister() {
    synchronized(lock) {
      unregisterLocked()
    }
  }

  private fun unregisterLocked() {
    val listener = activeListener
    activeListener = null
    if (listener != null) {
      runCatching { sensorManager?.unregisterListener(listener) }
    }
  }
}

/**
 * Lifecycle-bounded controller for Pixel motion sensors (`TYPE_GRAVITY` with `TYPE_ACCELEROMETER` fallback
 * at `SENSOR_DELAY_GAME` ~50Hz). Registers strictly on `ON_RESUME` when enabled and synchronously unregisters
 * on `ON_PAUSE` / `ON_STOP` / `ON_DESTROY`.
 */
class CompanionMotionSensorController(
  private val backend: MotionSensorBackend,
  private val processor: MotionSensorSignalProcessor = MotionSensorSignalProcessor(),
  private val onTiltChanged: (tiltX: Float, tiltY: Float) -> Unit,
  private val onGentleShake: (ShakeEvent) -> Unit
) : LifecycleEventObserver {

  private val lock = Any()
  @Volatile private var isEnabled: Boolean = false
  @Volatile private var isResumed: Boolean = false
  @Volatile var isRegistered: Boolean = false
    private set

  val isUsingAccelerometerFallback: Boolean
    get() = backend.isUsingAccelerometerFallback

  fun setEnabled(enabled: Boolean) {
    val shouldStart: Boolean
    val shouldStop: Boolean
    synchronized(lock) {
      isEnabled = enabled
      shouldStart = enabled && isResumed && !isRegistered
      shouldStop = !enabled && isRegistered
    }
    if (shouldStart) {
      startLocked()
    } else if (shouldStop) {
      stopImmediately()
    }
  }

  override fun onStateChanged(source: LifecycleOwner, event: Lifecycle.Event) {
    when (event) {
      Lifecycle.Event.ON_RESUME -> {
        val shouldStart = synchronized(lock) {
          isResumed = true
          isEnabled && !isRegistered
        }
        if (shouldStart) {
          startLocked()
        }
      }
      Lifecycle.Event.ON_PAUSE,
      Lifecycle.Event.ON_STOP,
      Lifecycle.Event.ON_DESTROY -> {
        synchronized(lock) {
          isResumed = false
        }
        stopImmediately()
      }
      else -> Unit
    }
  }

  private fun startLocked() {
    val registered = synchronized(lock) {
      if (isRegistered || !isEnabled || !isResumed) return
      processor.reset()
      val ok = backend.register(
        samplingPeriodUs = SensorManager.SENSOR_DELAY_GAME,
        onGravity = { gx, gy, gz, ts ->
          val tilt = synchronized(lock) {
            if (!isRegistered) null else processor.processGravitySample(gx, gy, gz, ts)
          }
          if (tilt != null) onTiltChanged(tilt.tiltX, tilt.tiltY)
        },
        onLinearAccel = { lx, ly, lz, ts ->
          val shake = synchronized(lock) {
            if (!isRegistered) null else processor.processLinearAccelerationSample(lx, ly, lz, ts)
          }
          if (shake != null) onGentleShake(shake)
        },
        onAccelerometerFallback = { ax, ay, az, ts ->
          val res = synchronized(lock) {
            if (!isRegistered) null else processor.processAccelerometerSample(ax, ay, az, ts)
          }
          if (res != null) {
            res.tilt?.let { onTiltChanged(it.tiltX, it.tiltY) }
            res.shake?.let { onGentleShake(it) }
          }
        },
        onAccelerometerShakeOnly = { ax, ay, az, ts ->
          val shake = synchronized(lock) {
            if (!isRegistered) null else processor.processAccelerometerShakeOnly(ax, ay, az, ts)
          }
          if (shake != null) onGentleShake(shake)
        }
      )
      isRegistered = ok
      ok
    }
    if (!registered) {
      onTiltChanged(0f, 0f)
    }
  }

  /**
   * Immediately and synchronously unregisters the Android SensorEventListener and resets tilt bias.
   */
  fun stopImmediately() {
    val wasRegistered = synchronized(lock) {
      val prev = isRegistered
      isRegistered = false
      processor.reset()
      backend.unregister()
      prev
    }
    if (wasRegistered) {
      onTiltChanged(0f, 0f)
    }
  }
}

@Composable
fun CompanionMotionSensorEffect(
  enabled: Boolean,
  onTiltChanged: (Float, Float) -> Unit,
  onGentleShake: (ShakeEvent) -> Unit
) {
  val context = LocalContext.current
  val lifecycleOwner = LocalLifecycleOwner.current
  val currentOnTilt by rememberUpdatedState(onTiltChanged)
  val currentOnShake by rememberUpdatedState(onGentleShake)

  val controller = remember(context) {
    val sm = context.applicationContext.getSystemService(Context.SENSOR_SERVICE) as? SensorManager
    CompanionMotionSensorController(
      backend = AndroidMotionSensorBackend(sm),
      onTiltChanged = { x, y -> currentOnTilt(x, y) },
      onGentleShake = { ev -> currentOnShake(ev) }
    )
  }

  LaunchedEffect(controller, enabled) {
    controller.setEnabled(enabled)
  }

  DisposableEffect(lifecycleOwner, controller) {
    lifecycleOwner.lifecycle.addObserver(controller)
    if (lifecycleOwner.lifecycle.currentState.isAtLeast(Lifecycle.State.RESUMED)) {
      controller.onStateChanged(lifecycleOwner, Lifecycle.Event.ON_RESUME)
    }
    onDispose {
      lifecycleOwner.lifecycle.removeObserver(controller)
      controller.stopImmediately()
    }
  }
}

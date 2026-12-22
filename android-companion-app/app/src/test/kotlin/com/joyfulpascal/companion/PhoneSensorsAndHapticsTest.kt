package com.joyfulpascal.companion

import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleOwner
import androidx.lifecycle.LifecycleRegistry
import com.joyfulpascal.companion.sensors.CompanionMotionSensorController
import com.joyfulpascal.companion.sensors.HapticPulseKind
import com.joyfulpascal.companion.sensors.MotionSensorBackend
import com.joyfulpascal.companion.sensors.MotionSensorSignalProcessor
import com.joyfulpascal.companion.sensors.PixelHapticsFeedback
import com.joyfulpascal.companion.sensors.ShakeEvent
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class PhoneSensorsAndHapticsTest {

  private class FakeMotionBackend(
    override val isUsingAccelerometerFallback: Boolean = false
  ) : MotionSensorBackend {
    var registerCalls = 0
    var unregisterCalls = 0
    var lastSamplingPeriodUs = -1
    var isActive = false
    private var gravityCb: ((Float, Float, Float, Long) -> Unit)? = null
    private var linearCb: ((Float, Float, Float, Long) -> Unit)? = null
    private var accelCb: ((Float, Float, Float, Long) -> Unit)? = null

    override fun register(
      samplingPeriodUs: Int,
      onGravity: (Float, Float, Float, Long) -> Unit,
      onLinearAccel: (Float, Float, Float, Long) -> Unit,
      onAccelerometerFallback: (Float, Float, Float, Long) -> Unit,
      onAccelerometerShakeOnly: (Float, Float, Float, Long) -> Unit
    ): Boolean {
      registerCalls++
      lastSamplingPeriodUs = samplingPeriodUs
      isActive = true
      gravityCb = onGravity
      linearCb = onLinearAccel
      accelCb = onAccelerometerFallback
      accelShakeOnlyCb = onAccelerometerShakeOnly
      return true
    }

    private var accelShakeOnlyCb: ((Float, Float, Float, Long) -> Unit)? = null

    override fun unregister() {
      unregisterCalls++
      isActive = false
      gravityCb = null
      linearCb = null
      accelCb = null
      accelShakeOnlyCb = null
    }

    fun emitAccelShakeOnly(ax: Float, ay: Float, az: Float, ts: Long) {
      accelShakeOnlyCb?.invoke(ax, ay, az, ts)
    }

    fun emitGravity(gx: Float, gy: Float, gz: Float, ts: Long) {
      gravityCb?.invoke(gx, gy, gz, ts)
    }

    fun emitLinear(lx: Float, ly: Float, lz: Float, ts: Long) {
      linearCb?.invoke(lx, ly, lz, ts)
    }

    fun emitAccelFallback(ax: Float, ay: Float, az: Float, ts: Long) {
      accelCb?.invoke(ax, ay, az, ts)
    }
  }

  private class DummyLifecycleOwner : LifecycleOwner {
    override val lifecycle: Lifecycle = LifecycleRegistry(this)
  }

  @Test
  fun gravityTilt_smoothsClampsDeadzonesThrottlesAndRejectsNonFinite() {
    val proc = MotionSensorSignalProcessor()
    val g = MotionSensorSignalProcessor.STANDARD_GRAVITY

    // Non-finite inputs must be dropped cleanly
    assertNull(proc.processGravitySample(Float.NaN, g, 0f, 100L))
    assertNull(proc.processGravitySample(Float.POSITIVE_INFINITY, g, 0f, 150L))

    // Tiny tilt inside deadzone (0.02g < 0.04 deadzone) snaps to 0
    val flat = proc.processGravitySample(0.02f * g, g, 0.01f * g, 200L)
    assertNotNull(flat)
    val initialTilt = flat!!
    assertEquals(0f, initialTilt.tiltX, 1e-4f)
    assertEquals(0f, initialTilt.tiltY, 1e-4f)

    // Rate throttling drops samples arriving < 33ms later
    assertNull(proc.processGravitySample(-0.8f * g, g, 0.5f * g, 220L))

    // Strong sustained tilt smooths progressively and strictly clamps to [-1, 1]
    var latest = initialTilt
    var t = 250L
    repeat(25) {
      val reading = proc.processGravitySample(-3.0f * g, 0f, 2.5f * g, t)
      if (reading != null) latest = reading
      t += 40L
    }
    assertTrue("Tilt X must clamp <= 1.0, got ${latest.tiltX}", latest.tiltX in 0.9f..1.0f)
    assertTrue("Tilt Y must clamp <= 1.0, got ${latest.tiltY}", latest.tiltY in 0.9f..1.0f)
  }

  @Test
  fun shakeDetector_enforces1_8gTo3_5gWindowAnd2_2SecondCooldown() {
    val proc = MotionSensorSignalProcessor()
    val g = MotionSensorSignalProcessor.STANDARD_GRAVITY

    // Too weak (< 1.8g) -> ignored
    assertNull(proc.processLinearAccelerationSample(1.75f * g, 0f, 0f, 1_000L))
    // Violent drop spike (> 3.5g) -> ignored (outside gentle shake window)
    assertNull(proc.processLinearAccelerationSample(3.65f * g, 0f, 0f, 1_100L))
    // Non-finite -> ignored
    assertNull(proc.processLinearAccelerationSample(Float.NaN, 0f, 0f, 1_200L))

    // Inside 1.8g..3.5g window -> triggers shake
    val first = proc.processLinearAccelerationSample(2.4f * g, 0f, 0f, 2_000L)
    assertNotNull("2.4g must trigger gentle shake", first)
    assertTrue(first!!.intensity in 0.25f..1.0f)
    assertEquals(2.4f, first.peakG, 0.02f)

    // Within 2,200ms cooldown (2,199ms later) -> strictly debounced
    assertNull(proc.processLinearAccelerationSample(2.5f * g, 0f, 0f, 4_199L))

    // Exactly at 2,200ms cooldown boundary -> triggers second shake
    val second = proc.processLinearAccelerationSample(3.2f * g, 0f, 0f, 4_200L)
    assertNotNull("Shake after >= 2.2s cooldown must trigger", second)
    assertTrue("Higher g should yield higher intensity", second!!.intensity > first.intensity)
  }

  @Test
  fun accelerometerFallback_isolatesGravityTiltAndDetectsGentleShake() {
    val proc = MotionSensorSignalProcessor()
    val g = MotionSensorSignalProcessor.STANDARD_GRAVITY

    // First sample primes gravity baseline without phantom shake
    val init = proc.processAccelerometerSample(0f, g, 0f, 100L)
    assertNull("Initial accelerometer prime must not fire phantom shake", init.shake)

    // Steady tilted accelerometer reading converges tiltX > 0 without triggering shake
    var lastTiltX = 0f
    var t = 150L
    repeat(18) {
      val res = proc.processAccelerometerSample(-0.7f * g, 0.7f * g, 0f, t)
      assertNull("Steady gravity tilt must not trigger shake", res.shake)
      res.tilt?.let { lastTiltX = it.tiltX }
      t += 40L
    }
    assertTrue("Accelerometer fallback must recover tiltX > 0.4, got $lastTiltX", lastTiltX > 0.4f)

    // Inject gentle lateral shake spike (~2.6g above gravity baseline) -> detects shake
    val spike = proc.processAccelerometerSample((-0.7f + 3.0f) * g, 0.7f * g, 0f, t + 40L)
    assertNotNull("Accelerometer fallback high-pass must detect gentle shake", spike.shake)
    assertTrue(spike.shake!!.peakG in 1.8f..3.5f)

    // Non-finite accelerometer sample must be rejected without corrupting state
    val badSample = proc.processAccelerometerSample(Float.NaN, Float.POSITIVE_INFINITY, 0f, t + 80L)
    assertNull(badSample.tilt)
    assertNull(badSample.shake)
    val recovered = proc.processAccelerometerSample(-0.7f * g, 0.7f * g, 0f, t + 140L)
    assertTrue("Filter state must stay finite after NaN input", recovered.tilt?.tiltX?.isFinite() ?: true)
  }

  @Test
  fun accelerometerShakeOnly_detectsShakeWithoutPollutingGravityTilt() {
    val backend = FakeMotionBackend(isUsingAccelerometerFallback = false)
    val tilts = mutableListOf<Pair<Float, Float>>()
    val shakes = mutableListOf<ShakeEvent>()
    val controller = CompanionMotionSensorController(
      backend = backend,
      onTiltChanged = { x, y -> tilts.add(x to y) },
      onGentleShake = { shakes.add(it) }
    )
    val owner = DummyLifecycleOwner()
    controller.onStateChanged(owner, Lifecycle.Event.ON_RESUME)
    controller.setEnabled(true)

    val g = MotionSensorSignalProcessor.STANDARD_GRAVITY
    // Prime tilt via TYPE_GRAVITY
    backend.emitGravity(-0.5f * g, 0.86f * g, 0f, 100L)
    val tiltCountAfterGravity = tilts.size
    assertEquals(1, tiltCountAfterGravity)

    // Feed TYPE_ACCELEROMETER shake-only path (when TYPE_LINEAR_ACCELERATION is absent)
    backend.emitAccelShakeOnly(0f, g, 0f, 150L)
    backend.emitAccelShakeOnly(2.8f * g, g, 0f, 200L)
    assertEquals("Shake-only accelerometer path must NEVER emit duplicate/corrupted tilt", tiltCountAfterGravity, tilts.size)
    assertEquals("Shake-only accelerometer path must detect gentle shake", 1, shakes.size)
    assertTrue(shakes.first().peakG in 1.8f..3.5f)
  }

  @Test
  fun pixelHaptics_respectsHapticsEnabledSetting() {
    val emitted = mutableListOf<HapticPulseKind>()
    val haptics = PixelHapticsFeedback(context = null) { kind -> emitted.add(kind) }

    assertFalse(haptics.play(HapticPulseKind.TICK, hapticsEnabled = false))
    assertFalse(haptics.play(HapticPulseKind.DOUBLE_CLICK, hapticsEnabled = false))
    assertTrue("Disabled haptics must emit zero pulses", emitted.isEmpty())

    assertTrue(haptics.play(HapticPulseKind.TICK, hapticsEnabled = true))
    assertTrue(haptics.play(HapticPulseKind.DOUBLE_CLICK, hapticsEnabled = true))
    assertEquals(listOf(HapticPulseKind.TICK, HapticPulseKind.DOUBLE_CLICK), emitted)
  }

  @Test
  fun motionSensorController_registersOnResumeOnlyWhenEnabledAndUnregistersSynchronouslyOnPause() {
    val backend = FakeMotionBackend(isUsingAccelerometerFallback = true)
    val tilts = mutableListOf<Pair<Float, Float>>()
    val shakes = mutableListOf<ShakeEvent>()
    val controller = CompanionMotionSensorController(
      backend = backend,
      onTiltChanged = { x, y -> tilts.add(x to y) },
      onGentleShake = { shakes.add(it) }
    )
    val owner = DummyLifecycleOwner()

    // ON_RESUME while disabled -> must NOT register
    controller.onStateChanged(owner, Lifecycle.Event.ON_RESUME)
    assertFalse(controller.isRegistered)
    assertEquals(0, backend.registerCalls)

    // Enabling while resumed -> registers immediately at SENSOR_DELAY_GAME
    controller.setEnabled(true)
    assertTrue(controller.isRegistered)
    assertTrue(controller.isUsingAccelerometerFallback)
    assertEquals(1, backend.registerCalls)
    assertEquals(android.hardware.SensorManager.SENSOR_DELAY_GAME, backend.lastSamplingPeriodUs)

    // Emit tilt while active
    val g = MotionSensorSignalProcessor.STANDARD_GRAVITY
    backend.emitAccelFallback(-0.8f * g, 0.6f * g, 0f, 100L)
    backend.emitAccelFallback(-0.8f * g, 0.6f * g, 0f, 160L)
    assertTrue(tilts.isNotEmpty())

    // ON_PAUSE -> immediate synchronous unregister + reset tilt to (0f, 0f)
    controller.onStateChanged(owner, Lifecycle.Event.ON_PAUSE)
    assertFalse("Must immediately unregister on ON_PAUSE", controller.isRegistered)
    assertFalse("Backend must synchronously drop listener on ON_PAUSE", backend.isActive)
    assertEquals(1, backend.unregisterCalls)
    assertEquals(0f to 0f, tilts.last())

    // Late events after ON_PAUSE must not deliver tilt or shake
    val tiltCountAfterPause = tilts.size
    backend.emitLinear(2.5f * g, 0f, 0f, 5_000L)
    backend.emitGravity(-g, 0f, 0f, 5_100L)
    assertEquals(tiltCountAfterPause, tilts.size)
    assertTrue(shakes.isEmpty())
  }
}

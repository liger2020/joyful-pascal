package com.joyfulpascal.companion

import android.os.PowerManager
import com.joyfulpascal.companion.ai.GeminiNanoEngine
import com.joyfulpascal.companion.data.CompanionSettings
import com.joyfulpascal.companion.ui.components.MiyukiBridgeScriptBuilder
import com.joyfulpascal.companion.ui.components.MiyukiViewportBackend
import com.joyfulpascal.companion.ui.components.MiyukiViewportKind
import com.joyfulpascal.companion.ui.components.ThermalPerformanceMonitor
import com.joyfulpascal.companion.ui.components.ThermalPerformanceTier
import com.joyfulpascal.companion.ui.components.VrmViewportController
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.test.StandardTestDispatcher
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.advanceTimeBy
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

@OptIn(ExperimentalCoroutinesApi::class)
class ThermalPerformanceMonitorTest {

  private class RecordingPerformanceBackend : MiyukiViewportBackend {
    override val kind: MiyukiViewportKind = MiyukiViewportKind.UNITY_VULKAN
    override val isReady: Boolean = true
    val tiers = mutableListOf<String>()

    override fun setExpression(emotion: String) {}
    override fun setGesture(gesture: String, durationSec: Float) {}
    override fun setViseme(vowel: String?, weight: Float) {}
    override fun setSpeaking(speaking: Boolean) {}
    override fun setBodyProportions(bust: Float, waist: Float, hip: Float, thigh: Float) {}
    override fun setCameraPreset(preset: String) {}
    override fun setEnvironmentPreset(preset: String) {}
    override fun setLookAtTarget(normX: Float, normY: Float, active: Boolean) {}
    override fun setArPassthrough(enabled: Boolean) {}
    override fun setLiveliness(preset: String) {}
    override fun setListening(listening: Boolean, intensity: Float) {}
    override fun setThinking(thinking: Boolean) {}
    override fun setWorkPeriod(period: String) {}
    override fun setWeatherPreset(preset: String) {}
    override fun setActivity(activity: String) {}
    override fun setRenderStyle(style: String) {}
    override fun setRoomStage(stage: String) {}
    override fun setRoomRealismBlend(blend01: Float) {}
    override fun setBodyMorph(name: String, value: Float) {}
    override fun resetBodyMorphs() {}
    override fun setOutline(enabled: Boolean) {}
    override fun setTheme(theme: String) {}
    override fun loadModelUrl(url: String, displayName: String) {}
    override fun loadVrmaDance(url: String, displayName: String, loop: Boolean) {}
    override fun stopVrmaDance() {}
    override fun setVrmaDanceSpeed(speed: Float) {}
    override fun setGroupDanceSquad(squadJson: String) {}
    override fun setGroupFormation(formation: String) {}
    override fun setGroupSyncPattern(pattern: String, canonBeatLag: Float) {}
    override fun stopGroupDance() {}
    override fun setDanceMirror(enabled: Boolean) {}
    override fun setSoloPracticeDance(active: Boolean) {}
    override fun setPoseFrozen(frozen: Boolean) {}
    override fun captureSnapshot(maxDim: Int, quality: Float) {}
    override fun loadGaussianSplat(url: String) {}
    override fun clearGaussianSplat() {}
    override fun setArLightEstimate(luxNormalized: Float, r: Float, g: Float, b: Float) {}
    override fun setPerformanceTier(tier: String) {
      tiers.add(tier)
    }
  }

  @Test
  fun resolveDesiredTier_coversAllPowerManagerThermalStatesAndGeminiNanoStreaming() {
    // Idle states
    assertEquals(ThermalPerformanceTier.NOMINAL, ThermalPerformanceTier.resolveDesired(PowerManager.THERMAL_STATUS_NONE, false))
    assertEquals(ThermalPerformanceTier.NOMINAL, ThermalPerformanceTier.resolveDesired(PowerManager.THERMAL_STATUS_LIGHT, false))
    assertEquals(ThermalPerformanceTier.MODERATE, ThermalPerformanceTier.resolveDesired(PowerManager.THERMAL_STATUS_MODERATE, false))
    assertEquals(ThermalPerformanceTier.SEVERE, ThermalPerformanceTier.resolveDesired(PowerManager.THERMAL_STATUS_SEVERE, false))
    assertEquals(ThermalPerformanceTier.SEVERE, ThermalPerformanceTier.resolveDesired(PowerManager.THERMAL_STATUS_CRITICAL, false))
    assertEquals(ThermalPerformanceTier.SEVERE, ThermalPerformanceTier.resolveDesired(PowerManager.THERMAL_STATUS_EMERGENCY, false))
    assertEquals(ThermalPerformanceTier.SEVERE, ThermalPerformanceTier.resolveDesired(PowerManager.THERMAL_STATUS_SHUTDOWN, false))

    // Concurrent Gemini Nano streaming states
    assertEquals(ThermalPerformanceTier.MODERATE, ThermalPerformanceTier.resolveDesired(PowerManager.THERMAL_STATUS_NONE, true))
    assertEquals(ThermalPerformanceTier.MODERATE, ThermalPerformanceTier.resolveDesired(PowerManager.THERMAL_STATUS_LIGHT, true))
    assertEquals(ThermalPerformanceTier.MODERATE_30, ThermalPerformanceTier.resolveDesired(PowerManager.THERMAL_STATUS_MODERATE, true))
    assertEquals(ThermalPerformanceTier.SEVERE, ThermalPerformanceTier.resolveDesired(PowerManager.THERMAL_STATUS_SEVERE, true))
    assertEquals(ThermalPerformanceTier.SEVERE, ThermalPerformanceTier.resolveDesired(PowerManager.THERMAL_STATUS_CRITICAL, true))

    // Verify exact Pixel 10 Pro XL FPS / DPR / PostFX budgets
    assertEquals(60, ThermalPerformanceTier.NOMINAL.targetFps)
    assertEquals(1.0f, ThermalPerformanceTier.NOMINAL.thermalDprScale, 1e-4f)
    assertTrue(ThermalPerformanceTier.NOMINAL.postFxEnabled)

    assertEquals(45, ThermalPerformanceTier.MODERATE.targetFps)
    assertEquals(0.85f, ThermalPerformanceTier.MODERATE.thermalDprScale, 1e-4f)
    assertTrue(ThermalPerformanceTier.MODERATE.postFxEnabled)

    assertEquals(30, ThermalPerformanceTier.MODERATE_30.targetFps)
    assertEquals(0.85f, ThermalPerformanceTier.MODERATE_30.thermalDprScale, 1e-4f)
    assertTrue(ThermalPerformanceTier.MODERATE_30.postFxEnabled)

    assertEquals(30, ThermalPerformanceTier.SEVERE.targetFps)
    assertEquals(0.65f, ThermalPerformanceTier.SEVERE.thermalDprScale, 1e-4f)
    assertFalse(ThermalPerformanceTier.SEVERE.postFxEnabled)
  }

  @Test
  fun thermalMonitor_throttlesDownImmediately_andEnforces8SecondCooldownHysteresisOnStepUp() {
    val dispatcher = StandardTestDispatcher()
    val scope = TestScope(dispatcher)
    val observed = mutableListOf<ThermalPerformanceTier>()
    val monitor = ThermalPerformanceMonitor(
      context = null,
      scope = scope,
      onTierChanged = { observed.add(it) },
      cooldownHoldMs = ThermalPerformanceMonitor.DEFAULT_COOLDOWN_HOLD_MS,
      clockMs = { scope.testScheduler.currentTime }
    )
    monitor.start()

    // 1. Step down immediately on MODERATE thermal status
    monitor.onThermalStatusChanged(PowerManager.THERMAL_STATUS_MODERATE)
    assertEquals(ThermalPerformanceTier.MODERATE, monitor.currentTier.value)
    assertEquals(listOf(ThermalPerformanceTier.MODERATE), observed)

    // 2. Concurrent Gemini Nano streaming during MODERATE drops immediately to MODERATE_30 (30 FPS)
    monitor.setGeminiNanoStreaming(true)
    assertEquals(ThermalPerformanceTier.MODERATE_30, monitor.currentTier.value)

    // 3. SEVERE spikes immediately to SEVERE (30 FPS, 0.65 DPR, PostFX off)
    monitor.onThermalStatusChanged(PowerManager.THERMAL_STATUS_CRITICAL)
    assertEquals(ThermalPerformanceTier.SEVERE, monitor.currentTier.value)

    // 4. Cool back to NONE + idle: must HOLD SEVERE for full 8,000 ms before stepping back up
    monitor.setGeminiNanoStreaming(false)
    monitor.onThermalStatusChanged(PowerManager.THERMAL_STATUS_NONE)
    assertEquals(ThermalPerformanceTier.SEVERE, monitor.currentTier.value)

    scope.advanceTimeBy(7_999L)
    scope.runCurrent()
    assertEquals("Must hold SEVERE at 7,999ms (< 8s hysteresis)", ThermalPerformanceTier.SEVERE, monitor.currentTier.value)

    scope.advanceTimeBy(1L)
    scope.runCurrent()
    assertEquals("Must recover to NOMINAL at 8,000ms", ThermalPerformanceTier.NOMINAL, monitor.currentTier.value)
    assertEquals(
      listOf(
        ThermalPerformanceTier.MODERATE,
        ThermalPerformanceTier.MODERATE_30,
        ThermalPerformanceTier.SEVERE,
        ThermalPerformanceTier.NOMINAL
      ),
      observed
    )
    monitor.stop()
  }

  @Test
  fun thermalMonitor_resetsCooldownTimerWhenThermalSpikesBackBefore8Seconds() {
    val dispatcher = StandardTestDispatcher()
    val scope = TestScope(dispatcher)
    val monitor = ThermalPerformanceMonitor(
      context = null,
      scope = scope,
      onTierChanged = {},
      cooldownHoldMs = 8_000L,
      clockMs = { scope.testScheduler.currentTime }
    )
    monitor.start()

    // Throttle to MODERATE via Gemini Nano streaming
    monitor.setGeminiNanoStreaming(true)
    assertEquals(ThermalPerformanceTier.MODERATE, monitor.currentTier.value)

    // Finish streaming -> starts 8s cooldown
    monitor.setGeminiNanoStreaming(false)
    scope.advanceTimeBy(5_000L)
    scope.runCurrent()
    assertEquals(ThermalPerformanceTier.MODERATE, monitor.currentTier.value)

    // Start streaming again before 8s elapses -> cancels cooldown
    monitor.setGeminiNanoStreaming(true)
    scope.advanceTimeBy(4_000L)
    scope.runCurrent()
    assertEquals(ThermalPerformanceTier.MODERATE, monitor.currentTier.value)

    // Finish streaming again -> requires a fresh 8s hold from this point
    monitor.setGeminiNanoStreaming(false)
    scope.advanceTimeBy(7_999L)
    scope.runCurrent()
    assertEquals(ThermalPerformanceTier.MODERATE, monitor.currentTier.value)

    scope.advanceTimeBy(1L)
    scope.runCurrent()
    assertEquals(ThermalPerformanceTier.NOMINAL, monitor.currentTier.value)
    monitor.stop()
  }

  @Test
  fun thermalMonitor_dispatchesToBothWebViewAndUnityBackends_andPreservesCompanionSettings24Fields() {
    val dispatcher = StandardTestDispatcher()
    val scope = TestScope(dispatcher)
    val controller = VrmViewportController()
    val monitor = ThermalPerformanceMonitor(
      context = null,
      scope = scope,
      onTierChanged = { tier -> controller.setPerformanceTier(tier.wireToken) },
      cooldownHoldMs = 8_000L,
      clockMs = { scope.testScheduler.currentTime }
    )
    monitor.start()

    // 1. Default WebView backend path receives exact sanitized JS bridge call
    monitor.onThermalStatusChanged(PowerManager.THERMAL_STATUS_MODERATE)
    assertTrue(
      controller.pendingScripts.contains(MiyukiBridgeScriptBuilder.buildSetPerformanceTier("moderate"))
    )

    // 2. Swapped Unity Vulkan backend immediately replays active "moderate" tier, then receives subsequent tiers
    val unityFake = RecordingPerformanceBackend()
    controller.setBackend(unityFake)
    assertEquals(listOf("moderate"), unityFake.tiers)

    monitor.onThermalStatusChanged(PowerManager.THERMAL_STATUS_SEVERE)
    assertEquals(listOf("moderate", "severe"), unityFake.tiers)

    monitor.onThermalStatusChanged(PowerManager.THERMAL_STATUS_NONE)
    scope.advanceTimeBy(8_000L)
    scope.runCurrent()
    assertEquals(listOf("moderate", "severe", "nominal"), unityFake.tiers)

    // 3. Guardrail: CompanionSettings stays untouched at strictly 24 fields (thermal tier is ephemeral UI state)
    val settingsFieldCount = CompanionSettings::class.java.declaredFields.count { field ->
      !field.isSynthetic && !java.lang.reflect.Modifier.isStatic(field.modifiers)
    }
    assertEquals("CompanionSettings must remain strictly 24 fields", 24, settingsFieldCount)
    monitor.stop()
  }

  @Test
  fun thermalMonitor_restartsCooldownOnPartialReSpike_andIgnoresCallbacksAfterStop() {
    val dispatcher = StandardTestDispatcher()
    val scope = TestScope(dispatcher)
    val observed = mutableListOf<ThermalPerformanceTier>()
    val monitor = ThermalPerformanceMonitor(
      context = null,
      scope = scope,
      onTierChanged = { observed.add(it) },
      cooldownHoldMs = 8_000L,
      clockMs = { scope.testScheduler.currentTime }
    )
    monitor.start()

    // Spike to SEVERE, then cool to NONE at t=0 -> starts 8s hold
    monitor.onThermalStatusChanged(PowerManager.THERMAL_STATUS_SEVERE)
    assertEquals(ThermalPerformanceTier.SEVERE, monitor.currentTier.value)
    monitor.onThermalStatusChanged(PowerManager.THERMAL_STATUS_NONE)
    scope.advanceTimeBy(7_500L)
    scope.runCurrent()
    assertEquals(ThermalPerformanceTier.SEVERE, monitor.currentTier.value)

    // Partial re-spike to MODERATE + streaming (rank 2 < active SEVERE rank 3) at t=7,500ms:
    // must restart full 8s cooldown from t=7,500ms instead of stepping up at t=8,000ms.
    monitor.onThermalStatusChanged(PowerManager.THERMAL_STATUS_MODERATE)
    monitor.setGeminiNanoStreaming(true)
    scope.advanceTimeBy(500L) // t=8,000ms
    scope.runCurrent()
    assertEquals("Must NOT step up 500ms after partial re-spike", ThermalPerformanceTier.SEVERE, monitor.currentTier.value)

    scope.advanceTimeBy(7_499L) // t=15,499ms (7,999ms since partial re-spike)
    scope.runCurrent()
    assertEquals(ThermalPerformanceTier.SEVERE, monitor.currentTier.value)

    scope.advanceTimeBy(1L) // t=15,500ms (8,000ms since partial re-spike)
    scope.runCurrent()
    assertEquals(ThermalPerformanceTier.MODERATE_30, monitor.currentTier.value)

    // After stop(), late binder callbacks must be ignored without mutating state or dispatching
    val countBeforeStop = observed.size
    monitor.stop()
    monitor.onThermalStatusChanged(PowerManager.THERMAL_STATUS_CRITICAL)
    monitor.setGeminiNanoStreaming(false)
    assertEquals(ThermalPerformanceTier.MODERATE_30, monitor.currentTier.value)
    assertEquals(countBeforeStop, observed.size)
  }

  @Test
  fun geminiNanoFallbackReply_doesNotFalselyThrottleThermalMonitor() = runTest {
    val engine = GeminiNanoEngine()
    val transitions = mutableListOf<Boolean>()
    engine.onInferenceActiveChanged = { active -> transitions.add(active) }

    // With isNanoHardwareReady == false (no AICore hardware), scripted fallback must NOT trigger NPU throttling
    val firstChunk = engine.generateCompanionReplyStream(
      userPrompt = "Hello Miyuki",
      recentHistory = emptyList(),
      pinnedMemories = emptyList(),
      settings = CompanionSettings()
    ).first()
    assertFalse(firstChunk.usedOnDeviceNano)
    assertTrue("Scripted non-Nano fallback must not trigger NPU thermal throttling: $transitions", transitions.isEmpty())
  }
}

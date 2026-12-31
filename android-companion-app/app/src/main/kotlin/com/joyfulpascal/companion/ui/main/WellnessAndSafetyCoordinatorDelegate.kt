package com.joyfulpascal.companion.ui.main

import android.content.Context
import com.joyfulpascal.companion.ai.FlowShieldWidgetSnapshot
import com.joyfulpascal.companion.ai.GeminiNanoEngine
import com.joyfulpascal.companion.ai.LanternGuardrailsSolver
import com.joyfulpascal.companion.ai.LanternTurnEvaluation
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.voice.MiyukiSoundscapeEngine
import com.joyfulpascal.companion.voice.PlatformHealthConnectSleepBiometricProvider
import com.joyfulpascal.companion.voice.SleepBiometricProvider
import com.joyfulpascal.companion.widget.WidgetSummaryCache
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope

data class WellnessTurnContext(
  val contextLine: String,
  val evaluation: LanternTurnEvaluation?
)

data class WellnessReplyAuditOutcome(
  val text: String,
  val wasModified: Boolean,
  val needsCrisisSupport: Boolean
)

/**
 * Single Option 1 Wellness, Focus & Safety coordinator delegate hosted on [MainScreenViewModel].
 * Houses Round 1 (#24 F5) Lantern Guardrails, Round 2 (#23 F4) Gentle Sense, Round 3 (#14 C2)
 * Deep-Work Flow Guardian (and Round 4 C6) so [MainScreenViewModel] stays comfortably below 1,350 lines.
 */
class WellnessAndSafetyCoordinatorDelegate(
  scope: CoroutineScope,
  ioDispatcher: CoroutineDispatcher,
  repository: DataRepository,
  onStatusBanner: (String) -> Unit,
  private val geminiNanoEngine: GeminiNanoEngine? = null,
  private val moodWeather: MoodWeatherDelegate? = null,
  soundscapeEngine: MiyukiSoundscapeEngine? = null,
  private val appContext: Context? = null,
  isAsmrActiveProvider: () -> Boolean = { false },
  isDanceOrSpeechActiveProvider: () -> Boolean = { false },
  isPerformanceStageActiveProvider: () -> Boolean = { false },
  currentActivityProvider: () -> String = { "SeatedIdle" },
  onRequestActivity: ((String) -> Unit)? = null,
  onSleepSanctuaryViewportJson: ((String) -> Unit)? = null,
  onPushEphemeralLanSleepScalar: ((Float) -> Unit)? = null,
  sleepBiometricProvider: SleepBiometricProvider? = PlatformHealthConnectSleepBiometricProvider(appContext)
) {
  private enum class WarmthSlot { F4, C2, C6 }
  private val warmthGate = Any()
  private var f4WarmthActive = false
  private var f4WarmthRgb = Triple(1f, 1f, 1f)
  private var c2WarmthActive = false
  private var c2WarmthRgb = Triple(1f, 1f, 1f)
  private var c6WarmthActive = false
  private var c6WarmthRgb = Triple(1f, 1f, 1f)

  private fun updateCoordinatedWarmth(slot: WarmthSlot, r: Float, g: Float, b: Float, active: Boolean) {
    val (effR, effG, effB, effActive, allowAsmr) = synchronized(warmthGate) {
      val rgb = if (active) Triple(r, g, b) else Triple(1f, 1f, 1f)
      when (slot) {
        WarmthSlot.F4 -> { f4WarmthActive = active; f4WarmthRgb = rgb }
        WarmthSlot.C2 -> { c2WarmthActive = active; c2WarmthRgb = rgb }
        WarmthSlot.C6 -> { c6WarmthActive = active; c6WarmthRgb = rgb }
      }
      val any = f4WarmthActive || c2WarmthActive || c6WarmthActive
      if (!any) {
        WarmthState(1f, 1f, 1f, false, false)
      } else {
        val mr = ((if (f4WarmthActive) f4WarmthRgb.first else 1f) * (if (c2WarmthActive) c2WarmthRgb.first else 1f) * (if (c6WarmthActive) c6WarmthRgb.first else 1f)).coerceIn(0.82f, 1.18f)
        val mg = ((if (f4WarmthActive) f4WarmthRgb.second else 1f) * (if (c2WarmthActive) c2WarmthRgb.second else 1f) * (if (c6WarmthActive) c6WarmthRgb.second else 1f)).coerceIn(0.82f, 1.18f)
        val mb = ((if (f4WarmthActive) f4WarmthRgb.third else 1f) * (if (c2WarmthActive) c2WarmthRgb.third else 1f) * (if (c6WarmthActive) c6WarmthRgb.third else 1f)).coerceIn(0.82f, 1.18f)
        WarmthState(mr, mg, mb, true, c6WarmthActive)
      }
    }
    moodWeather?.onBiometricSignalUpdated(effR, effG, effB, effActive, allowDuringAsmr = allowAsmr)
  }

  private data class WarmthState(val r: Float, val g: Float, val b: Float, val active: Boolean, val allowAsmr: Boolean)

  val lanternGuardrails = LanternGuardrailsDelegate(
    scope = scope,
    ioDispatcher = ioDispatcher,
    repository = repository,
    onStatusBanner = onStatusBanner
  )

  val gentleSense = GentleSenseDelegate(
    scope = scope,
    ioDispatcher = ioDispatcher,
    repository = repository,
    onStatusBanner = onStatusBanner,
    isAsmrActiveProvider = isAsmrActiveProvider,
    onWarmthOrSignalChanged = { r, g, b, active -> updateCoordinatedWarmth(WarmthSlot.F4, r, g, b, active) }
  )

  val flowGuardian = FlowGuardianDelegate(
    scope = scope,
    ioDispatcher = ioDispatcher,
    repository = repository,
    soundscapeEngine = soundscapeEngine,
    onStatusBanner = onStatusBanner,
    isAsmrActiveProvider = isAsmrActiveProvider,
    isDanceOrSpeechActiveProvider = isDanceOrSpeechActiveProvider,
    isPerformanceStageActiveProvider = isPerformanceStageActiveProvider,
    currentActivityProvider = currentActivityProvider,
    gentleSenseFatigueProvider = {
      val s = gentleSense.state.value
      if (s.preferences.masterOptIn && s.evaluation.hasSufficientSignal) s.evaluation.fatigueScore01 else -1f
    },
    onWarmthTintChanged = { r, g, b, active -> updateCoordinatedWarmth(WarmthSlot.C2, r, g, b, active) },
    onRequestActivity = onRequestActivity,
    onWidgetSnapshotChanged = ::publishFlowShieldToWidgetCache
  )

  val sleepSanctuary = SleepSanctuaryDelegate(
    scope = scope,
    ioDispatcher = ioDispatcher,
    repository = repository,
    soundscapeEngine = soundscapeEngine,
    biometricProvider = sleepBiometricProvider,
    onStatusBanner = onStatusBanner,
    isPerformanceStageActiveProvider = isPerformanceStageActiveProvider,
    currentActivityProvider = currentActivityProvider,
    onWarmthTintChanged = { r, g, b, active -> updateCoordinatedWarmth(WarmthSlot.C6, r, g, b, active) },
    onRequestActivity = onRequestActivity,
    onSleepSanctuaryViewportJson = onSleepSanctuaryViewportJson,
    onPushEphemeralLanSleepScalar = onPushEphemeralLanSleepScalar
  )

  init {
    moodWeather?.setOptionalBiometricSource(gentleSense)
  }

  private fun publishFlowShieldToWidgetCache(snapshot: FlowShieldWidgetSnapshot) {
    val ctx = appContext ?: return
    val prev = WidgetSummaryCache.loadSummary(ctx)
    WidgetSummaryCache.saveSummary(
      ctx,
      prev.copy(
        flowShieldActive = snapshot.isShieldActive,
        flowShieldMinutes = snapshot.protectedStreakMinutes,
        flowShieldLabel = snapshot.shieldReasonLabel,
        updatedAtUtcMs = System.currentTimeMillis()
      )
    )
    WidgetSummaryCache.requestWidgetRefresh(ctx)
  }

  fun composeTurnContextLine(
    bondContextLine: String,
    userPrompt: String,
    isAsmrActive: Boolean,
    isTouchAction: Boolean = false
  ): WellnessTurnContext {
    if (isTouchAction) {
      val directive = LanternGuardrailsSolver.buildLlmDirectiveLine(lanternGuardrails.state.value.state, null)
      val merged = when {
        directive.isBlank() -> bondContextLine
        bondContextLine.isBlank() -> directive
        else -> "$bondContextLine $directive"
      }
      return WellnessTurnContext(merged, null)
    }
    if (!isTouchAction) gentleSense.recordInteractionTimestamp()
    val eval = lanternGuardrails.evaluateTurnAndBuildDirective(userPrompt, isAsmrActive = isAsmrActive)
    val directive = eval.llmDirectiveLine.ifBlank {
      LanternGuardrailsSolver.buildLlmDirectiveLine(lanternGuardrails.state.value.state, eval)
    }
    val merged = when {
      directive.isBlank() -> bondContextLine
      bondContextLine.isBlank() -> directive
      else -> "$bondContextLine $directive"
    }
    return WellnessTurnContext(merged, eval)
  }

  fun isStreamingSentenceAllowedForTts(sentence: String, eval: LanternTurnEvaluation?): Boolean {
    if (eval?.needsCrisisSupport == true) return false
    if (sentence.isBlank()) return false
    val prefs = lanternGuardrails.state.value.state.preferences
    return !LanternGuardrailsSolver.auditCompanionReply(sentence, prefs).wasModified
  }

  fun auditAssistantReplySync(draftReply: String, eval: LanternTurnEvaluation? = null): WellnessReplyAuditOutcome {
    val (finalText, audit) = lanternGuardrails.auditAssistantReply(draftReply, eval)
    val crisis = eval?.needsCrisisSupport == true
    return WellnessReplyAuditOutcome(
      text = finalText,
      wasModified = audit.wasModified || finalText != draftReply,
      needsCrisisSupport = crisis
    )
  }

  suspend fun auditAssistantReplyAsync(draftReply: String, eval: LanternTurnEvaluation? = null): WellnessReplyAuditOutcome {
    val runner: (suspend (String) -> String?)? = geminiNanoEngine?.let { engine ->
      { draft -> engine.runOptionalLanternReflectionOrNull(draft) }
    }
    val (finalText, audit) = lanternGuardrails.auditAssistantReplyWithOptionalReflection(draftReply, eval, runner)
    val crisis = eval?.needsCrisisSupport == true
    return WellnessReplyAuditOutcome(
      text = finalText,
      wasModified = audit.wasModified || finalText != draftReply,
      needsCrisisSupport = crisis
    )
  }

  fun onListeningRmsChanged(rms01: Float, isListening: Boolean) {
    gentleSense.recordVocalRmsSample(rms01, isListening)
    sleepSanctuary.recordMicRmsSample(rms01, isListening)
  }

  fun onListeningPcmBuffer(pcm16Bytes: ByteArray) {
    gentleSense.recordVocalPcm16Buffer(pcm16Bytes)
  }

  fun onDraftInputTimestamp() {
    gentleSense.recordInteractionTimestamp()
  }

  fun onAsmrModeChanged(active: Boolean) {
    flowGuardian.onAsmrModeChanged(active)
    sleepSanctuary.onAsmrModeChanged(active)
  }

  fun onHostPaused() {
    gentleSense.onHostPaused()
    flowGuardian.onHostPaused()
    sleepSanctuary.onHostPaused()
  }

  fun cancelJobs() {
    moodWeather?.setOptionalBiometricSource(null)
    moodWeather?.onBiometricSignalUpdated(1f, 1f, 1f, false)
    lanternGuardrails.cancelJobs()
    gentleSense.cancelJobs()
    flowGuardian.cancelJobs()
    sleepSanctuary.cancelJobs()
  }
}

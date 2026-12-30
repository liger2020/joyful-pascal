package com.joyfulpascal.companion.ui.main

import com.joyfulpascal.companion.ai.GeminiNanoEngine
import com.joyfulpascal.companion.ai.LanternGuardrailsSolver
import com.joyfulpascal.companion.ai.LanternTurnEvaluation
import com.joyfulpascal.companion.data.DataRepository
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
 * Houses Round 1 (#24 F5) Lantern Guardrails (and will host Round 2 F4, Round 3 C2, and Round 4 C6)
 * so [MainScreenViewModel] remains comfortably below its hard 1,350-line cap across all four rounds.
 */
class WellnessAndSafetyCoordinatorDelegate(
  scope: CoroutineScope,
  ioDispatcher: CoroutineDispatcher,
  repository: DataRepository,
  onStatusBanner: (String) -> Unit,
  private val geminiNanoEngine: GeminiNanoEngine? = null,
  private val moodWeather: MoodWeatherDelegate? = null,
  isAsmrActiveProvider: () -> Boolean = { false }
) {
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
    onWarmthOrSignalChanged = { r, g, b, active -> moodWeather?.onBiometricSignalUpdated(r, g, b, active) }
  )

  init {
    moodWeather?.setOptionalBiometricSource(gentleSense)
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
  }

  fun onListeningPcmBuffer(pcm16Bytes: ByteArray) {
    gentleSense.recordVocalPcm16Buffer(pcm16Bytes)
  }

  fun onDraftInputTimestamp() {
    gentleSense.recordInteractionTimestamp()
  }

  fun onHostPaused() {
    gentleSense.onHostPaused()
  }

  fun cancelJobs() {
    moodWeather?.setOptionalBiometricSource(null)
    moodWeather?.onBiometricSignalUpdated(1f, 1f, 1f, false)
    lanternGuardrails.cancelJobs()
    gentleSense.cancelJobs()
  }
}

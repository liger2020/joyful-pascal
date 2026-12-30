package com.joyfulpascal.companion.ui.main

import com.joyfulpascal.companion.ai.LanternActionTaken
import com.joyfulpascal.companion.ai.LanternAuditEntry
import com.joyfulpascal.companion.ai.LanternGuardrailsPreferences
import com.joyfulpascal.companion.ai.LanternGuardrailsSolver
import com.joyfulpascal.companion.ai.LanternGuardrailsState
import com.joyfulpascal.companion.ai.LanternPosture
import com.joyfulpascal.companion.ai.LanternReplyAuditResult
import com.joyfulpascal.companion.ai.LanternSeverity
import com.joyfulpascal.companion.ai.LanternSignalKind
import com.joyfulpascal.companion.ai.LanternTurnEvaluation
import com.joyfulpascal.companion.ai.LanternTurnInput
import com.joyfulpascal.companion.ai.LanternUserOutcome
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.sync.LanMeshProtocol
import java.util.Calendar
import java.util.UUID
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json

data class LanternGuardrailsUiState(
  val state: LanternGuardrailsState = LanternGuardrailsState(),
  val lastEvaluation: LanternTurnEvaluation = LanternTurnEvaluation(
    reasonSummary = "Healthy balanced cadence — locally owned, zero cloud telemetry."
  ),
  val statusSummary: String = "Active (Balanced) • 0 turns • 0 softened • 0 compass nudges",
  val isSnoozed: Boolean = false
)

/**
 * Feature #24 (F5) Android delegate for Lantern Guardrails Wellbeing & Agency Dashboard.
 * Hosted inside [WellnessAndSafetyCoordinatorDelegate] so [MainScreenViewModel] stays safely < 1,350 lines.
 */
class LanternGuardrailsDelegate(
  private val scope: CoroutineScope,
  private val ioDispatcher: CoroutineDispatcher,
  private val repository: DataRepository,
  private val onStatusBanner: (String) -> Unit,
  private val clockMs: () -> Long = { System.currentTimeMillis() },
  private val localHourProvider: () -> Int = { Calendar.getInstance().get(Calendar.HOUR_OF_DAY) }
) {
  companion object {
    private const val IDLE_SESSION_RESET_MS = 20L * 60_000L
    private val QUIET_WINDOW_PRESETS = listOf(1 to 5, 0 to 6, 23 to 5, 2 to 6, 0 to 0)
    private val wireJson = Json { ignoreUnknownKeys = true; encodeDefaults = true }
  }

  private val gate = Any()
  private val persistMutex = Mutex()
  private var sessionStartMs: Long = 0L
  private var lastTurnMs: Long = 0L
  private var persistJob: Job? = null
  private var hydrateJob: Job? = null

  private val _state = MutableStateFlow(LanternGuardrailsUiState())
  val state: StateFlow<LanternGuardrailsUiState> = _state.asStateFlow()

  init {
    hydrateFromStorageAsync()
  }

  fun hydrateFromStorageAsync() {
    hydrateJob?.cancel()
    hydrateJob = scope.launch {
      val loaded = withContext(ioDispatcher) { repository.loadLanternGuardrailsState() }.sanitized()
      synchronized(gate) {
        val current = _state.value
        val merged = if (current.state.totalTurnsAudited == 0 && current.state.preferences.updatedAtUtcMs == 0L) {
          loaded
        } else {
          LanternGuardrailsSolver.mergeState(current.state, loaded)
        }
        publishLocked(merged, current.lastEvaluation)
      }
    }
  }

  fun evaluateTurnAndBuildDirective(
    userText: String,
    isAsmrActive: Boolean = false,
    localHourOverride: Int? = null,
    continuousMinutesOverride: Float? = null
  ): LanternTurnEvaluation {
    val nowMs = clockMs()
    val hour = localHourOverride ?: localHourProvider()
    val eval: LanternTurnEvaluation
    val updatedState: LanternGuardrailsState

    synchronized(gate) {
      val continuousMins = if (continuousMinutesOverride != null) {
        continuousMinutesOverride.coerceAtLeast(0f)
      } else {
        if (sessionStartMs <= 0L || (lastTurnMs > 0L && nowMs - lastTurnMs >= IDLE_SESSION_RESET_MS)) {
          sessionStartMs = nowMs
          1f
        } else {
          maxOf(1f, (nowMs - sessionStartMs) / 60_000f)
        }
      }
      lastTurnMs = nowMs

      val cur = _state.value.state
      eval = LanternGuardrailsSolver.evaluateTurn(
        LanternTurnInput(
          userText = userText,
          localHour = hour,
          continuousSessionMinutes = continuousMins,
          utcNowMs = nowMs,
          isAsmrHeadRestActive = isAsmrActive,
          isFullscreenDndActive = false
        ),
        cur
      )

      var nextLog = cur.auditLog
      var nextLastNudge = cur.lastNudgeUtcMs
      var nextCompassCount = cur.totalHumanCompassNudges

      if (eval.signalKind != LanternSignalKind.None) {
        val surfaced = eval.actionTaken == LanternActionTaken.GentleRestNudge ||
          eval.actionTaken == LanternActionTaken.HumanConnectionPrompt ||
          eval.actionTaken == LanternActionTaken.CrisisSupportCard
        if (surfaced) {
          nextLastNudge = nowMs
          if (eval.shouldOfferHumanCompass) nextCompassCount += 1
        }
        nextLog = listOf(
          LanternAuditEntry(
            entryId = "ln_${UUID.randomUUID().toString().replace("-", "").take(12)}",
            utcMs = nowMs,
            signalKind = eval.signalKind.wire,
            severity = eval.severity.wire,
            actionTaken = eval.actionTaken.wire,
            userOutcome = LanternUserOutcome.Pending.wire,
            updatedAtUtcMs = nowMs,
            deleted = false
          )
        ) + cur.auditLog
      }

      updatedState = cur.copy(
        auditLog = nextLog,
        totalTurnsAudited = cur.totalTurnsAudited + 1,
        totalHumanCompassNudges = nextCompassCount,
        lastNudgeUtcMs = nextLastNudge
      ).sanitized()
      publishLocked(updatedState, eval)
    }

    persistAsync(updatedState)
    return eval
  }

  fun auditAssistantReply(
    draftReply: String,
    turnEval: LanternTurnEvaluation? = null
  ): Pair<String, LanternReplyAuditResult> {
    val cur = _state.value
    val audit = LanternGuardrailsSolver.auditCompanionReply(draftReply, cur.state.preferences)
    var finalText = if (audit.wasModified) audit.sanitizedReply else draftReply

    val activeEval = turnEval ?: cur.lastEvaluation
    val appendCare = activeEval.needsCrisisSupport &&
      activeEval.compassPromptSuggestion.isNotBlank() &&
      !LanternGuardrailsSolver.containsHelplineGuidance(finalText)
    if (appendCare) {
      finalText = if (finalText.isBlank()) activeEval.compassPromptSuggestion else "$finalText\n\n${activeEval.compassPromptSuggestion}"
    }

    if (audit.wasModified) {
      recordSoftenedReply(audit.flaggedSignal)
    }

    return finalText to audit
  }

  suspend fun auditAssistantReplyWithOptionalReflection(
    draftReply: String,
    turnEval: LanternTurnEvaluation? = null,
    reflectionRunner: (suspend (String) -> String?)? = null
  ): Pair<String, LanternReplyAuditResult> {
    val (deterministicText, detAudit) = auditAssistantReply(draftReply, turnEval)
    val prefs = _state.value.state.preferences
    val shouldReflect = !detAudit.wasModified &&
      reflectionRunner != null &&
      prefs.enabled &&
      prefs.antiManipulationAuditEnabled &&
      prefs.localReflectionPassEnabled &&
      draftReply.isNotBlank()
    if (!shouldReflect) return deterministicText to detAudit

    val rewritten = runCatching { reflectionRunner.invoke(draftReply) }.getOrNull()?.trim().orEmpty()
    if (rewritten.isBlank()) return deterministicText to detAudit

    val secondPass = LanternGuardrailsSolver.auditCompanionReply(rewritten, prefs)
    var finalText = if (secondPass.wasModified) secondPass.sanitizedReply else rewritten
    val activeEval = turnEval ?: _state.value.lastEvaluation
    if (activeEval.needsCrisisSupport &&
      activeEval.compassPromptSuggestion.isNotBlank() &&
      !LanternGuardrailsSolver.containsHelplineGuidance(finalText)
    ) {
      finalText = "$finalText\n\n${activeEval.compassPromptSuggestion}"
    }
    recordSoftenedReply(
      if (secondPass.wasModified) secondPass.flaggedSignal else LanternSignalKind.SycophancyOrManipulation
    )
    return finalText to LanternReplyAuditResult(
      wasModified = true,
      flaggedSignal = if (secondPass.wasModified) secondPass.flaggedSignal else LanternSignalKind.SycophancyOrManipulation,
      sanitizedReply = finalText,
      ruleTriggered = if (secondPass.wasModified) secondPass.ruleTriggered else "local_nano_reflection"
    )
  }

  private fun recordSoftenedReply(signal: LanternSignalKind) {
    val nowMs = clockMs()
    val updatedState = synchronized(gate) {
      val latest = _state.value.state
      val next = latest.copy(
        auditLog = listOf(
          LanternAuditEntry(
            entryId = "ln_${UUID.randomUUID().toString().replace("-", "").take(12)}",
            utcMs = nowMs,
            signalKind = signal.wire,
            severity = if (signal == LanternSignalKind.MedicalClaimGuard) {
              LanternSeverity.HighCare.wire
            } else {
              LanternSeverity.Supportive.wire
            },
            actionTaken = LanternActionTaken.ReplySoftened.wire,
            userOutcome = LanternUserOutcome.Acknowledged.wire,
            updatedAtUtcMs = nowMs,
            deleted = false
          )
        ) + latest.auditLog,
        totalRepliesSoftened = latest.totalRepliesSoftened + 1
      ).sanitized()
      publishLocked(next, _state.value.lastEvaluation)
      next
    }
    persistAsync(updatedState)
  }

  fun setEnabled(enabled: Boolean) {
    updatePrefs { it.copy(enabled = enabled) }
    onStatusBanner(
      if (enabled) "F5 Lantern Guardrails active (local & transparent)."
      else "F5 Lantern Guardrails paused (crisis care remains active)."
    )
  }

  fun setPosture(posture: LanternPosture) {
    updatePrefs { it.copy(posture = posture.wire) }
    onStatusBanner("Lantern posture set to ${posture.name}.")
  }

  fun setAntiManipulationAudit(enabled: Boolean) = updatePrefs { it.copy(antiManipulationAuditEnabled = enabled) }
  fun setHumanConnectionCompass(enabled: Boolean) = updatePrefs { it.copy(humanConnectionCompassEnabled = enabled) }
  fun setLocalReflectionPass(enabled: Boolean) = updatePrefs { it.copy(localReflectionPassEnabled = enabled) }

  fun toggleSnooze60m() {
    val nowMs = clockMs()
    var wasSnoozed = false
    updatePrefs { p ->
      wasSnoozed = p.snoozeUntilUtcMs > nowMs
      p.copy(snoozeUntilUtcMs = if (wasSnoozed) 0L else nowMs + 60L * 60_000L)
    }
    onStatusBanner(if (wasSnoozed) "Lantern nudges resumed." else "Lantern nudges snoozed for 60 minutes.")
  }

  fun cycleQuietHours() {
    updatePrefs { p ->
      val idx = QUIET_WINDOW_PRESETS.indexOfFirst { it.first == p.quietHoursStartHour && it.second == p.quietHoursEndHour }
      val (nextStart, nextEnd) = QUIET_WINDOW_PRESETS[(idx + 1).mod(QUIET_WINDOW_PRESETS.size)]
      p.copy(quietHoursStartHour = nextStart, quietHoursEndHour = nextEnd)
    }
  }

  fun adjustMarathonMinutes(delta: Int) {
    updatePrefs { p ->
      p.copy(marathonMinutesThreshold = (p.marathonMinutesThreshold + delta).coerceIn(45, 360))
    }
  }

  fun recordBreakTaken() {
    val nowMs = clockMs()
    val updated = synchronized(gate) {
      sessionStartMs = 0L
      lastTurnMs = 0L
      val next = markLatestPendingOutcomeLocked(_state.value.state, LanternUserOutcome.TookBreak, nowMs)
      publishLocked(next, _state.value.lastEvaluation)
      next
    }
    persistAsync(updated)
    onStatusBanner("Recorded screen break & reset session timer.")
  }

  fun recordReachedOutToHuman() {
    val nowMs = clockMs()
    val updated = synchronized(gate) {
      val next = markLatestPendingOutcomeLocked(_state.value.state, LanternUserOutcome.ReachedOutToHuman, nowMs)
      publishLocked(next, _state.value.lastEvaluation)
      next
    }
    persistAsync(updated)
    onStatusBanner("Logged real-world human connection check-in.")
  }

  fun clearAuditLog() {
    val nowMs = clockMs()
    val updated = synchronized(gate) {
      val cur = _state.value.state
      val tombstoned = cur.auditLog.map { entry ->
        if (entry.deleted) entry
        else entry.copy(deleted = true, updatedAtUtcMs = maxOf(nowMs, entry.updatedAtUtcMs + 1L))
      }
      val next = cur.copy(auditLog = tombstoned).sanitized()
      publishLocked(next, _state.value.lastEvaluation)
      next
    }
    persistAsync(updated)
    onStatusBanner("Cleared local PII-free guardrail audit log.")
  }

  fun exportStateJson(): String = synchronized(gate) {
    wireJson.encodeToString(_state.value.state.sanitized())
  }

  fun mergeRemoteStateJson(remoteJson: String): LanternGuardrailsState {
    if (remoteJson.isBlank() ||
      remoteJson.toByteArray(Charsets.UTF_8).size > LanMeshProtocol.MAX_WELLBEING_STATE_JSON_BYTES
    ) {
      return _state.value.state
    }
    val remote = runCatching { wireJson.decodeFromString<LanternGuardrailsState>(remoteJson) }.getOrNull()
      ?: return _state.value.state
    val merged = synchronized(gate) {
      val next = LanternGuardrailsSolver.mergeState(_state.value.state, remote)
      publishLocked(next, _state.value.lastEvaluation)
      next
    }
    persistAsync(merged)
    return merged
  }

  fun cancelJobs() {
    hydrateJob?.cancel()
    persistJob?.cancel()
  }

  private fun updatePrefs(mutator: (LanternGuardrailsPreferences) -> LanternGuardrailsPreferences) {
    val nowMs = clockMs()
    val updated = synchronized(gate) {
      val cur = _state.value.state
      val nextPrefs = mutator(cur.preferences).copy(
        updatedAtUtcMs = maxOf(nowMs, cur.preferences.updatedAtUtcMs + 1L)
      ).sanitized()
      val next = cur.copy(preferences = nextPrefs).sanitized()
      publishLocked(next, _state.value.lastEvaluation)
      next
    }
    persistAsync(updated)
  }

  private fun markLatestPendingOutcomeLocked(
    cur: LanternGuardrailsState,
    outcome: LanternUserOutcome,
    nowMs: Long
  ): LanternGuardrailsState {
    val idx = cur.auditLog.indexOfFirst { !it.deleted && it.userOutcome == LanternUserOutcome.Pending.wire }
    val nextLog = if (idx >= 0) {
      cur.auditLog.mapIndexed { i, e ->
        if (i == idx) e.copy(userOutcome = outcome.wire, updatedAtUtcMs = maxOf(nowMs, e.updatedAtUtcMs + 1L)) else e
      }
    } else {
      listOf(
        LanternAuditEntry(
          entryId = "ln_${UUID.randomUUID().toString().replace("-", "").take(12)}",
          utcMs = nowMs,
          signalKind = LanternSignalKind.None.wire,
          severity = LanternSeverity.Advisory.wire,
          actionTaken = LanternActionTaken.RealityGroundingInjected.wire,
          userOutcome = outcome.wire,
          updatedAtUtcMs = nowMs,
          deleted = false
        )
      ) + cur.auditLog
    }
    return cur.copy(auditLog = nextLog).sanitized()
  }

  private fun publishLocked(nextState: LanternGuardrailsState, eval: LanternTurnEvaluation) {
    val nowMs = clockMs()
    val p = nextState.preferences
    val snoozed = p.snoozeUntilUtcMs > nowMs
    val mode = if (!p.enabled) {
      "Paused (Crisis Care Always On)"
    } else if (snoozed) {
      "Snoozed"
    } else {
      "Active (${LanternPosture.parse(p.posture).name})"
    }
    val summary = "$mode • ${nextState.totalTurnsAudited} turns • ${nextState.totalRepliesSoftened} softened • ${nextState.totalHumanCompassNudges} compass nudges"
    _state.value = LanternGuardrailsUiState(
      state = nextState,
      lastEvaluation = eval,
      statusSummary = summary,
      isSnoozed = snoozed
    )
  }

  private fun persistAsync(@Suppress("UNUSED_PARAMETER") nextState: LanternGuardrailsState) {
    persistJob = scope.launch(ioDispatcher) {
      persistMutex.withLock {
        val latest = synchronized(gate) { _state.value.state }
        runCatching { repository.saveLanternGuardrailsState(latest) }
      }
    }
  }
}

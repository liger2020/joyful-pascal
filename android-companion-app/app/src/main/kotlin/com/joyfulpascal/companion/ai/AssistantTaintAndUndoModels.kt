package com.joyfulpascal.companion.ai

/**
 * U14 Prompt-Injection Taint Provenance levels matching tests/golden/u14_vram_mcp_taint_vectors.json
 * and Desktop ContextTaintLevel 1:1. Lives in domain package `com.joyfulpascal.companion.ai`
 * to maintain a strictly acyclic package hierarchy (no ai -> ui.main imports).
 */
enum class ContextTaintLevel(val auditLabel: String, val isTainted: Boolean) {
  Clean("", false),
  UntrustedRagChunk("RAG_STUDY_CONTEXT", true),
  WatchAlongScreen("WATCH_ALONG_SCREEN", true),
  ExternalMcpOutput("EXTERNAL_MCP_OUTPUT", true),
  ClipboardInput("CLIPBOARD_INPUT", true);

  companion object {
    fun fromName(name: String): ContextTaintLevel {
      return entries.firstOrNull { it.name.equals(name.trim(), ignoreCase = true) } ?: Clean
    }
  }
}

data class AssistantTaintContext(
  val level: ContextTaintLevel = ContextTaintLevel.Clean,
  val sourceLabel: String = level.auditLabel,
  val provenanceSummary: String = ""
) {
  val isTainted: Boolean get() = level.isTainted

  companion object {
    val Clean = AssistantTaintContext(ContextTaintLevel.Clean, "", "")

    fun fromRag(provenance: String = "Injected local RAG study chunks") =
      AssistantTaintContext(ContextTaintLevel.UntrustedRagChunk, ContextTaintLevel.UntrustedRagChunk.auditLabel, provenance)

    fun fromWatchAlong(provenance: String = "Attached image or screen frame") =
      AssistantTaintContext(ContextTaintLevel.WatchAlongScreen, ContextTaintLevel.WatchAlongScreen.auditLabel, provenance)

    fun fromExternalMcp(provenance: String = "External tool output") =
      AssistantTaintContext(ContextTaintLevel.ExternalMcpOutput, ContextTaintLevel.ExternalMcpOutput.auditLabel, provenance)

    fun fromClipboard(provenance: String = "Clipboard input") =
      AssistantTaintContext(ContextTaintLevel.ClipboardInput, ContextTaintLevel.ClipboardInput.auditLabel, provenance)

    fun combine(a: AssistantTaintContext?, b: AssistantTaintContext?): AssistantTaintContext {
      if (a == null || !a.isTainted) return b ?: Clean
      if (b == null || !b.isTainted) return a
      val highest = if (a.level.ordinal >= b.level.ordinal) a.level else b.level
      val mergedLabel = if (a.sourceLabel.equals(b.sourceLabel, ignoreCase = true)) {
        a.sourceLabel
      } else {
        "${a.sourceLabel}+${b.sourceLabel}"
      }
      val mergedProv = listOf(a.provenanceSummary, b.provenanceSummary)
        .filter { it.isNotBlank() }
        .joinToString("; ")
      return AssistantTaintContext(highest, mergedLabel, mergedProv)
    }
  }
}

enum class McpTaintPolicyOutcome {
  AutoExecute,
  AskBeforeRun,
  AskBeforeRunWithDryRun,
  AskBeforeRunWithTaintWarningAndDryRun,
  Deny
}

data class McpTaintPolicyEvaluation(
  val outcome: McpTaintPolicyOutcome,
  val requiresConfirmation: Boolean,
  val taintDowngraded: Boolean
)

/**
 * Pure policy evaluator mirroring Desktop LocalMcpBridgeService.EvaluatePolicy and
 * tests/golden/u14_vram_mcp_taint_vectors.json 1:1.
 */
object McpTaintPolicyEvaluator {
  const val MAX_UNDO_ENTRIES = 32

  fun evaluate(
    scope: String,
    storedDecision: String,
    taint: AssistantTaintContext
  ): McpTaintPolicyEvaluation {
    if (storedDecision.equals("Deny", ignoreCase = true)) {
      return McpTaintPolicyEvaluation(McpTaintPolicyOutcome.Deny, requiresConfirmation = false, taintDowngraded = false)
    }

    val isWrite = scope.equals("ReadWrite", ignoreCase = true)
    if (isWrite) {
      return if (taint.isTainted) {
        McpTaintPolicyEvaluation(
          McpTaintPolicyOutcome.AskBeforeRunWithTaintWarningAndDryRun,
          requiresConfirmation = true,
          taintDowngraded = true
        )
      } else {
        McpTaintPolicyEvaluation(
          McpTaintPolicyOutcome.AskBeforeRunWithDryRun,
          requiresConfirmation = true,
          taintDowngraded = false
        )
      }
    }

    if (storedDecision.equals("AllowReadOnly", ignoreCase = true)) {
      return if (taint.isTainted) {
        McpTaintPolicyEvaluation(
          McpTaintPolicyOutcome.AskBeforeRun,
          requiresConfirmation = true,
          taintDowngraded = true
        )
      } else {
        McpTaintPolicyEvaluation(
          McpTaintPolicyOutcome.AutoExecute,
          requiresConfirmation = false,
          taintDowngraded = false
        )
      }
    }

    return McpTaintPolicyEvaluation(
      McpTaintPolicyOutcome.AskBeforeRun,
      requiresConfirmation = true,
      taintDowngraded = false
    )
  }

  fun buildDryRunPreview(proposal: AssistantActionProposal, taint: AssistantTaintContext): AssistantDryRunPreview {
    val (targetStore, diffLine, reversible) = when (proposal.kind) {
      AssistantActionKind.CreateReminder -> Triple(
        "Encrypted SQLite Reminders Vault",
        "+ Reminder: ${proposal.detailSummary}",
        true
      )
      AssistantActionKind.SaveQuickNote -> Triple(
        "Encrypted SQLite Quick Notes Vault",
        "+ Note: ${proposal.title} — ${proposal.noteBody.ifBlank { proposal.title }.take(80)}",
        true
      )
      AssistantActionKind.SetAlarm -> Triple(
        "Android AlarmClock Intent (User Confirmed)",
        "Open Alarm UI: ${proposal.detailSummary}",
        false
      )
      AssistantActionKind.SetTimer -> Triple(
        "Android AlarmClock Timer Intent",
        "Open Timer UI: ${proposal.detailSummary}",
        false
      )
      AssistantActionKind.AddCalendarEvent -> Triple(
        "Android CalendarContract Insert Intent",
        "Open Calendar UI: ${proposal.detailSummary}",
        false
      )
    }
    return AssistantDryRunPreview(
      toolName = "assistant.${proposal.kind.name}",
      targetStore = targetStore,
      diffPreview = diffLine,
      isReversible = reversible,
      taint = taint,
      requiresConfirmation = true
    )
  }
}

data class AssistantDryRunPreview(
  val toolName: String,
  val targetStore: String,
  val diffPreview: String,
  val isReversible: Boolean,
  val taint: AssistantTaintContext = AssistantTaintContext.Clean,
  val requiresConfirmation: Boolean = true
)

data class AssistantUndoEntry(
  val entryId: String,
  val timestampMs: Long,
  val kind: AssistantActionKind,
  val recordId: String,
  val summary: String,
  val taintLabel: String = "",
  val rolledBack: Boolean = false
)

package com.joyfulpascal.companion.ai

import kotlinx.serialization.Serializable

@Serializable
enum class AssistantActionKind {
  SetAlarm,
  SetTimer,
  CreateReminder,
  AddCalendarEvent,
  SaveQuickNote
}

/**
 * Local encrypted reminder aligned with companion_dto_v2.schema.json CompanionReminder fields.
 */
@Serializable
data class CompanionReminder(
  val id: String,
  val title: String,
  val dueAtMs: Long,
  val repeatIntervalMinutes: Int = 0,
  val enabled: Boolean = true,
  val updatedAtMs: Long = 0L,
  val deleted: Boolean = false
)

@Serializable
data class QuickNoteItem(
  val id: String,
  val title: String,
  val body: String,
  val createdAtMs: Long,
  val updatedAtMs: Long = createdAtMs,
  val deleted: Boolean = false,
  val pinned: Boolean = false
)

data class ChatHistoryPage(
  val messages: List<com.joyfulpascal.companion.data.ChatMessage>,
  val hasMoreOlder: Boolean,
  val totalCount: Int
)

@Serializable
data class AssistantVaultStore(
  val reminders: List<CompanionReminder> = emptyList(),
  val quickNotes: List<QuickNoteItem> = emptyList()
)

data class AssistantActionProposal(
  val id: String,
  val kind: AssistantActionKind,
  val title: String,
  val detailSummary: String,
  val alarmHour: Int = 0,
  val alarmMinute: Int = 0,
  val timerSeconds: Int = 0,
  val dueAtMs: Long = 0L,
  val repeatIntervalMinutes: Int = 0,
  val eventStartMs: Long = 0L,
  val eventDurationMinutes: Int = 60,
  val eventLocation: String = "",
  val noteBody: String = "",
  val source: String = "gemini_nano",
  val taint: AssistantTaintContext = AssistantTaintContext.Clean,
  val dryRunPreview: AssistantDryRunPreview? = null
)

data class AssistantActionExecutionResult(
  val success: Boolean,
  val summary: String,
  val savedReminder: CompanionReminder? = null,
  val savedNote: QuickNoteItem? = null
)

/**
 * Pure JVM-testable representation of an Android Intent launched for native AlarmClock / Calendar actions.
 */
data class AssistantIntentSpec(
  val action: String,
  val dataUri: String? = null,
  val stringExtras: Map<String, String> = emptyMap(),
  val intExtras: Map<String, Int> = emptyMap(),
  val longExtras: Map<String, Long> = emptyMap(),
  val booleanExtras: Map<String, Boolean> = emptyMap()
)

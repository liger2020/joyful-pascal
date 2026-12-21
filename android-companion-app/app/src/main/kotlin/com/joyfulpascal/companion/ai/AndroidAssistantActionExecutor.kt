package com.joyfulpascal.companion.ai

import android.content.ActivityNotFoundException
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.provider.AlarmClock
import android.provider.CalendarContract
import com.joyfulpascal.companion.data.DataRepository
import java.util.UUID

fun interface AssistantActionExecutor {
  fun execute(proposal: AssistantActionProposal, nowMs: Long): AssistantActionExecutionResult
}

/**
 * Executes 1-tap confirmed Personal Assistant v1 actions safely:
 * - SetAlarm / SetTimer -> native Android AlarmClock Intent (SKIP_UI = false for transparency)
 * - AddCalendarEvent -> native CalendarContract ACTION_INSERT Intent (zero runtime permissions)
 * - CreateReminder / SaveQuickNote -> fail-closed AES-256-GCM encrypted local vault
 */
class AndroidAssistantActionExecutor(
  private val context: Context,
  private val repository: DataRepository,
  private val intentLauncher: (AssistantIntentSpec) -> Result<Unit> = { spec -> launchAndroidIntent(context, spec) }
) : AssistantActionExecutor {

  companion object {
    const val CALENDAR_EVENTS_URI = "content://com.android.calendar/events"

    fun buildIntentSpec(proposal: AssistantActionProposal): AssistantIntentSpec? {
      return when (proposal.kind) {
        AssistantActionKind.SetAlarm -> AssistantIntentSpec(
          action = AlarmClock.ACTION_SET_ALARM,
          intExtras = mapOf(
            AlarmClock.EXTRA_HOUR to proposal.alarmHour.coerceIn(0, 23),
            AlarmClock.EXTRA_MINUTES to proposal.alarmMinute.coerceIn(0, 59)
          ),
          stringExtras = mapOf(
            AlarmClock.EXTRA_MESSAGE to proposal.title.take(PersonalAssistantActionParser.MAX_TITLE_LEN)
          ),
          booleanExtras = mapOf(AlarmClock.EXTRA_SKIP_UI to false)
        )

        AssistantActionKind.SetTimer -> AssistantIntentSpec(
          action = AlarmClock.ACTION_SET_TIMER,
          intExtras = mapOf(
            AlarmClock.EXTRA_LENGTH to proposal.timerSeconds.coerceIn(
              PersonalAssistantActionParser.MIN_TIMER_SECONDS,
              PersonalAssistantActionParser.MAX_TIMER_SECONDS
            )
          ),
          stringExtras = mapOf(
            AlarmClock.EXTRA_MESSAGE to proposal.title.take(PersonalAssistantActionParser.MAX_TITLE_LEN)
          ),
          booleanExtras = mapOf(AlarmClock.EXTRA_SKIP_UI to false)
        )

        AssistantActionKind.AddCalendarEvent -> {
          val startMs = proposal.eventStartMs.coerceAtLeast(0L)
          val durationMin = proposal.eventDurationMinutes.coerceIn(
            PersonalAssistantActionParser.MIN_EVENT_DURATION_MINUTES,
            PersonalAssistantActionParser.MAX_EVENT_DURATION_MINUTES
          )
          val endMs = startMs + durationMin * 60_000L
          val strings = LinkedHashMap<String, String>()
          strings[CalendarContract.Events.TITLE] = proposal.title.take(PersonalAssistantActionParser.MAX_TITLE_LEN)
          if (proposal.eventLocation.isNotBlank()) {
            strings[CalendarContract.Events.EVENT_LOCATION] = proposal.eventLocation.take(PersonalAssistantActionParser.MAX_LOCATION_LEN)
          }
          AssistantIntentSpec(
            action = Intent.ACTION_INSERT,
            dataUri = CALENDAR_EVENTS_URI,
            stringExtras = strings,
            longExtras = mapOf(
              CalendarContract.EXTRA_EVENT_BEGIN_TIME to startMs,
              CalendarContract.EXTRA_EVENT_END_TIME to endMs
            )
          )
        }

        AssistantActionKind.CreateReminder,
        AssistantActionKind.SaveQuickNote -> null
      }
    }

    private fun launchAndroidIntent(context: Context, spec: AssistantIntentSpec): Result<Unit> {
      return try {
        val intent = Intent(spec.action).apply {
          if (spec.dataUri != null) {
            data = if (spec.dataUri == CALENDAR_EVENTS_URI) {
              CalendarContract.Events.CONTENT_URI
            } else {
              Uri.parse(spec.dataUri)
            }
          }
          for ((k, v) in spec.stringExtras) putExtra(k, v)
          for ((k, v) in spec.intExtras) putExtra(k, v)
          for ((k, v) in spec.longExtras) putExtra(k, v)
          for ((k, v) in spec.booleanExtras) putExtra(k, v)
          addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
        }
        if (intent.resolveActivity(context.packageManager) == null) {
          return Result.failure(ActivityNotFoundException("No compatible Android app installed for ${spec.action}"))
        }
        context.startActivity(intent)
        Result.success(Unit)
      } catch (e: ActivityNotFoundException) {
        Result.failure(e)
      } catch (e: SecurityException) {
        Result.failure(e)
      } catch (e: Exception) {
        Result.failure(e)
      }
    }
  }

  override fun execute(proposal: AssistantActionProposal, nowMs: Long): AssistantActionExecutionResult {
    return when (proposal.kind) {
      AssistantActionKind.SetAlarm,
      AssistantActionKind.SetTimer,
      AssistantActionKind.AddCalendarEvent -> {
        val spec = buildIntentSpec(proposal)
          ?: return AssistantActionExecutionResult(false, "Unable to build action intent for ${proposal.kind}")
        val launched = intentLauncher(spec)
        if (launched.isSuccess) {
          AssistantActionExecutionResult(true, "Opened Android app: ${proposal.detailSummary}")
        } else {
          val reason = launched.exceptionOrNull()?.message ?: "no handler app available"
          AssistantActionExecutionResult(false, "Could not launch ${proposal.kind}: $reason")
        }
      }

      AssistantActionKind.CreateReminder -> {
        val reminder = CompanionReminder(
          id = "rem_${UUID.randomUUID().toString().take(8)}",
          title = proposal.title,
          dueAtMs = if (proposal.dueAtMs > 0L) proposal.dueAtMs else nowMs + 30L * 60_000L,
          repeatIntervalMinutes = proposal.repeatIntervalMinutes.coerceIn(0, PersonalAssistantActionParser.MAX_REPEAT_INTERVAL_MINUTES),
          enabled = true,
          updatedAtMs = nowMs,
          deleted = false
        )
        repository.addAssistantReminder(reminder)
        AssistantActionExecutionResult(
          success = true,
          summary = "Saved encrypted reminder: ${proposal.detailSummary}",
          savedReminder = reminder
        )
      }

      AssistantActionKind.SaveQuickNote -> {
        val note = QuickNoteItem(
          id = "note_${UUID.randomUUID().toString().take(8)}",
          title = proposal.title,
          body = proposal.noteBody.ifBlank { proposal.title },
          createdAtMs = nowMs,
          updatedAtMs = nowMs,
          deleted = false,
          pinned = false
        )
        repository.addAssistantQuickNote(note)
        AssistantActionExecutionResult(
          success = true,
          summary = "Saved encrypted quick note: \"${note.title}\"",
          savedNote = note
        )
      }
    }
  }
}

package com.joyfulpascal.companion.ui.components

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.defaultMinSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Alarm
import androidx.compose.material.icons.filled.Check
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.DeleteOutline
import androidx.compose.material.icons.filled.EditNote
import androidx.compose.material.icons.filled.Event
import androidx.compose.material.icons.filled.NotificationsActive
import androidx.compose.material.icons.filled.Timer
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.joyfulpascal.companion.ai.AssistantActionKind
import com.joyfulpascal.companion.ai.AssistantActionProposal
import com.joyfulpascal.companion.ai.CompanionReminder
import com.joyfulpascal.companion.ai.QuickNoteItem
import com.joyfulpascal.companion.ui.theme.GlassBg
import com.joyfulpascal.companion.ui.theme.GlassCardBg
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.RoyalBlue
import com.joyfulpascal.companion.ui.theme.TextMuted
import com.joyfulpascal.companion.ui.theme.TextPrimary
import java.time.Instant
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.util.Locale

private val REMINDER_DATE_FMT = DateTimeFormatter.ofPattern("MMM d, HH:mm", Locale.US)

private fun iconForKind(kind: AssistantActionKind): ImageVector = when (kind) {
  AssistantActionKind.SetAlarm -> Icons.Default.Alarm
  AssistantActionKind.SetTimer -> Icons.Default.Timer
  AssistantActionKind.CreateReminder -> Icons.Default.NotificationsActive
  AssistantActionKind.AddCalendarEvent -> Icons.Default.Event
  AssistantActionKind.SaveQuickNote -> Icons.Default.EditNote
}

private fun badgeForKind(kind: AssistantActionKind): String = when (kind) {
  AssistantActionKind.SetAlarm -> "Alarm"
  AssistantActionKind.SetTimer -> "Timer"
  AssistantActionKind.CreateReminder -> "Reminder"
  AssistantActionKind.AddCalendarEvent -> "Calendar Event"
  AssistantActionKind.SaveQuickNote -> "Quick Note"
}

private fun confirmLabelForKind(kind: AssistantActionKind): String = when (kind) {
  AssistantActionKind.SetAlarm -> "Set Alarm"
  AssistantActionKind.SetTimer -> "Start Timer"
  AssistantActionKind.CreateReminder -> "Save Reminder"
  AssistantActionKind.AddCalendarEvent -> "Open Calendar"
  AssistantActionKind.SaveQuickNote -> "Save Note"
}

@Composable
fun AssistantActionConfirmCard(
  proposal: AssistantActionProposal,
  onConfirm: () -> Unit,
  onDismiss: () -> Unit,
  modifier: Modifier = Modifier
) {
  val badge = badgeForKind(proposal.kind)
  val confirmText = confirmLabelForKind(proposal.kind)
  val isTainted = proposal.taint.isTainted
  val borderColor = if (isTainted) Color(0xFFF59E0B).copy(alpha = 0.85f) else MintAccent.copy(alpha = 0.65f)

  Surface(
    color = GlassBg,
    shape = RoundedCornerShape(16.dp),
    border = BorderStroke(1.dp, borderColor),
    modifier = modifier.fillMaxWidth()
  ) {
    Column(
      modifier = Modifier.padding(horizontal = 12.dp, vertical = 10.dp),
      verticalArrangement = Arrangement.spacedBy(8.dp)
    ) {
      if (isTainted) {
        Surface(
          color = Color(0xFF451A03).copy(alpha = 0.85f),
          shape = RoundedCornerShape(8.dp),
          border = BorderStroke(1.dp, Color(0xFFF59E0B).copy(alpha = 0.7f)),
          modifier = Modifier.fillMaxWidth()
        ) {
          Text(
            text = "TAINT FIREWALL [${proposal.taint.sourceLabel}]: ${proposal.taint.provenanceSummary.ifBlank { "Untrusted context active" }}. Verify before confirming.",
            color = Color(0xFFFCD34D),
            fontSize = 10.5.sp,
            fontWeight = FontWeight.SemiBold,
            modifier = Modifier.padding(horizontal = 8.dp, vertical = 5.dp)
          )
        }
      }

      Row(
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(8.dp),
        modifier = Modifier.fillMaxWidth()
      ) {
        Icon(
          imageVector = iconForKind(proposal.kind),
          contentDescription = null,
          tint = if (isTainted) Color(0xFFFBBF24) else MintAccent,
          modifier = Modifier.size(20.dp)
        )
        Column(modifier = Modifier.weight(1f)) {
          Text(
            text = "Assistant Action • $badge (1-Tap Confirm)",
            color = if (isTainted) Color(0xFFFBBF24) else MintAccent,
            fontSize = 11.sp,
            fontWeight = FontWeight.Bold
          )
          Text(
            text = proposal.detailSummary,
            color = TextPrimary,
            fontSize = 13.sp,
            fontWeight = FontWeight.Medium,
            maxLines = 2,
            overflow = TextOverflow.Ellipsis
          )
          proposal.dryRunPreview?.let { preview ->
            Text(
              text = "Dry-Run (${preview.targetStore}): ${preview.diffPreview}",
              color = TextMuted,
              fontSize = 10.5.sp,
              maxLines = 2,
              overflow = TextOverflow.Ellipsis
            )
          }
        }
      }

      Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.spacedBy(8.dp)
      ) {
        OutlinedButton(
          onClick = onDismiss,
          border = BorderStroke(1.dp, Color.White.copy(alpha = 0.25f)),
          contentPadding = PaddingValues(horizontal = 12.dp, vertical = 8.dp),
          modifier = Modifier
            .weight(1f)
            .defaultMinSize(minHeight = 48.dp)
            .semantics { contentDescription = "Dismiss suggested $badge action" }
        ) {
          Icon(Icons.Default.Close, contentDescription = null, tint = TextMuted, modifier = Modifier.size(16.dp))
          Spacer(modifier = Modifier.width(4.dp))
          Text("Dismiss", color = TextPrimary, fontSize = 12.5.sp)
        }

        Button(
          onClick = onConfirm,
          colors = ButtonDefaults.buttonColors(containerColor = RoyalBlue),
          contentPadding = PaddingValues(horizontal = 12.dp, vertical = 8.dp),
          modifier = Modifier
            .weight(1.3f)
            .defaultMinSize(minHeight = 48.dp)
            .semantics { contentDescription = "Confirm and execute $badge: ${proposal.detailSummary}" }
        ) {
          Icon(Icons.Default.Check, contentDescription = null, tint = Color.White, modifier = Modifier.size(16.dp))
          Spacer(modifier = Modifier.width(4.dp))
          Text(confirmText, color = Color.White, fontSize = 12.5.sp, fontWeight = FontWeight.SemiBold)
        }
      }
    }
  }
}

@Composable
fun AssistantVaultSectionCard(
  reminders: List<CompanionReminder>,
  quickNotes: List<QuickNoteItem>,
  onToggleReminder: (String) -> Unit,
  onDeleteReminder: (String) -> Unit,
  onDeleteQuickNote: (String) -> Unit
) {
  Surface(
    color = GlassCardBg,
    shape = RoundedCornerShape(14.dp),
    border = BorderStroke(1.dp, MintAccent.copy(alpha = 0.28f))
  ) {
    Column(
      modifier = Modifier
        .fillMaxWidth()
        .padding(12.dp),
      verticalArrangement = Arrangement.spacedBy(8.dp)
    ) {
      Text(
        text = "Personal Assistant Vault (${reminders.size} Reminders • ${quickNotes.size} Notes)",
        color = TextPrimary,
        fontSize = 13.sp,
        fontWeight = FontWeight.Bold
      )
      Text(
        text = "Encrypted locally with AES-256-GCM (SQLite v3) and synced bidirectionally with Desktop over Encrypted LAN.",
        color = TextMuted,
        fontSize = 11.5.sp
      )

      if (reminders.isNotEmpty()) {
        Text("Reminders", color = MintAccent, fontSize = 11.5.sp, fontWeight = FontWeight.SemiBold)
        reminders.take(20).forEach { rem ->
          val whenLabel = runCatching {
            Instant.ofEpochMilli(rem.dueAtMs).atZone(ZoneId.systemDefault()).format(REMINDER_DATE_FMT)
          }.getOrDefault("")
          Row(
            modifier = Modifier.fillMaxWidth(),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(6.dp)
          ) {
            Column(modifier = Modifier.weight(1f)) {
              Text(rem.title, color = TextPrimary, fontSize = 12.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
              if (whenLabel.isNotEmpty()) {
                Text(whenLabel, color = TextMuted, fontSize = 10.5.sp)
              }
            }
            Switch(
              checked = rem.enabled,
              onCheckedChange = { onToggleReminder(rem.id) }
            )
            IconButton(
              onClick = { onDeleteReminder(rem.id) },
              modifier = Modifier.size(48.dp)
            ) {
              Icon(
                Icons.Default.DeleteOutline,
                contentDescription = "Delete reminder ${rem.title}",
                tint = TextMuted,
                modifier = Modifier.size(18.dp)
              )
            }
          }
        }
      }

      if (reminders.isNotEmpty() && quickNotes.isNotEmpty()) {
        HorizontalDivider(color = Color.White.copy(alpha = 0.08f))
      }

      if (quickNotes.isNotEmpty()) {
        Text("Quick Notes", color = MintAccent, fontSize = 11.5.sp, fontWeight = FontWeight.SemiBold)
        quickNotes.take(20).forEach { note ->
          Row(
            modifier = Modifier.fillMaxWidth(),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(6.dp)
          ) {
            Column(modifier = Modifier.weight(1f)) {
              Text(note.title, color = TextPrimary, fontSize = 12.sp, fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis)
              Text(note.body, color = TextMuted, fontSize = 11.sp, maxLines = 2, overflow = TextOverflow.Ellipsis)
            }
            IconButton(
              onClick = { onDeleteQuickNote(note.id) },
              modifier = Modifier.size(48.dp)
            ) {
              Icon(
                Icons.Default.DeleteOutline,
                contentDescription = "Delete quick note ${note.title}",
                tint = TextMuted,
                modifier = Modifier.size(18.dp)
              )
            }
          }
        }
      }
    }
  }
}

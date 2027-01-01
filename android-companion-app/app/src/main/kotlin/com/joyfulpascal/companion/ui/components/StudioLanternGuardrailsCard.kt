package com.joyfulpascal.companion.ui.components

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.joyfulpascal.companion.ai.LanternGuardrailsSolver
import com.joyfulpascal.companion.ai.LanternPosture
import com.joyfulpascal.companion.ui.main.LanternGuardrailsUiState
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.TextMuted
import com.joyfulpascal.companion.ui.theme.TextPrimary

/**
 * Round 1 (#24 / F5): Wellbeing & Agency Dashboard card for Lantern Guardrails inside Studio Tab 2.
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun StudioLanternGuardrailsCard(
  uiState: LanternGuardrailsUiState,
  onToggleEnabled: (Boolean) -> Unit,
  onSelectPosture: (LanternPosture) -> Unit,
  onToggleAntiManipulation: (Boolean) -> Unit,
  onToggleHumanCompass: (Boolean) -> Unit,
  onToggleLocalReflection: (Boolean) -> Unit,
  onToggleSnooze: () -> Unit,
  onCycleQuietHours: () -> Unit,
  onAdjustMarathon: (Int) -> Unit,
  onRecordBreak: () -> Unit,
  onRecordReachedOut: () -> Unit,
  onClearAuditLog: () -> Unit
) {
  val prefs = uiState.state.preferences
  val activePosture = LanternPosture.parse(prefs.posture)
  val activeAudit = uiState.state.auditLog.filterNot { it.deleted }.take(4)

  StudioSectionCard(borderColor = Color(0xFFF43F5E).copy(alpha = 0.28f)) {
    StudioCardHeader(
      title = "F5 Lantern Guardrails • Agency",
      titleColor = Color(0xFFFDA4AF),
      trailing = {
        StudioFilterChip(
          label = if (uiState.isSnoozed) "Resume" else "Snooze 1h",
          selected = uiState.isSnoozed,
          onClick = onToggleSnooze,
          enforceMinTouchTarget = false,
          selectedContainerColor = Color(0xFFF59E0B).copy(alpha = 0.28f),
          selectedLabelColor = Color(0xFFFDE68A)
        )
      }
    )

    Text(
      text = uiState.statusSummary,
      color = TextPrimary,
      fontSize = 11.5.sp,
      fontWeight = FontWeight.SemiBold
    )

    val insight = uiState.lastEvaluation.compassPromptSuggestion
      .ifBlank { uiState.lastEvaluation.reasonSummary }
      .ifBlank { "Healthy balanced cadence — locally owned, zero cloud telemetry." }
    Text(
      text = insight,
      color = MintAccent,
      fontSize = 11.sp,
      lineHeight = 15.sp
    )

    StudioToggleRow(
      title = "Healthy-Attachment & Agency Guardrails",
      checked = prefs.enabled,
      onCheckedChange = onToggleEnabled
    )

    StudioChipGroup {
      LanternPosture.entries.forEach { posture ->
        StudioFilterChip(
          label = posture.name,
          selected = posture == activePosture,
          onClick = { onSelectPosture(posture) },
          enforceMinTouchTarget = false,
          selectedContainerColor = MintAccent.copy(alpha = 0.25f),
          selectedLabelColor = MintAccent
        )
      }
    }

    StudioToggleRow(
      title = "Anti-Manipulation Reply Audit",
      checked = prefs.antiManipulationAuditEnabled,
      onCheckedChange = onToggleAntiManipulation,
      titleColor = TextMuted,
      titleFontSize = 11.sp
    )

    StudioToggleRow(
      title = "Human-Connection Compass Prompts",
      checked = prefs.humanConnectionCompassEnabled,
      onCheckedChange = onToggleHumanCompass,
      titleColor = TextMuted,
      titleFontSize = 11.sp
    )

    StudioToggleRow(
      title = "Optional <=150-Tok Local Reflection",
      checked = prefs.localReflectionPassEnabled,
      onCheckedChange = onToggleLocalReflection,
      titleColor = TextMuted,
      titleFontSize = 11.sp
    )

    val quietLabel = if (prefs.quietHoursStartHour == prefs.quietHoursEndHour) {
      "Quiet Hours: Off"
    } else {
      String.format(java.util.Locale.US, "Quiet Hours: %02d:00–%02d:00", prefs.quietHoursStartHour, prefs.quietHoursEndHour)
    }
    Row(
      modifier = Modifier.fillMaxWidth(),
      horizontalArrangement = Arrangement.SpaceBetween,
      verticalAlignment = Alignment.CenterVertically
    ) {
      Text(
        text = "$quietLabel • Check-in: ${prefs.marathonMinutesThreshold}m",
        color = TextPrimary,
        fontSize = 11.sp,
        modifier = Modifier.weight(1f)
      )
      Row(horizontalArrangement = Arrangement.spacedBy(4.dp)) {
        OutlinedButton(onClick = onCycleQuietHours, contentPadding = PaddingValues(horizontal = 8.dp, vertical = 2.dp)) {
          Text("Hours", fontSize = 10.5.sp)
        }
        OutlinedButton(onClick = { onAdjustMarathon(-15) }, contentPadding = PaddingValues(horizontal = 8.dp, vertical = 2.dp)) {
          Text("-15m", fontSize = 10.5.sp)
        }
        OutlinedButton(onClick = { onAdjustMarathon(15) }, contentPadding = PaddingValues(horizontal = 8.dp, vertical = 2.dp)) {
          Text("+15m", fontSize = 10.5.sp)
        }
      }
    }

    StudioChipGroup {
      OutlinedButton(onClick = onRecordBreak, contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp)) {
        Text("Took Break", fontSize = 11.sp, color = MintAccent)
      }
      OutlinedButton(onClick = onRecordReachedOut, contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp)) {
        Text("Called Friend", fontSize = 11.sp)
      }
      OutlinedButton(onClick = onClearAuditLog, contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp)) {
        Text("Clear Log", fontSize = 11.sp, color = Color(0xFFFDE68A))
      }
    }

    HorizontalDivider(color = Color.White.copy(alpha = 0.08f))
    if (activeAudit.isEmpty()) {
      Text(
        text = "PII-Free Local Audit Log: No guardrail interventions recorded.",
        color = TextMuted,
        fontSize = 10.5.sp
      )
    } else {
      Text(
        text = "PII-Free Local Audit Log:\n" + activeAudit.joinToString("\n") {
          "• ${it.signalKind} -> ${it.actionTaken} [${it.userOutcome}]"
        },
        color = TextMuted,
        fontSize = 10.5.sp,
        lineHeight = 14.sp
      )
    }

    Text(
      text = LanternGuardrailsSolver.NON_MEDICAL_WELLNESS_NOTICE,
      color = TextMuted.copy(alpha = 0.85f),
      fontSize = 10.sp,
      lineHeight = 13.sp
    )
  }
}

package com.joyfulpascal.companion.ui.components

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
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
import com.joyfulpascal.companion.ui.theme.GlassCardBg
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

  Surface(
    color = GlassCardBg,
    shape = RoundedCornerShape(14.dp),
    border = BorderStroke(1.dp, Color(0xFFF43F5E).copy(alpha = 0.28f))
  ) {
    Column(
      modifier = Modifier.padding(12.dp),
      verticalArrangement = Arrangement.spacedBy(8.dp)
    ) {
      Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically
      ) {
        Text(
          text = "F5 Lantern Guardrails • Agency",
          color = Color(0xFFFDA4AF),
          fontSize = 13.sp,
          fontWeight = FontWeight.Bold,
          modifier = Modifier.weight(1f)
        )
        FilterChip(
          selected = uiState.isSnoozed,
          onClick = onToggleSnooze,
          label = { Text(if (uiState.isSnoozed) "Resume" else "Snooze 1h", fontSize = 11.sp) },
          colors = FilterChipDefaults.filterChipColors(
            selectedContainerColor = Color(0xFFF59E0B).copy(alpha = 0.28f),
            selectedLabelColor = Color(0xFFFDE68A)
          )
        )
      }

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

      Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically
      ) {
        Text(
          text = "Healthy-Attachment & Agency Guardrails",
          color = TextPrimary,
          fontSize = 11.5.sp,
          modifier = Modifier.weight(1f)
        )
        Switch(checked = prefs.enabled, onCheckedChange = onToggleEnabled)
      }

      FlowRow(
        horizontalArrangement = Arrangement.spacedBy(6.dp),
        verticalArrangement = Arrangement.spacedBy(4.dp)
      ) {
        LanternPosture.entries.forEach { posture ->
          FilterChip(
            selected = posture == activePosture,
            onClick = { onSelectPosture(posture) },
            label = { Text(posture.name, fontSize = 11.sp) },
            colors = FilterChipDefaults.filterChipColors(
              selectedContainerColor = MintAccent.copy(alpha = 0.25f),
              selectedLabelColor = MintAccent
            )
          )
        }
      }

      Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically
      ) {
        Text("Anti-Manipulation Reply Audit", color = TextMuted, fontSize = 11.sp, modifier = Modifier.weight(1f))
        Switch(checked = prefs.antiManipulationAuditEnabled, onCheckedChange = onToggleAntiManipulation)
      }

      Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically
      ) {
        Text("Human-Connection Compass Prompts", color = TextMuted, fontSize = 11.sp, modifier = Modifier.weight(1f))
        Switch(checked = prefs.humanConnectionCompassEnabled, onCheckedChange = onToggleHumanCompass)
      }

      Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically
      ) {
        Text("Optional <=150-Tok Local Reflection", color = TextMuted, fontSize = 11.sp, modifier = Modifier.weight(1f))
        Switch(checked = prefs.localReflectionPassEnabled, onCheckedChange = onToggleLocalReflection)
      }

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

      FlowRow(
        horizontalArrangement = Arrangement.spacedBy(6.dp),
        verticalArrangement = Arrangement.spacedBy(4.dp)
      ) {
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
}

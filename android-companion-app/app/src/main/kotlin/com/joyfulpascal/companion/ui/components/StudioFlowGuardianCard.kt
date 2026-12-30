package com.joyfulpascal.companion.ui.components

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.joyfulpascal.companion.ai.FlowManualOverride
import com.joyfulpascal.companion.ui.main.FlowGuardianUiState
import com.joyfulpascal.companion.ui.theme.GlassCardBg
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.TextMuted
import com.joyfulpascal.companion.ui.theme.TextPrimary
import java.util.Locale

/**
 * Round 3 (#14 / C2): Deep-Work Flow Guardian card mounted inside Studio Tab 1 (Rig & Expressions).
 * Disarmed on boot; drives Live Score percussion softening, cel-safe warmth, calm SippingTea pose,
 * and PII-free Glance Widget shield badge synced over U18 v3 LAN Mesh.
 */
@Composable
fun StudioFlowGuardianCard(
  uiState: FlowGuardianUiState,
  onToggleArmed: (Boolean) -> Unit,
  onManualOverride: (FlowManualOverride) -> Unit,
  onReleaseShield: () -> Unit,
  onToggleSoftenSoundscape: (Boolean) -> Unit,
  onToggleAutoSipTea: (Boolean) -> Unit,
  onAddAllowlistProcess: (String) -> Unit,
  onRemoveAllowlistProcess: (String) -> Unit
) {
  val prefs = uiState.preferences
  val eval = uiState.evaluation
  var processDraft by rememberSaveable { mutableStateOf("") }

  Surface(
    color = GlassCardBg,
    shape = RoundedCornerShape(14.dp),
    border = BorderStroke(1.dp, MintAccent.copy(alpha = 0.28f))
  ) {
    Column(
      modifier = Modifier.padding(12.dp),
      verticalArrangement = Arrangement.spacedBy(8.dp)
    ) {
      Text(
        text = "C2 Deep-Work Flow Guardian • Flow Shield",
        color = MintAccent,
        fontSize = 13.sp,
        fontWeight = FontWeight.Bold
      )

      Text(
        text = uiState.statusSummary,
        color = if (uiState.isArmed) MintAccent else TextMuted,
        fontSize = 11.5.sp,
        fontWeight = FontWeight.SemiBold
      )

      Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically
      ) {
        Text(
          text = "Arm Flow Shield (Disarmed On Boot)",
          color = TextPrimary,
          fontSize = 11.5.sp,
          modifier = Modifier.weight(1f)
        )
        Switch(checked = uiState.isArmed, onCheckedChange = onToggleArmed)
      }

      Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.spacedBy(6.dp)
      ) {
        OutlinedButton(
          onClick = { onManualOverride(FlowManualOverride.ForceShield) },
          contentPadding = PaddingValues(horizontal = 8.dp, vertical = 4.dp),
          modifier = Modifier.weight(1f)
        ) {
          Text("Shield Flow", fontSize = 11.sp, color = MintAccent)
        }
        OutlinedButton(
          onClick = { onManualOverride(FlowManualOverride.ForceCalmRecovery) },
          contentPadding = PaddingValues(horizontal = 8.dp, vertical = 4.dp),
          modifier = Modifier.weight(1f)
        ) {
          Text("Sip Tea", fontSize = 11.sp, color = Color(0xFFFDE68A))
        }
        OutlinedButton(
          onClick = onReleaseShield,
          contentPadding = PaddingValues(horizontal = 8.dp, vertical = 4.dp),
          modifier = Modifier.weight(1f)
        ) {
          Text("Release", fontSize = 11.sp)
        }
      }

      Text(
        text = eval.reasonSummary,
        color = TextPrimary.copy(alpha = 0.9f),
        fontSize = 11.sp,
        lineHeight = 15.sp
      )

      Text(
        text = String.format(
          Locale.US,
          "Live Score Strip %.0f%% • Warmth %dK • Protected Streak %dm (Widget Synced)",
          eval.drumStrip01 * 100f,
          eval.ambientHearthKelvin,
          uiState.widgetSnapshot.protectedStreakMinutes
        ),
        color = TextMuted,
        fontSize = 10.5.sp
      )

      Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically
      ) {
        Text("Live Score Drum Strip & Warm Pads", color = TextMuted, fontSize = 11.sp, modifier = Modifier.weight(1f))
        Switch(checked = prefs.autoSoftenSoundscape, onCheckedChange = onToggleSoftenSoundscape)
      }

      Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically
      ) {
        Text("Calm Tea Recovery Pose (ASMR-Safe)", color = TextMuted, fontSize = 11.sp, modifier = Modifier.weight(1f))
        Switch(checked = prefs.autoSipTeaOnRecovery, onCheckedChange = onToggleAutoSipTea)
      }

      Text(
        text = "Fail-Closed Allowlist (${prefs.allowedProcesses.size}): " +
          if (prefs.allowedProcesses.isEmpty()) "(empty)" else prefs.allowedProcesses.joinToString(", "),
        color = TextMuted,
        fontSize = 10.5.sp
      )

      Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.spacedBy(6.dp),
        verticalAlignment = Alignment.CenterVertically
      ) {
        OutlinedTextField(
          value = processDraft,
          onValueChange = { processDraft = it.take(48) },
          singleLine = true,
          label = { Text("Process (e.g. code.exe)", fontSize = 10.sp) },
          modifier = Modifier.weight(1f)
        )
        OutlinedButton(
          onClick = {
            if (processDraft.isNotBlank()) {
              onAddAllowlistProcess(processDraft)
              processDraft = ""
            }
          },
          contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp)
        ) { Text("+", fontSize = 12.sp) }
        OutlinedButton(
          onClick = {
            if (processDraft.isNotBlank()) {
              onRemoveAllowlistProcess(processDraft)
              processDraft = ""
            }
          },
          contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp)
        ) { Text("-", fontSize = 12.sp) }
      }
    }
  }
}

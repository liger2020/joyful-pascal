package com.joyfulpascal.companion.ui.components

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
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
import androidx.compose.material3.OutlinedButton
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
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.joyfulpascal.companion.ai.GentleSenseSensitivityProfile
import com.joyfulpascal.companion.ai.GentleSenseSolver
import com.joyfulpascal.companion.ui.main.GentleSenseUiState
import com.joyfulpascal.companion.ui.theme.GlassCardBg
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.TextMuted
import com.joyfulpascal.companion.ui.theme.TextPrimary
import java.util.Locale

/**
 * Round 2 (#23 / F4): Gentle Sense Fatigue Guardian card inside Studio Tab 2 (Nano & Privacy).
 * Features opt-in master toggle (OFF by default), 4 independent per-signal kill switches,
 * neurodivergent-friendly sensitivity profiles, 1-tap RAM purge, and expandable glass-box
 * "Why did you notice?" attribution drawer.
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun StudioGentleSenseCard(
  uiState: GentleSenseUiState,
  onToggleMasterOptIn: (Boolean) -> Unit,
  onToggleVocalProsody: (Boolean) -> Unit,
  onToggleCadenceTimestamps: (Boolean) -> Unit,
  onToggleFeedMoodWeather: (Boolean) -> Unit,
  onToggleGentleNudges: (Boolean) -> Unit,
  onSelectProfile: (GentleSenseSensitivityProfile) -> Unit,
  onPurgeRam: () -> Unit,
  onCalibrateBaseline: () -> Unit
) {
  val prefs = uiState.preferences
  val eval = uiState.evaluation
  val activeProfile = GentleSenseSensitivityProfile.parse(prefs.sensitivityProfile)
  var showWhyInspector by rememberSaveable { mutableStateOf(false) }

  Surface(
    color = GlassCardBg,
    shape = RoundedCornerShape(14.dp),
    border = BorderStroke(1.dp, Color(0xFFF59E0B).copy(alpha = 0.30f))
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
          text = "F4 Gentle Sense • Local DSP",
          color = Color(0xFFFDE68A),
          fontSize = 13.sp,
          fontWeight = FontWeight.Bold,
          modifier = Modifier.weight(1f)
        )
        OutlinedButton(
          onClick = onPurgeRam,
          contentPadding = PaddingValues(horizontal = 10.dp, vertical = 2.dp)
        ) {
          Text("Purge RAM", fontSize = 10.5.sp, color = Color(0xFFFDA4AF))
        }
      }

      Text(
        text = uiState.statusSummary,
        color = if (prefs.masterOptIn) MintAccent else TextMuted,
        fontSize = 11.5.sp,
        fontWeight = FontWeight.SemiBold
      )

      Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically
      ) {
        Text(
          text = "Enable Gentle Sense (RAM-Only Opt-In)",
          color = TextPrimary,
          fontSize = 11.5.sp,
          modifier = Modifier.weight(1f)
        )
        Switch(checked = prefs.masterOptIn, onCheckedChange = onToggleMasterOptIn)
      }

      Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically
      ) {
        Text("Vocal Prosody Pitch/RMS (No Audio Saved)", color = TextMuted, fontSize = 11.sp, modifier = Modifier.weight(1f))
        Switch(checked = prefs.vocalProsodyEnabled, onCheckedChange = onToggleVocalProsody)
      }

      Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically
      ) {
        Text("Burst/Pause Timestamps (Zero Keystrokes)", color = TextMuted, fontSize = 11.sp, modifier = Modifier.weight(1f))
        Switch(checked = prefs.cadenceTimestampsEnabled, onCheckedChange = onToggleCadenceTimestamps)
      }

      Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically
      ) {
        Text("Feed C14 Mood Weather & Desk Warmth", color = TextMuted, fontSize = 11.sp, modifier = Modifier.weight(1f))
        Switch(checked = prefs.feedMoodWeatherEnabled, onCheckedChange = onToggleFeedMoodWeather)
      }

      Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically
      ) {
        Text("Gentle Break Suggestions", color = TextMuted, fontSize = 11.sp, modifier = Modifier.weight(1f))
        Switch(checked = prefs.gentleBreakNudgesEnabled, onCheckedChange = onToggleGentleNudges)
      }

      FlowRow(
        horizontalArrangement = Arrangement.spacedBy(6.dp),
        verticalArrangement = Arrangement.spacedBy(4.dp)
      ) {
        val labels = mapOf(
          GentleSenseSensitivityProfile.Standard to "Standard",
          GentleSenseSensitivityProfile.WideCadence to "Wide (ND)",
          GentleSenseSensitivityProfile.QuietMinimal to "Quiet"
        )
        GentleSenseSensitivityProfile.entries.forEach { prof ->
          FilterChip(
            selected = prof == activeProfile,
            onClick = { onSelectProfile(prof) },
            label = { Text(labels[prof] ?: prof.name, fontSize = 11.sp) },
            colors = FilterChipDefaults.filterChipColors(
              selectedContainerColor = MintAccent.copy(alpha = 0.25f),
              selectedLabelColor = MintAccent
            )
          )
        }
      }

      Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.spacedBy(6.dp)
      ) {
        OutlinedButton(
          onClick = { showWhyInspector = !showWhyInspector },
          contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp),
          modifier = Modifier.weight(1f)
        ) {
          Text(
            text = if (showWhyInspector) "Why did you notice? ▴" else "Why did you notice? ▾",
            fontSize = 11.sp,
            color = MintAccent
          )
        }
        OutlinedButton(
          onClick = onCalibrateBaseline,
          contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp)
        ) {
          Text("Calibrate", fontSize = 11.sp)
        }
      }

      if (showWhyInspector) {
        Column(
          modifier = Modifier
            .fillMaxWidth()
            .clip(RoundedCornerShape(10.dp))
            .background(Color(0xFF0B1120))
            .padding(10.dp),
          verticalArrangement = Arrangement.spacedBy(4.dp)
        ) {
          Text(
            text = eval.glassBoxSummary,
            color = MintAccent,
            fontSize = 11.sp,
            lineHeight = 15.sp
          )
          Text(
            text = String.format(
              Locale.US,
              "Factors: Vocal %.0f%% • Cadence %.0f%% • Session %.0f%% • Night %.0f%% (RAM: %dv / %dc)",
              eval.vocalFlatness01 * 100f,
              eval.cadenceIrregularity01 * 100f,
              eval.sessionDuration01 * 100f,
              eval.lateNight01 * 100f,
              uiState.ramVocalCount,
              uiState.ramCadenceCount
            ),
            color = TextMuted,
            fontSize = 10.5.sp
          )
        }
      }

      Text(
        text = GentleSenseSolver.NON_DIAGNOSTIC_NOTICE,
        color = TextMuted.copy(alpha = 0.85f),
        fontSize = 10.sp,
        lineHeight = 13.sp
      )
    }
  }
}

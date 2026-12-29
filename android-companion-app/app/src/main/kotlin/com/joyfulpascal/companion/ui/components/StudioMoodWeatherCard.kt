package com.joyfulpascal.companion.ui.components

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Slider
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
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
import com.joyfulpascal.companion.ai.MoodAtmospherePreset
import com.joyfulpascal.companion.ui.main.MoodWeatherUiState
import com.joyfulpascal.companion.ui.theme.GlassCardBg
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.TextMuted
import com.joyfulpascal.companion.ui.theme.TextPrimary

/**
 * Round 1 (#42 / C14): Collapsible Emotional Context-Aware Living Stage ("Mood Weather Engine")
 * card mounted inside Studio Tab 0 (Avatar). Provides opt-in Auto toggle, permanent 1-click
 * Lock Stage override, 6 atmosphere chips, intensity slider, and glass-box Stage Reason badge.
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun StudioMoodWeatherCard(
  moodState: MoodWeatherUiState,
  onToggleAuto: (Boolean) -> Unit,
  onToggleLock: (Boolean) -> Unit,
  onPreviewPreset: (String) -> Unit,
  onIntensityChanged: (Float) -> Unit
) {
  var expanded by rememberSaveable { mutableStateOf(false) }
  val prefs = moodState.prefs
  val activePreset = MoodAtmospherePreset.parse(prefs.activePreset)

  Surface(
    color = GlassCardBg,
    shape = RoundedCornerShape(14.dp),
    border = BorderStroke(1.dp, Color.White.copy(alpha = 0.1f))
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
        Column(modifier = Modifier.weight(1f)) {
          Text(
            text = "Mood Weather Engine (5m Hysteresis)",
            fontSize = 13.5.sp,
            fontWeight = FontWeight.SemiBold,
            color = MintAccent
          )
          Text(
            text = "${if (prefs.autoMoodWeatherEnabled) "Auto On" else "Opt-In Off"} • ${if (prefs.manualStageLock) "Stage Locked" else "Unlocked"} • ${activePreset.displayLabel}",
            fontSize = 11.sp,
            color = TextMuted
          )
        }
        TextButton(onClick = { expanded = !expanded }) {
          Text(if (expanded) "Hide" else "Open", fontSize = 12.sp, color = MintAccent)
        }
      }

      if (expanded) {
        Row(
          modifier = Modifier.fillMaxWidth(),
          horizontalArrangement = Arrangement.spacedBy(8.dp)
        ) {
          FilterChip(
            selected = prefs.autoMoodWeatherEnabled,
            onClick = { onToggleAuto(!prefs.autoMoodWeatherEnabled) },
            label = { Text(if (prefs.autoMoodWeatherEnabled) "Auto Mood: On" else "Auto Mood: Off", fontSize = 11.sp) }
          )
          FilterChip(
            selected = prefs.manualStageLock,
            onClick = { onToggleLock(!prefs.manualStageLock) },
            label = { Text(if (prefs.manualStageLock) "Stage: LOCKED" else "Lock Stage", fontSize = 11.sp) }
          )
        }

        FlowRow(
          modifier = Modifier.fillMaxWidth(),
          horizontalArrangement = Arrangement.spacedBy(6.dp),
          verticalArrangement = Arrangement.spacedBy(4.dp)
        ) {
          MoodAtmospherePreset.entries.forEach { preset ->
            FilterChip(
              selected = activePreset == preset,
              onClick = { onPreviewPreset(preset.id) },
              label = { Text(preset.displayLabel, fontSize = 11.sp) }
            )
          }
        }

        Column(verticalArrangement = Arrangement.spacedBy(2.dp)) {
          Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.SpaceBetween
          ) {
            Text("Atmosphere Intensity", fontSize = 11.5.sp, color = TextPrimary)
            Text("%.2f".format(prefs.intensityScale), fontSize = 11.5.sp, color = MintAccent)
          }
          Slider(
            value = prefs.intensityScale.coerceIn(0f, 1f),
            onValueChange = onIntensityChanged,
            valueRange = 0f..1f
          )
        }

        Text(
          text = "Stage Reason: ${moodState.reasonSummary}",
          fontSize = 11.sp,
          color = TextMuted
        )
      }
    }
  }
}

package com.joyfulpascal.companion.ui.components

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.joyfulpascal.companion.ai.MoodAtmospherePreset
import com.joyfulpascal.companion.ui.main.MoodWeatherUiState
import com.joyfulpascal.companion.ui.theme.TextMuted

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

  StudioSectionCard(borderColor = Color.White.copy(alpha = 0.1f)) {
    StudioCollapsibleCardHeader(
      title = "Mood Weather Engine (5m Hysteresis)",
      subtitle = "${if (prefs.autoMoodWeatherEnabled) "Auto On" else "Opt-In Off"} • ${if (prefs.manualStageLock) "Stage Locked" else "Unlocked"} • ${activePreset.displayLabel}",
      expanded = expanded,
      onToggleExpanded = { expanded = !expanded }
    )

    if (expanded) {
      Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.spacedBy(8.dp)
      ) {
        StudioFilterChip(
          label = if (prefs.autoMoodWeatherEnabled) "Auto Mood: On" else "Auto Mood: Off",
          selected = prefs.autoMoodWeatherEnabled,
          onClick = { onToggleAuto(!prefs.autoMoodWeatherEnabled) },
          enforceMinTouchTarget = false,
          selectedContainerColor = null,
          selectedLabelColor = null
        )
        StudioFilterChip(
          label = if (prefs.manualStageLock) "Stage: LOCKED" else "Lock Stage",
          selected = prefs.manualStageLock,
          onClick = { onToggleLock(!prefs.manualStageLock) },
          enforceMinTouchTarget = false,
          selectedContainerColor = null,
          selectedLabelColor = null
        )
      }

      StudioChipGroup {
        MoodAtmospherePreset.entries.forEach { preset ->
          StudioFilterChip(
            label = preset.displayLabel,
            selected = activePreset == preset,
            onClick = { onPreviewPreset(preset.id) },
            enforceMinTouchTarget = false,
            selectedContainerColor = null,
            selectedLabelColor = null
          )
        }
      }

      StudioSliderRow(
        label = "Atmosphere Intensity",
        value = prefs.intensityScale,
        onValueChange = onIntensityChanged,
        valueText = "%.2f".format(prefs.intensityScale),
        valueFontSize = 11.5.sp
      )

      Text(
        text = "Stage Reason: ${moodState.reasonSummary}",
        fontSize = 11.sp,
        color = TextMuted
      )
    }
  }
}

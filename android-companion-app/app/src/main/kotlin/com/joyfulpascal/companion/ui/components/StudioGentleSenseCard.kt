package com.joyfulpascal.companion.ui.components

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.joyfulpascal.companion.ai.GentleSenseSensitivityProfile
import com.joyfulpascal.companion.ai.GentleSenseSolver
import com.joyfulpascal.companion.ui.main.GentleSenseUiState
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.TextMuted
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

  StudioSectionCard(borderColor = Color(0xFFF59E0B).copy(alpha = 0.30f)) {
    StudioCardHeader(
      title = "F4 Gentle Sense • Local DSP",
      titleColor = Color(0xFFFDE68A),
      trailing = {
        OutlinedButton(
          onClick = onPurgeRam,
          contentPadding = PaddingValues(horizontal = 10.dp, vertical = 2.dp)
        ) {
          Text("Purge RAM", fontSize = 10.5.sp, color = Color(0xFFFDA4AF))
        }
      }
    )

    Text(
      text = uiState.statusSummary,
      color = if (prefs.masterOptIn) MintAccent else TextMuted,
      fontSize = 11.5.sp,
      fontWeight = FontWeight.SemiBold
    )

    StudioToggleRow(
      title = "Enable Gentle Sense (RAM-Only Opt-In)",
      checked = prefs.masterOptIn,
      onCheckedChange = onToggleMasterOptIn
    )

    StudioToggleRow(
      title = "Vocal Prosody Pitch/RMS (No Audio Saved)",
      checked = prefs.vocalProsodyEnabled,
      onCheckedChange = onToggleVocalProsody,
      titleColor = TextMuted,
      titleFontSize = 11.sp
    )

    StudioToggleRow(
      title = "Burst/Pause Timestamps (Zero Keystrokes)",
      checked = prefs.cadenceTimestampsEnabled,
      onCheckedChange = onToggleCadenceTimestamps,
      titleColor = TextMuted,
      titleFontSize = 11.sp
    )

    StudioToggleRow(
      title = "Feed C14 Mood Weather & Desk Warmth",
      checked = prefs.feedMoodWeatherEnabled,
      onCheckedChange = onToggleFeedMoodWeather,
      titleColor = TextMuted,
      titleFontSize = 11.sp
    )

    StudioToggleRow(
      title = "Gentle Break Suggestions",
      checked = prefs.gentleBreakNudgesEnabled,
      onCheckedChange = onToggleGentleNudges,
      titleColor = TextMuted,
      titleFontSize = 11.sp
    )

    StudioChipGroup {
      val labels = mapOf(
        GentleSenseSensitivityProfile.Standard to "Standard",
        GentleSenseSensitivityProfile.WideCadence to "Wide (ND)",
        GentleSenseSensitivityProfile.QuietMinimal to "Quiet"
      )
      GentleSenseSensitivityProfile.entries.forEach { prof ->
        StudioFilterChip(
          label = labels[prof] ?: prof.name,
          selected = prof == activeProfile,
          onClick = { onSelectProfile(prof) },
          enforceMinTouchTarget = false,
          selectedContainerColor = MintAccent.copy(alpha = 0.25f),
          selectedLabelColor = MintAccent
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
      StudioInsetPanel(borderColor = null) {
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

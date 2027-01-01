package com.joyfulpascal.companion.ui.components

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.defaultMinSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.joyfulpascal.companion.ai.QuietPulseActionKind
import com.joyfulpascal.companion.ui.main.QuietPulseUiState
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.RoyalBlue
import com.joyfulpascal.companion.ui.theme.TextMuted
import com.joyfulpascal.companion.ui.theme.TextPrimary
import kotlin.math.roundToInt

/**
 * Roadmap #22 (F2) Silent Micro-Gesture &amp; Haptic Pocket Link ("Quiet Pulse") controls card.
 * All interactive touch targets satisfy &gt;= 48dp accessibility minimum.
 */
@Composable
fun StudioQuietPulseCard(
  state: QuietPulseUiState,
  onToggleEnabled: (Boolean) -> Unit,
  onToggleVolumeShortcut: (Boolean) -> Unit,
  onTogglePomodoroHaptics: (Boolean) -> Unit,
  onToggleAsmrBreathHaptics: (Boolean) -> Unit,
  onIntensityChanged: (Float) -> Unit,
  onSelectVolumeAction: (QuietPulseActionKind) -> Unit,
  onTestHeartbeat: () -> Unit,
  onSendQuietBookmark: () -> Unit,
  onSendSilentCheckIn: () -> Unit
) {
  val prefs = state.preferences

  StudioSectionCard(
    borderColor = MintAccent.copy(alpha = 0.42f),
    contentSpacing = 10.dp
  ) {
    StudioCardHeader(
      title = "Quiet Pulse Pocket Link (F2)",
      subtitle = "Private Pixel haptics & silent LAN check-ins • RAM-only",
      titleColor = TextPrimary,
      titleFontSize = 12.5.sp,
      trailing = {
        Switch(
          checked = prefs.enabled,
          onCheckedChange = onToggleEnabled
        )
      }
    )

    StudioInsetPanel {
      Text(
        text = state.lastStatusSummary,
        color = MintAccent,
        fontSize = 11.sp,
        fontWeight = FontWeight.SemiBold
      )
      Text(
        text = "RAM Ring: ${state.indicators.size}/64 • Zero telemetry persisted • Zero listening sockets",
        color = TextMuted,
        fontSize = 10.5.sp
      )
    }

    if (prefs.enabled) {
      StudioToggleRow(
        title = "Volume-Down Double-Tap (Foreground Only)",
        subtitle = "Triggers ${prefs.volumeDoubleTapAction.label} when chat/voice idle",
        checked = prefs.volumeShortcutEnabled,
        onCheckedChange = onToggleVolumeShortcut,
        titleFontWeight = FontWeight.SemiBold,
        enforceMinTouchTarget = true
      )

      if (prefs.volumeShortcutEnabled) {
        Row(
          modifier = Modifier.fillMaxWidth(),
          horizontalArrangement = Arrangement.spacedBy(8.dp)
        ) {
          val isBookmark = prefs.volumeDoubleTapAction == QuietPulseActionKind.SAVE_QUIET_BOOKMARK
          OutlinedButton(
            onClick = { onSelectVolumeAction(QuietPulseActionKind.SAVE_QUIET_BOOKMARK) },
            border = BorderStroke(1.dp, if (isBookmark) MintAccent else Color.White.copy(alpha = 0.2f)),
            modifier = Modifier
              .weight(1f)
              .defaultMinSize(minHeight = 48.dp)
          ) {
            Text(
              text = "Quiet Bookmark",
              color = if (isBookmark) MintAccent else TextPrimary,
              fontSize = 11.sp
            )
          }
          OutlinedButton(
            onClick = { onSelectVolumeAction(QuietPulseActionKind.SILENT_CHECK_IN) },
            border = BorderStroke(1.dp, if (!isBookmark) MintAccent else Color.White.copy(alpha = 0.2f)),
            modifier = Modifier
              .weight(1f)
              .defaultMinSize(minHeight = 48.dp)
          ) {
            Text(
              text = "Silent Check-In",
              color = if (!isBookmark) MintAccent else TextPrimary,
              fontSize = 11.sp
            )
          }
        }
      }

      StudioToggleRow(
        title = "Pomodoro Focus/Break Haptics",
        subtitle = "Feel silent focus start & break waves from Desktop",
        checked = prefs.pomodoroHapticSyncEnabled,
        onCheckedChange = onTogglePomodoroHaptics,
        titleFontWeight = FontWeight.SemiBold,
        enforceMinTouchTarget = true
      )

      StudioToggleRow(
        title = "ASMR Breath Haptic Pulse",
        subtitle = "Ultra-gentle slow-rise pulse (capped soft, ASMR-safe)",
        checked = prefs.asmrBreathHapticEnabled,
        onCheckedChange = onToggleAsmrBreathHaptics,
        titleFontWeight = FontWeight.SemiBold,
        enforceMinTouchTarget = true
      )

      StudioSliderRow(
        label = "Haptic Intensity",
        value = prefs.hapticIntensity01,
        onValueChange = onIntensityChanged,
        valueText = "${(prefs.hapticIntensity01 * 100f).roundToInt()}%",
        valueRange = 0.15f..1.0f,
        labelFontWeight = FontWeight.SemiBold,
        valueFontSize = 11.5.sp,
        valueFontWeight = FontWeight.Bold
      )

      Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.spacedBy(8.dp)
      ) {
        Button(
          onClick = onTestHeartbeat,
          colors = ButtonDefaults.buttonColors(containerColor = RoyalBlue),
          modifier = Modifier
            .weight(1f)
            .defaultMinSize(minHeight = 48.dp)
        ) {
          Text("Test Heartbeat", fontSize = 11.sp)
        }
        OutlinedButton(
          onClick = onSendQuietBookmark,
          modifier = Modifier
            .weight(1f)
            .defaultMinSize(minHeight = 48.dp)
        ) {
          Text("Bookmark", fontSize = 11.sp, color = TextPrimary)
        }
      }

      OutlinedButton(
        onClick = onSendSilentCheckIn,
        modifier = Modifier
          .fillMaxWidth()
          .defaultMinSize(minHeight = 48.dp)
      ) {
        Text("Send Silent Check-In to Desktop", fontSize = 11.5.sp, color = MintAccent)
      }
    }
  }
}

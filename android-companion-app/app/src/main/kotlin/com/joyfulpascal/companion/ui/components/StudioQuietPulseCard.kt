package com.joyfulpascal.companion.ui.components

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.defaultMinSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Slider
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
import com.joyfulpascal.companion.ai.QuietPulseActionKind
import com.joyfulpascal.companion.ai.QuietPulsePatternKind
import com.joyfulpascal.companion.ui.main.QuietPulseUiState
import com.joyfulpascal.companion.ui.theme.GlassCardBg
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
  Surface(
    color = GlassCardBg,
    shape = RoundedCornerShape(14.dp),
    border = BorderStroke(1.dp, MintAccent.copy(alpha = 0.42f))
  ) {
    Column(
      modifier = Modifier.padding(12.dp),
      verticalArrangement = Arrangement.spacedBy(10.dp)
    ) {
      Row(
        modifier = Modifier.fillMaxWidth(),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.SpaceBetween
      ) {
        Column(modifier = Modifier.weight(1f)) {
          Text(
            text = "Quiet Pulse Pocket Link (F2)",
            color = TextPrimary,
            fontSize = 12.5.sp,
            fontWeight = FontWeight.Bold
          )
          Text(
            text = "Private Pixel haptics & silent LAN check-ins • RAM-only",
            color = TextMuted,
            fontSize = 11.sp
          )
        }
        Switch(
          checked = prefs.enabled,
          onCheckedChange = onToggleEnabled
        )
      }

      Surface(
        color = Color(0xFF0B1120),
        shape = RoundedCornerShape(10.dp),
        border = BorderStroke(1.dp, Color.White.copy(alpha = 0.1f)),
        modifier = Modifier.fillMaxWidth()
      ) {
        Column(
          modifier = Modifier.padding(10.dp),
          verticalArrangement = Arrangement.spacedBy(4.dp)
        ) {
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
      }

      if (prefs.enabled) {
        QuietPulseToggleRow(
          title = "Volume-Down Double-Tap (Foreground Only)",
          subtitle = "Triggers ${prefs.volumeDoubleTapAction.label} when chat/voice idle",
          checked = prefs.volumeShortcutEnabled,
          onCheckedChange = onToggleVolumeShortcut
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

        QuietPulseToggleRow(
          title = "Pomodoro Focus/Break Haptics",
          subtitle = "Feel silent focus start & break waves from Desktop",
          checked = prefs.pomodoroHapticSyncEnabled,
          onCheckedChange = onTogglePomodoroHaptics
        )

        QuietPulseToggleRow(
          title = "ASMR Breath Haptic Pulse",
          subtitle = "Ultra-gentle slow-rise pulse (capped soft, ASMR-safe)",
          checked = prefs.asmrBreathHapticEnabled,
          onCheckedChange = onToggleAsmrBreathHaptics
        )

        Column(verticalArrangement = Arrangement.spacedBy(2.dp)) {
          Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.SpaceBetween
          ) {
            Text(
              text = "Haptic Intensity",
              color = TextPrimary,
              fontSize = 11.5.sp,
              fontWeight = FontWeight.SemiBold
            )
            Text(
              text = "${(prefs.hapticIntensity01 * 100f).roundToInt()}%",
              color = MintAccent,
              fontSize = 11.5.sp,
              fontWeight = FontWeight.Bold
            )
          }
          Slider(
            value = prefs.hapticIntensity01.coerceIn(0.15f, 1.0f),
            onValueChange = onIntensityChanged,
            valueRange = 0.15f..1.0f
          )
        }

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
}

@Composable
private fun QuietPulseToggleRow(
  title: String,
  subtitle: String,
  checked: Boolean,
  onCheckedChange: (Boolean) -> Unit
) {
  Row(
    modifier = Modifier
      .fillMaxWidth()
      .defaultMinSize(minHeight = 48.dp),
    verticalAlignment = Alignment.CenterVertically,
    horizontalArrangement = Arrangement.SpaceBetween
  ) {
    Column(modifier = Modifier.weight(1f)) {
      Text(
        text = title,
        color = TextPrimary,
        fontSize = 11.5.sp,
        fontWeight = FontWeight.SemiBold
      )
      Text(
        text = subtitle,
        color = TextMuted,
        fontSize = 10.5.sp
      )
    }
    Switch(
      checked = checked,
      onCheckedChange = onCheckedChange
    )
  }
}

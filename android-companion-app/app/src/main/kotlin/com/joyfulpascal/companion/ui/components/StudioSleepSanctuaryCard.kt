package com.joyfulpascal.companion.ui.components

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.defaultMinSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.joyfulpascal.companion.ai.SleepBreathPreset
import com.joyfulpascal.companion.ai.SleepSanctuarySolver
import com.joyfulpascal.companion.ai.SleepSanctuaryStage
import com.joyfulpascal.companion.ui.main.SleepSanctuaryUiState
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.TextMuted
import com.joyfulpascal.companion.ui.theme.TextPrimary
import java.util.Locale

@OptIn(ExperimentalLayoutApi::class)
@Composable
fun StudioSleepSanctuaryCard(
  sleepState: SleepSanctuaryUiState,
  onStartStop: () -> Unit,
  onFadeNow: () -> Unit,
  onTapPace: () -> Unit,
  onSelectPreset: (SleepBreathPreset) -> Unit,
  onSelectTimerMinutes: (Int) -> Unit,
  onToggleMicPace: (Boolean) -> Unit,
  onToggleHealthConnect: (Boolean) -> Unit,
  onToggleLanRelay: (Boolean) -> Unit,
  onToggleNightDim: (Boolean) -> Unit,
  onPurgeRam: () -> Unit
) {
  val prefs = sleepState.preferences
  val eval = sleepState.evaluation
  val active = sleepState.isActive
  val bpm = if (eval.targetBreathRateHz > 0f) eval.targetBreathRateHz * 60f else SleepSanctuarySolver.resolvePresetBaseHz(prefs.preset) * 60f
  val fadePct = ((if (active) eval.audioFadeGain01 else 1f).coerceIn(0f, 1f) * 100f).toInt()

  StudioSectionCard(borderColor = MintAccent.copy(alpha = 0.30f)) {
    Text(
      text = "C6 Bio-Synchronized ASMR Sleep Sanctuary",
      color = MintAccent,
      fontSize = 12.5.sp,
      fontWeight = FontWeight.Bold
    )
    Text(
      text = eval.statusSummary,
      color = TextPrimary,
      fontSize = 12.sp,
      fontWeight = FontWeight.SemiBold
    )
    Text(
      text = String.format(Locale.US, "Cue: %s  |  %.1f BPM  |  Audio Fade: %d%%", eval.breathCueLabel, bpm, fadePct),
      color = Color(0xFFFBBF24),
      fontSize = 11.5.sp,
      fontWeight = FontWeight.Medium
    )

    LinearProgressIndicator(
      progress = { if (active) eval.breathCyclePhase01.coerceIn(0f, 1f) else 0f },
      modifier = Modifier.fillMaxWidth(),
      color = MintAccent,
      trackColor = Color(0xFF1F2937)
    )

    StudioChipGroup(verticalSpacing = 6.dp) {
      listOf(
        SleepBreathPreset.Coherent55 to "5.5 BPM",
        SleepBreathPreset.Relaxed478 to "4-7-8",
        SleepBreathPreset.Box4444 to "Box 4s",
        SleepBreathPreset.GentleDefault to "Gentle",
        SleepBreathPreset.AdaptiveBioSync to "Bio-Sync"
      ).forEach { (preset, label) ->
        StudioFilterChip(
          label = label,
          selected = prefs.preset == preset,
          onClick = { onSelectPreset(preset) },
          selectedContainerColor = MintAccent,
          selectedLabelColor = Color(0xFF081020)
        )
      }
    }

    StudioChipGroup(verticalSpacing = 6.dp) {
      listOf(15, 25, 45, 60).forEach { mins ->
        StudioFilterChip(
          label = "${mins}m",
          selected = prefs.timerMinutes == mins,
          onClick = { onSelectTimerMinutes(mins) }
        )
      }
    }

    Row(
      modifier = Modifier.fillMaxWidth(),
      horizontalArrangement = Arrangement.spacedBy(8.dp)
    ) {
      Button(
        onClick = onStartStop,
        colors = ButtonDefaults.buttonColors(
          containerColor = if (active) Color(0xFFEF4444) else MintAccent
        ),
        modifier = Modifier
          .weight(1.3f)
          .defaultMinSize(minHeight = 48.dp)
      ) {
        Text(
          text = if (active) "Stop Sanctuary" else "Start Sanctuary",
          color = if (active) Color.White else Color(0xFF081020),
          fontSize = 12.sp,
          fontWeight = FontWeight.Bold
        )
      }
      OutlinedButton(
        onClick = onFadeNow,
        enabled = active && eval.stage != SleepSanctuaryStage.SilentSleep,
        modifier = Modifier
          .weight(1f)
          .defaultMinSize(minHeight = 48.dp)
      ) {
        Text("Fade Now", fontSize = 11.5.sp)
      }
    }

    Row(
      modifier = Modifier.fillMaxWidth(),
      horizontalArrangement = Arrangement.spacedBy(8.dp)
    ) {
      OutlinedButton(
        onClick = onTapPace,
        modifier = Modifier
          .weight(1f)
          .defaultMinSize(minHeight = 48.dp)
      ) {
        Text("Tap Breath Pace", fontSize = 11.5.sp)
      }
      OutlinedButton(
        onClick = onPurgeRam,
        modifier = Modifier
          .weight(1f)
          .defaultMinSize(minHeight = 48.dp)
      ) {
        Text("Purge RAM", fontSize = 11.5.sp)
      }
    }

    StudioToggleRow("Opt-in Mic Breath Pace (RAM-only)", prefs.allowMicPacedBreathing, onToggleMicPace, enforceMinTouchTarget = true)
    StudioToggleRow(
      if (sleepState.isHealthConnectSupported) "Opt-in Health Connect HRV (RAM-only)" else "Health Connect HRV (Android 14+)",
      prefs.allowHealthConnectHrv,
      onToggleHealthConnect,
      enforceMinTouchTarget = true
    )
    StudioToggleRow("Opt-in Relay Scalar to PC over LAN", prefs.allowLanHrvScalar, onToggleLanRelay, enforceMinTouchTarget = true)
    StudioToggleRow("Warm Night Dim", prefs.softenNightLamp, onToggleNightDim, enforceMinTouchTarget = true)

    Text(
      text = SleepSanctuarySolver.NON_MEDICAL_WELLNESS_NOTICE,
      color = TextMuted,
      fontSize = 10.5.sp,
      lineHeight = 14.sp
    )
  }
}

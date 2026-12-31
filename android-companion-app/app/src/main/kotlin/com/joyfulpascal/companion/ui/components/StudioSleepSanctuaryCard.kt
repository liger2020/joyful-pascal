package com.joyfulpascal.companion.ui.components

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.defaultMinSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.LinearProgressIndicator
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
import com.joyfulpascal.companion.ai.SleepBreathPreset
import com.joyfulpascal.companion.ai.SleepSanctuarySolver
import com.joyfulpascal.companion.ai.SleepSanctuaryStage
import com.joyfulpascal.companion.ui.main.SleepSanctuaryUiState
import com.joyfulpascal.companion.ui.theme.GlassCardBg
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.RoyalBlue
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

  Surface(
    color = GlassCardBg,
    shape = RoundedCornerShape(14.dp),
    border = BorderStroke(1.dp, MintAccent.copy(alpha = 0.30f))
  ) {
    Column(
      modifier = Modifier
        .fillMaxWidth()
        .padding(12.dp),
      verticalArrangement = Arrangement.spacedBy(8.dp)
    ) {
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

      FlowRow(
        horizontalArrangement = Arrangement.spacedBy(6.dp),
        verticalArrangement = Arrangement.spacedBy(6.dp)
      ) {
        val presets = listOf(
          SleepBreathPreset.Coherent55 to "5.5 BPM",
          SleepBreathPreset.Relaxed478 to "4-7-8",
          SleepBreathPreset.Box4444 to "Box 4s",
          SleepBreathPreset.GentleDefault to "Gentle",
          SleepBreathPreset.AdaptiveBioSync to "Bio-Sync"
        )
        presets.forEach { (preset, label) ->
          FilterChip(
            selected = prefs.preset == preset,
            onClick = { onSelectPreset(preset) },
            label = { Text(label, fontSize = 11.sp) },
            modifier = Modifier.defaultMinSize(minHeight = 48.dp),
            colors = FilterChipDefaults.filterChipColors(
              selectedContainerColor = MintAccent,
              selectedLabelColor = Color(0xFF081020)
            )
          )
        }
      }

      FlowRow(
        horizontalArrangement = Arrangement.spacedBy(6.dp),
        verticalArrangement = Arrangement.spacedBy(6.dp)
      ) {
        listOf(15, 25, 45, 60).forEach { mins ->
          FilterChip(
            selected = prefs.timerMinutes == mins,
            onClick = { onSelectTimerMinutes(mins) },
            label = { Text("${mins}m", fontSize = 11.sp) },
            modifier = Modifier.defaultMinSize(minHeight = 48.dp),
            colors = FilterChipDefaults.filterChipColors(
              selectedContainerColor = RoyalBlue,
              selectedLabelColor = Color.White
            )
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

      SleepSanctuaryToggleRow("Opt-in Mic Breath Pace (RAM-only)", prefs.allowMicPacedBreathing, onToggleMicPace)
      SleepSanctuaryToggleRow(
        if (sleepState.isHealthConnectSupported) "Opt-in Health Connect HRV (RAM-only)" else "Health Connect HRV (Android 14+)",
        prefs.allowHealthConnectHrv,
        onToggleHealthConnect
      )
      SleepSanctuaryToggleRow("Opt-in Relay Scalar to PC over LAN", prefs.allowLanHrvScalar, onToggleLanRelay)
      SleepSanctuaryToggleRow("Warm Night Dim", prefs.softenNightLamp, onToggleNightDim)

      Text(
        text = SleepSanctuarySolver.NON_MEDICAL_WELLNESS_NOTICE,
        color = TextMuted,
        fontSize = 10.5.sp,
        lineHeight = 14.sp
      )
    }
  }
}

@Composable
private fun SleepSanctuaryToggleRow(
  label: String,
  checked: Boolean,
  onCheckedChange: (Boolean) -> Unit
) {
  Row(
    modifier = Modifier
      .fillMaxWidth()
      .defaultMinSize(minHeight = 48.dp),
    horizontalArrangement = Arrangement.SpaceBetween,
    verticalAlignment = Alignment.CenterVertically
  ) {
    Text(
      text = label,
      color = TextPrimary,
      fontSize = 11.5.sp,
      modifier = Modifier.weight(1f)
    )
    Spacer(modifier = Modifier.width(8.dp))
    Switch(checked = checked, onCheckedChange = onCheckedChange)
  }
}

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
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.MusicNote
import androidx.compose.material.icons.filled.Stop
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.joyfulpascal.companion.ai.SingingHarmonyInterval
import com.joyfulpascal.companion.ai.SingingTimbrePreset
import com.joyfulpascal.companion.ai.SingingV2Solver
import com.joyfulpascal.companion.ui.main.SingingV2UiState
import com.joyfulpascal.companion.ui.theme.GlassCardBg
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.RoyalBlue
import com.joyfulpascal.companion.ui.theme.TextMuted
import com.joyfulpascal.companion.ui.theme.TextPrimary
import com.joyfulpascal.companion.voice.SingingPcmSynthesizer
import com.joyfulpascal.companion.voice.SingingUiState
import kotlin.math.roundToInt

/**
 * Extracted Karaoke / Neural SVS 2.0 & Sequential Squad Harmony card mounted inside Tab 3
 * ([StudioSoundStoryDanceTab]). Every interactive touch target respects Material 3 >= 48.dp height.
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun StudioSingingV2Card(
  singingState: SingingUiState,
  singingV2State: SingingV2UiState,
  onStartSinging: (String) -> Unit,
  onStopSinging: () -> Unit,
  onSelectHarmonyVoices: (Int) -> Unit,
  onSelectHarmonyInterval: (SingingHarmonyInterval) -> Unit,
  onSelectTimbrePreset: (SingingTimbrePreset) -> Unit,
  onToggleDuetCoach: (Boolean) -> Unit,
  onSelectDuetTarget: (SingingHarmonyInterval) -> Unit
) {
  var selectedSongId by remember(singingState.activeSongId) {
    mutableStateOf(singingState.activeSongId)
  }
  val prefs = singingV2State.preferences
  val curInterval = SingingV2Solver.parseInterval(prefs.harmonyInterval)
  val curTimbre = SingingV2Solver.parseTimbre(prefs.timbrePreset)
  val duetTarget = SingingV2Solver.parseInterval(prefs.duetHarmonyTarget)

  Surface(
    color = GlassCardBg,
    shape = RoundedCornerShape(14.dp),
    border = BorderStroke(1.dp, MintAccent.copy(alpha = 0.30f))
  ) {
    Column(
      modifier = Modifier.padding(12.dp),
      verticalArrangement = Arrangement.spacedBy(10.dp)
    ) {
      Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically
      ) {
        Column(modifier = Modifier.weight(1f)) {
          Text(
            text = "Karaoke / Neural SVS 2.0",
            color = TextPrimary,
            fontSize = 13.sp,
            fontWeight = FontWeight.Bold
          )
          Text(
            text = if (singingState.isSinging) {
              "Now Singing: ${singingState.activeSongTitle}"
            } else {
              singingV2State.engineBadge
            },
            color = if (singingState.isSinging) MintAccent else TextMuted,
            fontSize = 11.sp
          )
        }
        Button(
          onClick = {
            if (singingState.isSinging) onStopSinging() else onStartSinging(selectedSongId)
          },
          colors = ButtonDefaults.buttonColors(
            containerColor = if (singingState.isSinging) Color(0xFFEF4444) else RoyalBlue
          ),
          modifier = Modifier.defaultMinSize(minWidth = 96.dp, minHeight = 48.dp)
        ) {
          Icon(
            imageVector = if (singingState.isSinging) Icons.Default.Stop else Icons.Default.MusicNote,
            contentDescription = if (singingState.isSinging) "Stop Singing" else "Start Singing",
            modifier = Modifier.size(16.dp)
          )
          Spacer(modifier = Modifier.width(4.dp))
          Text(if (singingState.isSinging) "Stop" else "Sing", fontSize = 12.sp)
        }
      }

      FlowRow(
        horizontalArrangement = Arrangement.spacedBy(8.dp),
        verticalArrangement = Arrangement.spacedBy(6.dp)
      ) {
        SingingPcmSynthesizer.SONGS.forEach { song ->
          FilterChip(
            selected = selectedSongId == song.songId,
            onClick = {
              selectedSongId = song.songId
              if (singingState.isSinging) onStartSinging(song.songId)
            },
            label = { Text(song.title, fontSize = 11.5.sp) },
            modifier = Modifier.defaultMinSize(minHeight = 48.dp),
            colors = FilterChipDefaults.filterChipColors(
              selectedContainerColor = RoyalBlue,
              selectedLabelColor = Color.White
            )
          )
        }
      }

      Text("Sequential Squad Harmony (Stereo)", color = TextMuted, fontSize = 11.5.sp)
      FlowRow(
        horizontalArrangement = Arrangement.spacedBy(6.dp),
        verticalArrangement = Arrangement.spacedBy(6.dp)
      ) {
        listOf(1 to "Solo 1", 2 to "Duo 2", 3 to "Trio 3").forEach { (voices, label) ->
          FilterChip(
            selected = prefs.harmonyVoices == voices,
            onClick = { onSelectHarmonyVoices(voices) },
            label = { Text(label, fontSize = 11.sp) },
            modifier = Modifier.defaultMinSize(minHeight = 48.dp),
            colors = FilterChipDefaults.filterChipColors(
              selectedContainerColor = RoyalBlue,
              selectedLabelColor = Color.White
            )
          )
        }
        listOf(
          SingingHarmonyInterval.Third to "3rd",
          SingingHarmonyInterval.Fifth to "5th",
          SingingHarmonyInterval.Octave to "Oct"
        ).forEach { (iv, label) ->
          FilterChip(
            selected = curInterval == iv,
            onClick = { onSelectHarmonyInterval(iv) },
            label = { Text(label, fontSize = 11.sp) },
            modifier = Modifier.defaultMinSize(minWidth = 48.dp, minHeight = 48.dp),
            colors = FilterChipDefaults.filterChipColors(
              selectedContainerColor = Color(0xFF0F766E),
              selectedLabelColor = Color.White
            )
          )
        }
      }

      FlowRow(
        horizontalArrangement = Arrangement.spacedBy(6.dp),
        verticalArrangement = Arrangement.spacedBy(6.dp)
      ) {
        listOf(
          SingingTimbrePreset.Natural to "Natural",
          SingingTimbrePreset.IdolBright to "Idol Bright",
          SingingTimbrePreset.WarmBallad to "Warm Ballad"
        ).forEach { (timbre, label) ->
          FilterChip(
            selected = curTimbre == timbre,
            onClick = { onSelectTimbrePreset(timbre) },
            label = { Text(label, fontSize = 11.sp) },
            modifier = Modifier.defaultMinSize(minHeight = 48.dp),
            colors = FilterChipDefaults.filterChipColors(
              selectedContainerColor = RoyalBlue,
              selectedLabelColor = Color.White
            )
          )
        }
      }

      Row(
        modifier = Modifier.fillMaxWidth().defaultMinSize(minHeight = 48.dp),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically
      ) {
        Column(modifier = Modifier.weight(1f)) {
          Text("Live Vocal Duet Coach (RAM-only)", color = TextPrimary, fontSize = 12.sp, fontWeight = FontWeight.Medium)
          val fb = singingV2State.duetFeedback
          val subtitle = when {
            !prefs.duetCoachOptIn -> "Opt-in OFF · zero audio ever saved"
            fb.suppressedByAsmr -> "Paused during ASMR Rest"
            !singingState.isSinging -> "Ready · start singing to coach (RAM-only)"
            fb.hasVoicedSignal -> {
              val pct = (fb.accuracy01.coerceIn(0f, 1f) * 100f).roundToInt()
              "Pitch ${fb.detectedNoteName} (${pct}%) · Harmony -> ${fb.harmonyTargetNoteName}"
            }
            else -> "Listening in RAM · Aim for ${fb.harmonyTargetNoteName}"
          }
          Text(subtitle, color = if (prefs.duetCoachOptIn) MintAccent else TextMuted, fontSize = 10.5.sp)
        }
        Spacer(modifier = Modifier.width(8.dp))
        Switch(checked = prefs.duetCoachOptIn, onCheckedChange = onToggleDuetCoach)
      }

      if (prefs.duetCoachOptIn) {
        FlowRow(
          horizontalArrangement = Arrangement.spacedBy(6.dp),
          verticalArrangement = Arrangement.spacedBy(6.dp)
        ) {
          listOf(
            SingingHarmonyInterval.Third to "Harmonize +3rd",
            SingingHarmonyInterval.Fifth to "Harmonize +5th"
          ).forEach { (target, label) ->
            FilterChip(
              selected = duetTarget == target,
              onClick = { onSelectDuetTarget(target) },
              label = { Text(label, fontSize = 11.sp) },
              modifier = Modifier.defaultMinSize(minHeight = 48.dp),
              colors = FilterChipDefaults.filterChipColors(
                selectedContainerColor = Color(0xFF0F766E),
                selectedLabelColor = Color.White
              )
            )
          }
        }
      }

      if (singingState.currentLyricLine.isNotBlank()) {
        Surface(
          color = Color(0xFF101A30),
          shape = RoundedCornerShape(10.dp),
          border = BorderStroke(1.dp, MintAccent.copy(alpha = 0.25f)),
          modifier = Modifier.fillMaxWidth()
        ) {
          Text(
            text = "♪ ${singingState.currentLyricLine}",
            color = MintAccent,
            fontSize = 12.sp,
            fontWeight = FontWeight.Medium,
            modifier = Modifier.padding(horizontal = 10.dp, vertical = 8.dp)
          )
        }
      }
    }
  }
}

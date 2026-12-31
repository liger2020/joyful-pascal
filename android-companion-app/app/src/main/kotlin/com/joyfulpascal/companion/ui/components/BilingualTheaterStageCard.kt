package com.joyfulpascal.companion.ui.components

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.defaultMinSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.joyfulpascal.companion.ai.BilingualTheaterSessionPhase
import com.joyfulpascal.companion.ui.main.BilingualTheaterUiState
import com.joyfulpascal.companion.ui.theme.GlassCardBg
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.RoyalBlue
import com.joyfulpascal.companion.ui.theme.TextMuted
import com.joyfulpascal.companion.ui.theme.TextPrimary
import kotlin.math.abs

/**
 * Feature #20 (C9) floating stage card rendered in MainScreen when Bilingual Theater is active
 * (auto-hidden in Story, ASMR, AR Desk, Dance, Debate, Pure Avatar, and Studio Sheet).
 * All interactive controls enforce Material 3 >= 48.dp touch targets.
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun BilingualTheaterStageCard(
  theaterState: BilingualTheaterUiState,
  onListen: () -> Unit,
  onSlowReplay: () -> Unit,
  onShadowMic: () -> Unit,
  onNextTurn: () -> Unit,
  onCycleScenario: () -> Unit,
  onExportFsrs: () -> Unit,
  onSetReplaySpeed: (Float) -> Unit = {},
  onToggleFurigana: () -> Unit = {},
  onToggleRomaji: () -> Unit = {},
  onToggleHoloChalk: () -> Unit = {},
  onClose: () -> Unit
) {
  val line = theaterState.currentLine
  val scen = theaterState.scenario
  val turnNum = theaterState.lineIndex + 1

  Surface(
    modifier = Modifier.fillMaxWidth().padding(horizontal = 12.dp, vertical = 8.dp),
    color = GlassCardBg.copy(alpha = 0.94f),
    shape = RoundedCornerShape(16.dp),
    border = BorderStroke(1.dp, MintAccent.copy(alpha = 0.45f))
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
            text = "${scen.title} · Turn $turnNum/${scen.lines.size} (${line.difficultyTag})",
            color = MintAccent,
            fontSize = 11.5.sp,
            fontWeight = FontWeight.Bold
          )
          if (theaterState.persisted.showFurigana) {
            Text(text = line.jaFurigana, color = Color(0xFF7DD3FC), fontSize = 11.sp)
          }
          Text(text = line.jaKanji, color = TextPrimary, fontSize = 16.sp, fontWeight = FontWeight.Bold)
          if (theaterState.persisted.showRomaji) {
            Text(
              text = "${line.romaji}  ${line.formatTargetPitchRibbon()}",
              color = Color(0xFFFBBF24),
              fontSize = 11.5.sp,
              fontWeight = FontWeight.SemiBold
            )
          }
          Text(text = "EN: ${line.enText}", color = TextMuted, fontSize = 11.sp)
        }
        OutlinedButton(
          onClick = onClose,
          modifier = Modifier
            .defaultMinSize(minWidth = 48.dp, minHeight = 48.dp)
            .semantics { contentDescription = "Close Bilingual Theater" }
        ) {
          Text("x", fontSize = 13.sp)
        }
      }

      // Replay speed selector & display toggles (all >= 48.dp)
      FlowRow(
        horizontalArrangement = Arrangement.spacedBy(6.dp),
        verticalArrangement = Arrangement.spacedBy(4.dp)
      ) {
        listOf(0.65f to "0.65x", 0.75f to "0.75x", 0.85f to "0.85x", 1.00f to "1.0x").forEach { (sp, lbl) ->
          FilterChip(
            selected = abs(theaterState.persisted.replaySpeed - sp) < 0.04f,
            onClick = { onSetReplaySpeed(sp) },
            label = { Text(lbl, fontSize = 10.5.sp) },
            modifier = Modifier
              .defaultMinSize(minWidth = 48.dp, minHeight = 48.dp)
              .semantics { contentDescription = "Theater speed $lbl" },
            colors = FilterChipDefaults.filterChipColors(selectedContainerColor = RoyalBlue, selectedLabelColor = Color.White)
          )
        }
        FilterChip(
          selected = theaterState.persisted.showFurigana,
          onClick = onToggleFurigana,
          label = { Text("Furigana", fontSize = 10.5.sp) },
          modifier = Modifier.defaultMinSize(minWidth = 48.dp, minHeight = 48.dp)
        )
        FilterChip(
          selected = theaterState.persisted.showRomaji,
          onClick = onToggleRomaji,
          label = { Text("Romaji", fontSize = 10.5.sp) },
          modifier = Modifier.defaultMinSize(minWidth = 48.dp, minHeight = 48.dp)
        )
        FilterChip(
          selected = theaterState.persisted.showHoloChalk,
          onClick = onToggleHoloChalk,
          label = { Text("3D Chalk", fontSize = 10.5.sp) },
          modifier = Modifier.defaultMinSize(minWidth = 48.dp, minHeight = 48.dp)
        )
      }

      FlowRow(
        horizontalArrangement = Arrangement.spacedBy(6.dp),
        verticalArrangement = Arrangement.spacedBy(6.dp)
      ) {
        Button(
          onClick = onListen,
          colors = ButtonDefaults.buttonColors(containerColor = RoyalBlue),
          modifier = Modifier.defaultMinSize(minWidth = 76.dp, minHeight = 48.dp)
        ) { Text("Listen", fontSize = 11.5.sp) }

        OutlinedButton(
          onClick = onSlowReplay,
          modifier = Modifier.defaultMinSize(minWidth = 92.dp, minHeight = 48.dp)
        ) { Text("Slow 0.65x", fontSize = 11.5.sp) }

        Button(
          onClick = onShadowMic,
          colors = ButtonDefaults.buttonColors(
            containerColor = if (theaterState.phase == BilingualTheaterSessionPhase.ListeningShadow) Color(0xFFBE185D) else Color(0xFF0F766E)
          ),
          modifier = Modifier.defaultMinSize(minWidth = 96.dp, minHeight = 48.dp)
        ) { Text("Shadow Mic", fontSize = 11.5.sp) }

        OutlinedButton(
          onClick = onNextTurn,
          modifier = Modifier.defaultMinSize(minWidth = 72.dp, minHeight = 48.dp)
        ) { Text("Next", fontSize = 11.5.sp) }

        OutlinedButton(
          onClick = onExportFsrs,
          modifier = Modifier.defaultMinSize(minWidth = 78.dp, minHeight = 48.dp)
        ) { Text("+ FSRS", fontSize = 11.5.sp) }

        OutlinedButton(
          onClick = onCycleScenario,
          modifier = Modifier.defaultMinSize(minWidth = 82.dp, minHeight = 48.dp)
        ) { Text("Scene >", fontSize = 11.5.sp) }
      }

      val sc = theaterState.lastScore
      if (sc != null) {
        Text(
          text = "Score ${sc.overallScore0100}% · Pitch ${sc.pitchContourScore0100}% ${sc.detectedContour} · Timing ${sc.timingScore0100}%",
          color = if (sc.overallScore0100 >= 80) MintAccent else Color(0xFFFBBF24),
          fontSize = 11.5.sp,
          fontWeight = FontWeight.Bold
        )
        Text(
          text = if (sc.echoRiskDetected) "${sc.echoAdvisory} — ${sc.coachingFeedback}" else sc.coachingFeedback,
          color = if (sc.echoRiskDetected) Color(0xFFFBBF24) else TextPrimary,
          fontSize = 11.sp
        )
      } else {
        Text(text = theaterState.statusMessage, color = TextMuted, fontSize = 11.sp)
      }
    }
  }
}

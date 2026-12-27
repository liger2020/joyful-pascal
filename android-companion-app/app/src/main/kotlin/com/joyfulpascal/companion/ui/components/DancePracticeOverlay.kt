package com.joyfulpascal.companion.ui.components

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.defaultMinSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Stop
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.Icon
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
import com.joyfulpascal.companion.camera.ChoreographyCoachJudgment
import com.joyfulpascal.companion.ui.main.ChoreographyCoachUiState
import com.joyfulpascal.companion.ui.main.CompanionUiState
import com.joyfulpascal.companion.ui.theme.GlassBg
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.RoyalBlue
import com.joyfulpascal.companion.ui.theme.TextMuted
import com.joyfulpascal.companion.ui.theme.TextPrimary
import kotlin.math.abs
import kotlin.math.roundToInt

@OptIn(ExperimentalLayoutApi::class)
@Composable
fun DancePracticeOverlay(
  state: CompanionUiState,
  isArDeskMode: Boolean,
  onSelectTempo: (Float) -> Unit,
  onToggleMirror: (Boolean) -> Unit,
  onToggleArDesk: (Boolean) -> Unit,
  onStopPractice: () -> Unit,
  modifier: Modifier = Modifier,
  isLivePracticeMirrorEnabled: Boolean = false,
  onToggleLivePracticeMirror: ((Boolean) -> Unit)? = null,
  coachState: ChoreographyCoachUiState? = null,
  onToggleShowdownCoach: ((Boolean) -> Unit)? = null,
  onAdjustCoachLatencyMs: ((Int) -> Unit)? = null
) {
  Column(
    modifier = modifier.fillMaxWidth(),
    horizontalAlignment = Alignment.CenterHorizontally,
    verticalArrangement = Arrangement.spacedBy(8.dp)
  ) {
    val countIn = state.danceCountInLabel
    if (countIn != null) {
      Surface(
        color = Color(0xCC0F172A),
        shape = RoundedCornerShape(18.dp),
        border = BorderStroke(1.5.dp, MintAccent)
      ) {
        Column(
          modifier = Modifier.padding(horizontal = 24.dp, vertical = 10.dp),
          horizontalAlignment = Alignment.CenterHorizontally
        ) {
          Text(
            text = "Dance-With-Me Count-In",
            color = TextMuted,
            fontSize = 11.sp,
            fontWeight = FontWeight.Medium
          )
          Text(
            text = countIn,
            color = MintAccent,
            fontSize = 30.sp,
            fontWeight = FontWeight.ExtraBold
          )
        }
      }
    }

    Surface(
      color = GlassBg,
      shape = RoundedCornerShape(16.dp),
      border = BorderStroke(1.dp, MintAccent.copy(alpha = 0.45f)),
      modifier = Modifier.fillMaxWidth()
    ) {
      Column(
        modifier = Modifier.padding(horizontal = 12.dp, vertical = 8.dp),
        verticalArrangement = Arrangement.spacedBy(6.dp)
      ) {
        Row(
          modifier = Modifier.fillMaxWidth(),
          horizontalArrangement = Arrangement.SpaceBetween,
          verticalAlignment = Alignment.CenterVertically
        ) {
          Text(
            text = if (countIn != null) "Practice Starting ($countIn)" else "Dance-With-Me Practice",
            color = TextPrimary,
            fontSize = 12.5.sp,
            fontWeight = FontWeight.Bold
          )
          Button(
            onClick = onStopPractice,
            colors = ButtonDefaults.buttonColors(containerColor = Color(0xFFEF4444)),
            contentPadding = PaddingValues(horizontal = 12.dp, vertical = 6.dp),
            modifier = Modifier
              .defaultMinSize(minHeight = 48.dp)
              .semantics { contentDescription = "Stop Dance Practice" }
          ) {
            Icon(Icons.Default.Stop, contentDescription = null, modifier = Modifier.size(16.dp))
            Spacer(modifier = Modifier.width(4.dp))
            Text("Stop", fontSize = 11.5.sp, color = Color.White)
          }
        }

        FlowRow(
          horizontalArrangement = Arrangement.spacedBy(6.dp),
          verticalArrangement = Arrangement.spacedBy(4.dp)
        ) {
          listOf(0.5f to "0.5x", 0.75f to "0.75x", 1.0f to "1.0x").forEach { (tempo, label) ->
            FilterChip(
              selected = abs(state.vrmaDanceSpeed - tempo) < 0.03f,
              onClick = { onSelectTempo(tempo) },
              label = { Text(label, fontSize = 11.5.sp) },
              modifier = Modifier
                .defaultMinSize(minHeight = 48.dp)
                .semantics { contentDescription = "Practice tempo $label" },
              colors = FilterChipDefaults.filterChipColors(
                selectedContainerColor = RoyalBlue,
                selectedLabelColor = Color.White
              )
            )
          }

          FilterChip(
            selected = state.isDanceMirrored,
            onClick = { onToggleMirror(!state.isDanceMirrored) },
            label = { Text("Mirror", fontSize = 11.5.sp) },
            modifier = Modifier
              .defaultMinSize(minHeight = 48.dp)
              .semantics { contentDescription = "Toggle Mirror Dance" },
            colors = FilterChipDefaults.filterChipColors(
              selectedContainerColor = MintAccent,
              selectedLabelColor = Color(0xFF081020)
            )
          )

          FilterChip(
            selected = isArDeskMode,
            onClick = { onToggleArDesk(!isArDeskMode) },
            label = { Text("AR Desk", fontSize = 11.5.sp) },
            modifier = Modifier
              .defaultMinSize(minHeight = 48.dp)
              .semantics { contentDescription = "Toggle AR Desk Mode during dance practice" },
            colors = FilterChipDefaults.filterChipColors(
              selectedContainerColor = RoyalBlue,
              selectedLabelColor = Color.White
            )
          )

          if (onToggleLivePracticeMirror != null) {
            val blockedByThermal = state.performanceTier == "severe"
            val liveMirrorBlocked = isArDeskMode || blockedByThermal
            FilterChip(
              selected = isLivePracticeMirrorEnabled && !liveMirrorBlocked,
              enabled = !liveMirrorBlocked,
              onClick = { onToggleLivePracticeMirror(!isLivePracticeMirrorEnabled) },
              label = {
                Text(
                  text = when {
                    blockedByThermal -> "Live Cam (Thermal)"
                    isArDeskMode -> "Live Cam (AR Off)"
                    isLivePracticeMirrorEnabled -> "Live Cam: On"
                    else -> "Live Cam (RAM)"
                  },
                  fontSize = 11.5.sp
                )
              },
              modifier = Modifier
                .defaultMinSize(minHeight = 48.dp)
                .semantics { contentDescription = "Toggle Opt-In Front-Camera Live Practice Mirror" },
              colors = FilterChipDefaults.filterChipColors(
                selectedContainerColor = MintAccent,
                selectedLabelColor = Color(0xFF081020)
              )
            )
          }

          if (onToggleShowdownCoach != null && coachState != null) {
            val blockedByThermal = state.performanceTier == "severe"
            val coachBlocked = isArDeskMode || blockedByThermal
            FilterChip(
              selected = coachState.isActive && !coachBlocked,
              enabled = !coachBlocked,
              onClick = { onToggleShowdownCoach(!coachState.isActive) },
              label = {
                Text(
                  text = when {
                    blockedByThermal -> "Coach (Thermal)"
                    isArDeskMode -> "Coach (AR Off)"
                    coachState.isActive -> "Showdown: On"
                    else -> "Showdown Coach"
                  },
                  fontSize = 11.5.sp
                )
              },
              modifier = Modifier
                .defaultMinSize(minHeight = 48.dp)
                .semantics { contentDescription = "Toggle Opt-In RAM-Only Choreography Showdown Coach" },
              colors = FilterChipDefaults.filterChipColors(
                selectedContainerColor = Color(0xFFF59E0B),
                selectedLabelColor = Color(0xFF081020)
              )
            )
          }
        }

        if (coachState != null && coachState.isActive) {
          val accPct = (coachState.sessionAccuracy01 * 100f).roundToInt()
          val judgeText = when (coachState.lastJudgment) {
            ChoreographyCoachJudgment.PERFECT -> "PERFECT!"
            ChoreographyCoachJudgment.GREAT -> "GREAT!"
            ChoreographyCoachJudgment.GOOD -> "GOOD"
            ChoreographyCoachJudgment.MISS -> "MISS"
            ChoreographyCoachJudgment.NONE -> "DANCE!"
          }
          val judgeColor = when (coachState.lastJudgment) {
            ChoreographyCoachJudgment.PERFECT -> MintAccent
            ChoreographyCoachJudgment.GREAT -> Color(0xFF38BDF8)
            ChoreographyCoachJudgment.GOOD -> Color(0xFFF59E0B)
            ChoreographyCoachJudgment.MISS -> Color(0xFFEF4444)
            ChoreographyCoachJudgment.NONE -> Color(0xFFF59E0B)
          }
          Surface(
            color = Color(0xAA0B1325),
            shape = RoundedCornerShape(12.dp),
            border = BorderStroke(1.dp, judgeColor.copy(alpha = 0.6f)),
            modifier = Modifier.fillMaxWidth()
          ) {
            Column(
              modifier = Modifier.padding(horizontal = 10.dp, vertical = 6.dp),
              verticalArrangement = Arrangement.spacedBy(3.dp)
            ) {
              Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
              ) {
                Text(
                  text = "$judgeText  $accPct% • x${coachState.currentCombo}",
                  color = judgeColor,
                  fontSize = 12.sp,
                  fontWeight = FontWeight.ExtraBold
                )
                Text(
                  text = "Score ${coachState.totalScore} • Best ${coachState.bestScoreForRoutine}",
                  color = TextPrimary,
                  fontSize = 11.sp,
                  fontWeight = FontWeight.SemiBold
                )
              }
              Text(
                text = coachState.coachingHint,
                color = TextMuted,
                fontSize = 11.sp
              )
              if (onAdjustCoachLatencyMs != null) {
                Row(
                  horizontalArrangement = Arrangement.spacedBy(6.dp),
                  verticalAlignment = Alignment.CenterVertically
                ) {
                  val sign = if (coachState.latencyOffsetMs > 0) "+" else ""
                  Text(
                    text = "Latency ${sign}${coachState.latencyOffsetMs}ms",
                    color = TextMuted,
                    fontSize = 10.5.sp
                  )
                  FilterChip(
                    selected = false,
                    onClick = { onAdjustCoachLatencyMs(-25) },
                    label = { Text("-25ms", fontSize = 10.sp) },
                    modifier = Modifier.semantics { contentDescription = "Decrease coach latency offset" }
                  )
                  FilterChip(
                    selected = false,
                    onClick = { onAdjustCoachLatencyMs(25) },
                    label = { Text("+25ms", fontSize = 10.sp) },
                    modifier = Modifier.semantics { contentDescription = "Increase coach latency offset" }
                  )
                }
              }
            }
          }
        }
      }
    }
  }
}

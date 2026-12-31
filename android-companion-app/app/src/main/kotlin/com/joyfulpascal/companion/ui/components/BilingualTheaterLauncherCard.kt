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
import com.joyfulpascal.companion.ai.BilingualTheaterMode
import com.joyfulpascal.companion.ui.main.BilingualTheaterUiState
import com.joyfulpascal.companion.ui.theme.GlassCardBg
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.RoyalBlue
import com.joyfulpascal.companion.ui.theme.TextMuted
import com.joyfulpascal.companion.ui.theme.TextPrimary

/**
 * Feature #20 (C9) launcher card inside Tab 6 ([StudioStudyCoachTab]).
 * All touch targets enforce >= 48.dp Material 3 minimums.
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun BilingualTheaterLauncherCard(
  theaterState: BilingualTheaterUiState,
  onOpenRoleplay: () -> Unit,
  onOpenLyricShadow: () -> Unit,
  onDrillDueFsrs: () -> Unit
) {
  Surface(
    color = GlassCardBg,
    shape = RoundedCornerShape(14.dp),
    border = BorderStroke(1.dp, Color(0xFFF472B6).copy(alpha = 0.36f))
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
        Text(
          text = "Bilingual EN-JA Theater & Lyric Shadowing",
          color = TextPrimary,
          fontSize = 13.sp,
          fontWeight = FontWeight.Bold,
          modifier = Modifier.weight(1f)
        )
        Text(
          text = "${theaterState.persisted.phraseScores.size} practiced",
          color = MintAccent,
          fontSize = 10.5.sp,
          fontWeight = FontWeight.SemiBold
        )
      }
      Text(
        text = "Offline café/balcony EN-JA scenes + U9 lyric shadowing with 0.65x U8 lip-sync boost, 3D Holo-Chalk pitch ribbons & FSRS sync.",
        color = TextMuted,
        fontSize = 11.sp
      )
      FlowRow(
        horizontalArrangement = Arrangement.spacedBy(8.dp),
        verticalArrangement = Arrangement.spacedBy(6.dp)
      ) {
        Button(
          onClick = onOpenRoleplay,
          colors = ButtonDefaults.buttonColors(containerColor = RoyalBlue),
          modifier = Modifier
            .defaultMinSize(minWidth = 110.dp, minHeight = 48.dp)
            .semantics { contentDescription = "Open EN-JA Roleplay Theater" }
        ) {
          Text(
            if (theaterState.isOpen && theaterState.scenario.mode == BilingualTheaterMode.Roleplay) "Resume Roleplay" else "EN-JA Roleplay",
            fontSize = 11.5.sp
          )
        }
        OutlinedButton(
          onClick = onOpenLyricShadow,
          modifier = Modifier
            .defaultMinSize(minWidth = 110.dp, minHeight = 48.dp)
            .semantics { contentDescription = "Open U9 Lyric Shadowing Theater" }
        ) {
          Text("U9 Lyric Shadow", fontSize = 11.5.sp)
        }
        OutlinedButton(
          onClick = onDrillDueFsrs,
          modifier = Modifier
            .defaultMinSize(minWidth = 88.dp, minHeight = 48.dp)
            .semantics { contentDescription = "Drill Due Bilingual FSRS Phrases" }
        ) {
          Text("Drill Due", fontSize = 11.5.sp)
        }
      }
    }
  }
}

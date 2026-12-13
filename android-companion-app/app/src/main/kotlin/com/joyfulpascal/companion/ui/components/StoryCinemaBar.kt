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
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Headphones
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.Slider
import androidx.compose.material3.SliderDefaults
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.joyfulpascal.companion.ui.main.CompanionUiState
import com.joyfulpascal.companion.ui.theme.GlassBg
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.RoyalBlue
import com.joyfulpascal.companion.ui.theme.TextMuted
import com.joyfulpascal.companion.ui.theme.TextPrimary
import java.util.Locale

@OptIn(ExperimentalLayoutApi::class)
@Composable
fun StoryCinemaLowerThirdBar(
  state: CompanionUiState,
  onSelectChoice: (Int) -> Unit,
  onDismiss: () -> Unit
) {
  val beat = state.storyState.currentBeat ?: return
  Surface(
    color = GlassBg,
    shape = RoundedCornerShape(20.dp),
    border = BorderStroke(1.dp, if (beat.isAsmrWhisper) Color(0xFFF472B6) else MintAccent.copy(alpha = 0.7f)),
    modifier = Modifier.fillMaxWidth()
  ) {
    Column(
      modifier = Modifier
        .fillMaxWidth()
        .padding(horizontal = 14.dp, vertical = 12.dp),
      verticalArrangement = Arrangement.spacedBy(8.dp)
    ) {
      Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically
      ) {
        Row(
          verticalAlignment = Alignment.CenterVertically,
          horizontalArrangement = Arrangement.spacedBy(6.dp),
          modifier = Modifier.weight(1f)
        ) {
          Text(
            text = state.storyState.episodeTitle,
            color = MintAccent,
            fontSize = 12.sp,
            fontWeight = FontWeight.Bold,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis
          )
          if (beat.isAsmrWhisper) {
            Surface(
              color = Color(0x33F472B6),
              shape = RoundedCornerShape(999.dp),
              border = BorderStroke(1.dp, Color(0xFFF472B6))
            ) {
              Row(
                modifier = Modifier.padding(horizontal = 8.dp, vertical = 2.dp),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(4.dp)
              ) {
                Icon(Icons.Default.Headphones, contentDescription = null, tint = Color(0xFFF9A8D4), modifier = Modifier.size(12.dp))
                Text("ASMR", color = Color(0xFFF9A8D4), fontSize = 10.sp, fontWeight = FontWeight.Bold)
              }
            }
          }
        }
        IconButton(onClick = onDismiss, modifier = Modifier.size(48.dp)) {
          Icon(Icons.Default.Close, contentDescription = "Close Story", tint = TextMuted, modifier = Modifier.size(20.dp))
        }
      }

      Text(
        text = state.storyState.displayEnglishLine.ifEmpty { beat.englishLine },
        color = TextPrimary,
        fontSize = 13.5.sp,
        lineHeight = 18.sp
      )
      if (beat.japaneseLine.isNotBlank()) {
        Text(
          text = beat.japaneseLine,
          color = TextMuted,
          fontSize = 11.5.sp,
          lineHeight = 16.sp
        )
      }

      FlowRow(
        horizontalArrangement = Arrangement.spacedBy(8.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp)
      ) {
        beat.choices.forEachIndexed { idx, choice ->
          Button(
            onClick = { onSelectChoice(idx) },
            colors = ButtonDefaults.buttonColors(
              containerColor = if (choice.continueIntoLlmChat) RoyalBlue else Color(0xFF17223B)
            ),
            border = BorderStroke(1.dp, MintAccent.copy(alpha = 0.45f)),
            modifier = Modifier.defaultMinSize(minHeight = 48.dp)
          ) {
            Text(
              text = choice.label,
              color = Color.White,
              fontSize = 12.sp,
              fontWeight = FontWeight.SemiBold
            )
          }
        }
      }
    }
  }
}

@Composable
fun ProportionSliderRow(
  label: String,
  value: Float,
  valueRange: ClosedFloatingPointRange<Float> = 0.0f..1.5f,
  onValueChange: (Float) -> Unit
) {
  Column(modifier = Modifier.fillMaxWidth()) {
    Row(
      modifier = Modifier.fillMaxWidth(),
      horizontalArrangement = Arrangement.SpaceBetween
    ) {
      Text(text = label, color = TextPrimary, fontSize = 12.sp)
      Text(
        text = String.format(Locale.US, "%.2f", value),
        color = MintAccent,
        fontSize = 12.sp,
        fontFamily = FontFamily.Monospace,
        fontWeight = FontWeight.Bold
      )
    }
    Slider(
      value = value,
      onValueChange = onValueChange,
      valueRange = valueRange,
      colors = SliderDefaults.colors(
        thumbColor = MintAccent,
        activeTrackColor = RoyalBlue,
        inactiveTrackColor = Color.White.copy(alpha = 0.16f)
      ),
      modifier = Modifier
        .fillMaxWidth()
        .defaultMinSize(minHeight = 48.dp)
    )
  }
}

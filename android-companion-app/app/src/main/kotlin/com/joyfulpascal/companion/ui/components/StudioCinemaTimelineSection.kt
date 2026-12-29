package com.joyfulpascal.companion.ui.components

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.defaultMinSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Slider
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.joyfulpascal.companion.ui.main.CinemaStudioUiState
import com.joyfulpascal.companion.ui.theme.GlassCardBg
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.RoyalBlue
import com.joyfulpascal.companion.ui.theme.TextMuted
import com.joyfulpascal.companion.ui.theme.TextPrimary

private val ASPECT_OPTIONS = listOf(
  "16:9" to "Ratio16x9",
  "9:16" to "Ratio9x16",
  "1:1" to "Ratio1x1",
  "2.39:1" to "Ratio239x1"
)

@Composable
fun StudioCinemaTimelineSection(
  cinemaState: CinemaStudioUiState,
  onScrubBeat: (Float) -> Unit,
  onStopPreview: () -> Unit,
  onAddKeyframe: (hardCut: Boolean) -> Unit,
  onDeleteKeyframe: () -> Unit,
  onAddCue: (kind: String) -> Unit,
  onCycleResolution: () -> Unit,
  onCycleCodec: () -> Unit,
  onToggleHdr10: () -> Unit,
  onSelectAspectPreset: (String) -> Unit,
  onToggleBrackets: () -> Unit,
  onCaptureHdrBurst: () -> Unit
) {
  val prefs = cinemaState.prefs
  val tl = prefs.activeTimeline
  val plan = cinemaState.encoderPlan

  Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
    Surface(
      color = GlassCardBg,
      shape = RoundedCornerShape(14.dp),
      border = BorderStroke(1.dp, MintAccent.copy(alpha = 0.32f)),
      modifier = Modifier.fillMaxWidth()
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
            Text("MV Cinema Timeline 2.0", color = TextPrimary, fontSize = 13.5.sp, fontWeight = FontWeight.Bold)
            Text(
              "${tl.keyframes.size} KFs • ${tl.cues.size} Cues • ${tl.bpm.toInt()} BPM",
              color = TextMuted,
              fontSize = 11.sp
            )
          }
          if (cinemaState.isPreviewActive) {
            OutlinedButton(
              onClick = onStopPreview,
              contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp),
              modifier = Modifier.defaultMinSize(minHeight = 40.dp)
            ) {
              Text("Reset Cam", color = MintAccent, fontSize = 11.sp)
            }
          }
        }

        Text(
          "Playhead: ${"%.2f".format(cinemaState.scrubBeat)} / ${tl.durationBeats.toInt()} beats",
          color = MintAccent,
          fontSize = 11.5.sp,
          fontWeight = FontWeight.SemiBold
        )
        Slider(
          value = cinemaState.scrubBeat.coerceIn(0f, tl.durationBeats),
          onValueChange = onScrubBeat,
          valueRange = 0f..tl.durationBeats.coerceAtLeast(8f)
        )

        Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
          Button(
            onClick = { onAddKeyframe(false) },
            colors = ButtonDefaults.buttonColors(containerColor = RoyalBlue),
            modifier = Modifier.weight(1f).defaultMinSize(minHeight = 40.dp),
            contentPadding = PaddingValues(horizontal = 8.dp, vertical = 4.dp)
          ) { Text("+ Spline KF", fontSize = 11.sp) }
          OutlinedButton(
            onClick = { onAddKeyframe(true) },
            modifier = Modifier.weight(1f).defaultMinSize(minHeight = 40.dp),
            contentPadding = PaddingValues(horizontal = 8.dp, vertical = 4.dp)
          ) { Text("+ Hard Cut", color = MintAccent, fontSize = 11.sp) }
          OutlinedButton(
            onClick = onDeleteKeyframe,
            modifier = Modifier.defaultMinSize(minHeight = 40.dp),
            contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp)
          ) { Text("Del", color = Color(0xFFFF8A8A), fontSize = 11.sp) }
        }

        Text("Mid-Song Cues", color = TextMuted, fontSize = 11.sp, fontWeight = FontWeight.SemiBold)
        Row(
          modifier = Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()),
          horizontalArrangement = Arrangement.spacedBy(6.dp)
        ) {
          listOf("Wardrobe", "Stage", "Weather", "Expression", "SparkleBurst").forEach { kind ->
            FilterChip(
              selected = false,
              onClick = { onAddCue(kind) },
              label = { Text("+ $kind", fontSize = 11.sp) }
            )
          }
        }

        Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
          OutlinedButton(
            onClick = onCycleResolution,
            modifier = Modifier.weight(1f).defaultMinSize(minHeight = 40.dp),
            contentPadding = PaddingValues(horizontal = 6.dp, vertical = 4.dp)
          ) { Text(prefs.exportResolution, color = TextPrimary, fontSize = 11.sp) }
          OutlinedButton(
            onClick = onCycleCodec,
            modifier = Modifier.weight(1f).defaultMinSize(minHeight = 40.dp),
            contentPadding = PaddingValues(horizontal = 6.dp, vertical = 4.dp)
          ) { Text(prefs.exportCodec.uppercase(), color = MintAccent, fontSize = 11.sp) }
          FilterChip(
            selected = prefs.exportHdr10,
            onClick = onToggleHdr10,
            label = { Text(if (prefs.exportHdr10) "HDR10 On" else "HDR10", fontSize = 11.sp) },
            colors = FilterChipDefaults.filterChipColors(
              selectedContainerColor = Color(0xFF1F3659),
              selectedLabelColor = MintAccent
            )
          )
        }

        if (plan != null) {
          Text(
            "Hardware Codec: ${plan.mimeType} (${plan.codecName}) • ${if (plan.hdr10Enabled) "10-bit PQ BT.2020" else "8-bit SDR"}",
            color = TextMuted,
            fontSize = 10.5.sp
          )
        }
      }
    }

    Surface(
      color = GlassCardBg,
      shape = RoundedCornerShape(14.dp),
      border = BorderStroke(1.dp, MintAccent.copy(alpha = 0.28f)),
      modifier = Modifier.fillMaxWidth()
    ) {
      Column(
        modifier = Modifier.padding(12.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp)
      ) {
        Text("Photo Studio 2.0 • HDR Burst & Aspect", color = TextPrimary, fontSize = 13.sp, fontWeight = FontWeight.Bold)
        Row(
          modifier = Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()),
          horizontalArrangement = Arrangement.spacedBy(6.dp)
        ) {
          ASPECT_OPTIONS.forEach { (label, key) ->
            FilterChip(
              selected = prefs.photoAspectPreset == key,
              onClick = { onSelectAspectPreset(key) },
              label = { Text(label, fontSize = 11.sp) },
              colors = FilterChipDefaults.filterChipColors(
                selectedContainerColor = RoyalBlue,
                selectedLabelColor = Color.White
              )
            )
          }
        }
        Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
          OutlinedButton(
            onClick = onToggleBrackets,
            modifier = Modifier.defaultMinSize(minHeight = 44.dp)
          ) { Text("${prefs.hdrBracketCount} EV", color = MintAccent, fontSize = 11.5.sp) }
          Button(
            onClick = onCaptureHdrBurst,
            colors = ButtonDefaults.buttonColors(containerColor = RoyalBlue),
            modifier = Modifier.weight(1f).defaultMinSize(minHeight = 44.dp)
          ) { Text("Capture HDR Burst", fontSize = 12.sp, fontWeight = FontWeight.SemiBold) }
        }
        Text(cinemaState.statusNote, color = MintAccent, fontSize = 11.sp)
      }
    }
  }
}

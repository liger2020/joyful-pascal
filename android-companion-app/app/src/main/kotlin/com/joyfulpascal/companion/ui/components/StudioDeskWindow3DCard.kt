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
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Slider
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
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
import com.joyfulpascal.companion.ai.DeskWindow3DMode
import com.joyfulpascal.companion.ai.DeskWindowInputSource
import com.joyfulpascal.companion.ui.main.DeskWindow3DUiState
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.RoyalBlue
import com.joyfulpascal.companion.ui.theme.TextMuted
import com.joyfulpascal.companion.ui.theme.TextPrimary
import kotlin.math.roundToInt

/**
 * Material 3 card for Feature #21 (F1) Head-Tracked 3D Desk Window & Optional Light-Field Parallax.
 * All interactive controls enforce >= 48dp touch targets and zero extra permissions by default.
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun StudioDeskWindow3DCard(
  uiState: DeskWindow3DUiState,
  onToggleEnabled: (Boolean) -> Unit,
  onSelectMode: (DeskWindow3DMode) -> Unit,
  onSelectInputSource: (DeskWindowInputSource) -> Unit,
  onDepthStrengthChanged: (Float) -> Unit,
  onComfortIpdChanged: (Float) -> Unit,
  onRecenterNeutral: () -> Unit
) {
  val prefs = uiState.preferences

  Surface(
    shape = RoundedCornerShape(14.dp),
    color = Color(0x281B3A4B),
    border = BorderStroke(1.dp, if (uiState.isEffectivelyActive) MintAccent.copy(alpha = 0.65f) else Color(0x33FFFFFF)),
    modifier = Modifier.fillMaxWidth()
  ) {
    Column(
      modifier = Modifier.padding(12.dp),
      verticalArrangement = Arrangement.spacedBy(8.dp)
    ) {
      Row(
        modifier = Modifier.fillMaxWidth(),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.SpaceBetween
      ) {
        Column(modifier = Modifier.weight(1f)) {
          Text(
            text = "Glass-Free 3D Desk Window (F1)",
            color = MintAccent,
            fontSize = 13.5.sp,
            fontWeight = FontWeight.Bold
          )
          Text(
            text = uiState.statusSummary,
            color = if (uiState.isEffectivelyActive) TextPrimary else TextMuted,
            fontSize = 11.sp
          )
        }
        Switch(
          checked = prefs.enabled,
          onCheckedChange = onToggleEnabled,
          modifier = Modifier
            .defaultMinSize(minWidth = 48.dp, minHeight = 48.dp)
            .semantics { contentDescription = "Toggle Glass-Free 3D Desk Window" }
        )
      }

      if (prefs.enabled) {
        Text("Projection Mode (Kooima Off-Axis)", color = TextMuted, fontSize = 11.5.sp)
        FlowRow(
          horizontalArrangement = Arrangement.spacedBy(6.dp),
          verticalArrangement = Arrangement.spacedBy(4.dp)
        ) {
          listOf(
            DeskWindow3DMode.OFF_AXIS_2D_WINDOW to "2D Off-Axis",
            DeskWindow3DMode.SIDE_BY_SIDE_STEREO to "SBS Stereo",
            DeskWindow3DMode.ANAGLYPH_PREVIEW to "Anaglyph",
            DeskWindow3DMode.AUTO_LIGHT_FIELD to "Auto Light-Field"
          ).forEach { (mode, label) ->
            FilterChip(
              selected = prefs.mode == mode,
              onClick = { onSelectMode(mode) },
              label = { Text(label, fontSize = 11.sp) },
              modifier = Modifier
                .defaultMinSize(minHeight = 48.dp)
                .semantics { contentDescription = "Select 3D Desk Window mode $label" },
              colors = FilterChipDefaults.filterChipColors(
                selectedContainerColor = RoyalBlue,
                selectedLabelColor = Color.White
              )
            )
          }
        }

        Text("Parallax Input Source (RAM-Only)", color = TextMuted, fontSize = 11.5.sp)
        FlowRow(
          horizontalArrangement = Arrangement.spacedBy(6.dp),
          verticalArrangement = Arrangement.spacedBy(4.dp)
        ) {
          listOf(
            DeskWindowInputSource.PHONE_TILT_GYRO to "Phone Tilt (0-Perm)",
            DeskWindowInputSource.WEBCAM_HEAD_TRACK to "Front-Cam Head"
          ).forEach { (src, label) ->
            FilterChip(
              selected = prefs.inputSource == src,
              onClick = { onSelectInputSource(src) },
              label = { Text(label, fontSize = 11.sp) },
              modifier = Modifier
                .defaultMinSize(minHeight = 48.dp)
                .semantics { contentDescription = "Select 3D Desk Window input $label" },
              colors = FilterChipDefaults.filterChipColors(
                selectedContainerColor = RoyalBlue,
                selectedLabelColor = Color.White
              )
            )
          }
        }

        Column {
          Text(
            "Parallax Depth Strength: ${(prefs.depthStrength01 * 100f).roundToInt()}%",
            color = TextPrimary,
            fontSize = 11.5.sp
          )
          Slider(
            value = prefs.depthStrength01,
            onValueChange = onDepthStrengthChanged,
            valueRange = 0f..1f
          )
        }

        Column {
          Text(
            "Comfort Stereo IPD: ${prefs.comfortIpdMm.roundToInt()} mm (25-65 mm safe)",
            color = TextPrimary,
            fontSize = 11.5.sp
          )
          Slider(
            value = prefs.comfortIpdMm,
            onValueChange = onComfortIpdChanged,
            valueRange = 25f..65f
          )
        }

        OutlinedButton(
          onClick = onRecenterNeutral,
          modifier = Modifier
            .fillMaxWidth()
            .defaultMinSize(minHeight = 48.dp)
            .semantics { contentDescription = "Recenter 3D Desk Window neutral pose" }
        ) {
          Text("Recenter Neutral Pose", color = MintAccent, fontSize = 12.sp)
        }
      }
    }
  }
}

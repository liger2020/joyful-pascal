package com.joyfulpascal.companion.ui.components

import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.defaultMinSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.joyfulpascal.companion.ai.DeskWindow3DMode
import com.joyfulpascal.companion.ai.DeskWindowInputSource
import com.joyfulpascal.companion.ui.main.DeskWindow3DUiState
import com.joyfulpascal.companion.ui.theme.MintAccent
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

  StudioSectionCard(
    containerColor = Color(0x281B3A4B),
    borderColor = if (uiState.isEffectivelyActive) MintAccent.copy(alpha = 0.65f) else Color(0x33FFFFFF)
  ) {
    StudioCardHeader(
      title = "Glass-Free 3D Desk Window (F1)",
      subtitle = uiState.statusSummary,
      titleColor = MintAccent,
      subtitleColor = if (uiState.isEffectivelyActive) TextPrimary else TextMuted,
      titleFontSize = 13.5.sp,
      trailing = {
        Switch(
          checked = prefs.enabled,
          onCheckedChange = onToggleEnabled,
          modifier = Modifier
            .defaultMinSize(minWidth = 48.dp, minHeight = 48.dp)
            .semantics { contentDescription = "Toggle Glass-Free 3D Desk Window" }
        )
      }
    )

    if (prefs.enabled) {
      StudioChipGroup(label = "Projection Mode (Kooima Off-Axis)") {
        listOf(
          DeskWindow3DMode.OFF_AXIS_2D_WINDOW to "2D Off-Axis",
          DeskWindow3DMode.SIDE_BY_SIDE_STEREO to "SBS Stereo",
          DeskWindow3DMode.ANAGLYPH_PREVIEW to "Anaglyph",
          DeskWindow3DMode.AUTO_LIGHT_FIELD to "Auto Light-Field"
        ).forEach { (mode, label) ->
          StudioFilterChip(
            label = label,
            selected = prefs.mode == mode,
            onClick = { onSelectMode(mode) },
            semanticsDescription = "Select 3D Desk Window mode $label"
          )
        }
      }

      StudioChipGroup(label = "Parallax Input Source (RAM-Only)") {
        listOf(
          DeskWindowInputSource.PHONE_TILT_GYRO to "Phone Tilt (0-Perm)",
          DeskWindowInputSource.WEBCAM_HEAD_TRACK to "Front-Cam Head"
        ).forEach { (src, label) ->
          StudioFilterChip(
            label = label,
            selected = prefs.inputSource == src,
            onClick = { onSelectInputSource(src) },
            semanticsDescription = "Select 3D Desk Window input $label"
          )
        }
      }

      StudioSliderRow(
        label = "Parallax Depth Strength: ${(prefs.depthStrength01 * 100f).roundToInt()}%",
        value = prefs.depthStrength01,
        onValueChange = onDepthStrengthChanged
      )

      StudioSliderRow(
        label = "Comfort Stereo IPD: ${prefs.comfortIpdMm.roundToInt()} mm (25-65 mm safe)",
        value = prefs.comfortIpdMm,
        onValueChange = onComfortIpdChanged,
        valueRange = 25f..65f
      )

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

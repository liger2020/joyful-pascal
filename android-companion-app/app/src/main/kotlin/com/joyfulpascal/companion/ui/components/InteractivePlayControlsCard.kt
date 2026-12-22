package com.joyfulpascal.companion.ui.components

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.defaultMinSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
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
import com.joyfulpascal.companion.ui.main.InteractivePlayUiState
import com.joyfulpascal.companion.ui.theme.GlassCardBg
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.RoyalBlue
import com.joyfulpascal.companion.ui.theme.TextMuted
import com.joyfulpascal.companion.ui.theme.TextPrimary

@OptIn(ExperimentalLayoutApi::class)
@Composable
fun InteractivePlayControlsCard(
  playState: InteractivePlayUiState,
  isArDeskMode: Boolean,
  onSelectToy: (String) -> Unit,
  onSelectProp: (String) -> Unit,
  onToggleMotionSensors: (Boolean) -> Unit,
  onToggleHaptics: (Boolean) -> Unit,
  onToggleGestureMirror: (Boolean) -> Unit,
  onCancelArWalk: () -> Unit,
  onRequestArDeskMode: (Boolean) -> Unit = {}
) {
  Column(
    modifier = Modifier.fillMaxWidth(),
    verticalArrangement = Arrangement.spacedBy(10.dp)
  ) {
    // 1. Finger Toys & Handable 3D Props
    Surface(
      color = GlassCardBg,
      shape = RoundedCornerShape(14.dp),
      border = BorderStroke(1.dp, MintAccent.copy(alpha = 0.30f)),
      modifier = Modifier.fillMaxWidth()
    ) {
      Column(
        modifier = Modifier.padding(12.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp)
      ) {
        Text(
          text = "3D Finger Toys (Drag to Play)",
          color = TextPrimary,
          fontSize = 13.sp,
          fontWeight = FontWeight.Bold
        )
        FlowRow(
          horizontalArrangement = Arrangement.spacedBy(8.dp),
          verticalArrangement = Arrangement.spacedBy(6.dp)
        ) {
          listOf(
            "none" to "None",
            "firefly" to "Firefly",
            "paperPlane" to "Paper Plane",
            "floatingPen" to "Floating Pen"
          ).forEach { (id, label) ->
            PlayOptionChip(
              label = label,
              selected = playState.activeToy == id,
              semanticsDesc = "Select $label finger toy",
              onClick = { onSelectToy(id) }
            )
          }
        }

        HorizontalDivider(color = Color.White.copy(alpha = 0.08f))

        Text(
          text = "Hand a 3D Prop to Miyuki",
          color = TextPrimary,
          fontSize = 13.sp,
          fontWeight = FontWeight.Bold
        )
        FlowRow(
          horizontalArrangement = Arrangement.spacedBy(8.dp),
          verticalArrangement = Arrangement.spacedBy(6.dp)
        ) {
          listOf(
            "none" to "None",
            "teacup" to "Teacup",
            "snack" to "Snack",
            "plushie" to "Plushie",
            "notebook" to "Notebook",
            "umbrella" to "Umbrella"
          ).forEach { (id, label) ->
            PlayOptionChip(
              label = label,
              selected = playState.activeProp == id,
              semanticsDesc = "Hand $label prop to Miyuki",
              onClick = { onSelectProp(id) }
            )
          }
        }
      }
    }

    // 2. Pixel Motion Sensors, Tactile Haptics & AR Desk Walk
    Surface(
      color = GlassCardBg,
      shape = RoundedCornerShape(14.dp),
      border = BorderStroke(1.dp, Color.White.copy(alpha = 0.12f)),
      modifier = Modifier.fillMaxWidth()
    ) {
      Column(
        modifier = Modifier.padding(12.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp)
      ) {
        Text(
          text = "Phone Motion Sensors & Pixel Haptics",
          color = TextPrimary,
          fontSize = 13.sp,
          fontWeight = FontWeight.Bold
        )

        Row(
          modifier = Modifier.fillMaxWidth(),
          horizontalArrangement = Arrangement.SpaceBetween,
          verticalAlignment = Alignment.CenterVertically
        ) {
          Column(modifier = Modifier.weight(1f)) {
            Text("Tilt Sway & Gentle Shake", color = TextPrimary, fontSize = 12.5.sp, fontWeight = FontWeight.Medium)
            Text("Pauses immediately when app leaves foreground", color = TextMuted, fontSize = 10.5.sp)
          }
          Switch(
            checked = playState.motionSensorsEnabled,
            onCheckedChange = onToggleMotionSensors,
            modifier = Modifier.semantics { contentDescription = "Toggle phone tilt and gentle shake sensors" },
            colors = SwitchDefaults.colors(checkedThumbColor = MintAccent)
          )
        }

        Row(
          modifier = Modifier.fillMaxWidth(),
          horizontalArrangement = Arrangement.SpaceBetween,
          verticalAlignment = Alignment.CenterVertically
        ) {
          Column(modifier = Modifier.weight(1f)) {
            Text("Pixel Crisp Haptics", color = TextPrimary, fontSize = 12.5.sp, fontWeight = FontWeight.Medium)
            Text("Tick & double-click tactile feedback on touch & shake", color = TextMuted, fontSize = 10.5.sp)
          }
          Switch(
            checked = playState.hapticsEnabled,
            onCheckedChange = onToggleHaptics,
            modifier = Modifier.semantics { contentDescription = "Toggle Pixel tactile haptics" },
            colors = SwitchDefaults.colors(checkedThumbColor = MintAccent)
          )
        }

        HorizontalDivider(color = Color.White.copy(alpha = 0.08f))

        Row(
          modifier = Modifier.fillMaxWidth(),
          horizontalArrangement = Arrangement.SpaceBetween,
          verticalAlignment = Alignment.CenterVertically
        ) {
          Column(modifier = Modifier.weight(1f)) {
            Text("AR Desk Tap-to-Walk", color = TextPrimary, fontSize = 12.5.sp, fontWeight = FontWeight.Medium)
            Text(
              text = when {
                !isArDeskMode -> "Enable AR Desk Mode, then tap empty desk space to walk Miyuki"
                playState.isArWalking -> "Walking to ${playState.arWalkTargetLabel ?: "desk point"}..."
                else -> "Ready — tap empty desk space (orbit/pinch still work!)"
              },
              color = TextMuted,
              fontSize = 10.5.sp
            )
          }
          if (isArDeskMode && playState.isArWalking) {
            OutlinedButton(
              onClick = onCancelArWalk,
              contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp),
              modifier = Modifier
                .defaultMinSize(minHeight = 48.dp)
                .semantics { contentDescription = "Stop AR desk walk" }
            ) {
              Text("Stop Walk", color = MintAccent, fontSize = 11.5.sp)
            }
          } else if (!isArDeskMode) {
            OutlinedButton(
              onClick = { onRequestArDeskMode(true) },
              contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp),
              modifier = Modifier
                .defaultMinSize(minHeight = 48.dp)
                .semantics { contentDescription = "Enable AR Desk Mode for tap-to-walk" }
            ) {
              Text("Open AR", color = MintAccent, fontSize = 11.5.sp)
            }
          }
        }
      }
    }

    // 3. Strictly Opt-In Front-Camera Gesture Mirror (OFF by default, RAM-only)
    Surface(
      color = GlassCardBg,
      shape = RoundedCornerShape(14.dp),
      border = BorderStroke(
        1.dp,
        if (playState.isGestureMirrorActive) MintAccent.copy(alpha = 0.70f) else Color.White.copy(alpha = 0.14f)
      ),
      modifier = Modifier.fillMaxWidth()
    ) {
      Column(
        modifier = Modifier.padding(12.dp),
        verticalArrangement = Arrangement.spacedBy(6.dp)
      ) {
        Row(
          modifier = Modifier.fillMaxWidth(),
          horizontalArrangement = Arrangement.SpaceBetween,
          verticalAlignment = Alignment.CenterVertically
        ) {
          Column(modifier = Modifier.weight(1f)) {
            Text(
              text = "Front-Camera Gesture Mirror (Opt-In)",
              color = TextPrimary,
              fontSize = 13.sp,
              fontWeight = FontWeight.Bold
            )
            Text(
              text = "On-device RAM-only • Never saved",
              color = MintAccent,
              fontSize = 11.sp,
              fontWeight = FontWeight.SemiBold
            )
          }
          Switch(
            checked = playState.frontCameraGestureMirrorEnabled,
            enabled = playState.performanceTier != "severe",
            onCheckedChange = onToggleGestureMirror,
            modifier = Modifier.semantics { contentDescription = "Opt in to Front-Camera Gesture Mirror, on-device RAM-only, never saved" },
            colors = SwitchDefaults.colors(checkedThumbColor = MintAccent)
          )
        }
        val mirrorStatus = when {
          playState.performanceTier == "severe" || playState.isGestureMirrorPausedByThermal ->
            "Auto-paused on severe thermal tier to preserve Pixel headroom."
          playState.isGestureMirrorActive ->
            "Active (160x120 luma in RAM) • Try Wave, Nod, or Peace sign!${playState.lastMirroredGesture?.let { " Last: $it" } ?: ""}"
          playState.frontCameraGestureMirrorEnabled ->
            "Starting front camera (mutually exclusive with rear AR Desk)..."
          else ->
            "OFF by default • Mirrors Wave, Nod, and Peace locally without disk or network access."
        }
        Text(
          text = mirrorStatus,
          color = TextMuted,
          fontSize = 11.sp,
          lineHeight = 15.sp
        )
      }
    }
  }
}

@Composable
private fun PlayOptionChip(
  label: String,
  selected: Boolean,
  semanticsDesc: String,
  onClick: () -> Unit
) {
  FilterChip(
    selected = selected,
    onClick = onClick,
    label = { Text(label, fontSize = 11.5.sp) },
    modifier = Modifier
      .defaultMinSize(minHeight = 48.dp)
      .semantics { contentDescription = semanticsDesc },
    colors = FilterChipDefaults.filterChipColors(
      selectedContainerColor = RoyalBlue,
      selectedLabelColor = Color.White
    )
  )
}

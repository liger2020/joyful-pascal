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
import com.joyfulpascal.companion.ai.ChameleonLightSource
import com.joyfulpascal.companion.ai.RoomAcousticPreset
import com.joyfulpascal.companion.ui.main.RealityLockUiState
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.RoyalBlue
import com.joyfulpascal.companion.ui.theme.TextMuted
import com.joyfulpascal.companion.ui.theme.TextPrimary
import kotlin.math.roundToInt

/**
 * Material 3 card for Feature #16 (C5) Digital Twin Reality Lock (+ Wave 3.1 Chameleon Light &
 * Whisper-to-Room Acoustics). All interactive touch targets >= 48dp.
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun StudioRealityLockCard(
  uiState: RealityLockUiState,
  onToggleMaster: (Boolean) -> Unit,
  onSelectLightSource: (ChameleonLightSource) -> Unit,
  onStrengthChanged: (Float) -> Unit,
  onManualKelvinChanged: (Float) -> Unit,
  onSelectAcousticPreset: (RoomAcousticPreset) -> Unit,
  onWetScaleChanged: (Float) -> Unit,
  onToggleLanScalarSync: (Boolean) -> Unit
) {
  val prefs = uiState.preferences
  val eff = uiState.effectiveState

  Surface(
    shape = RoundedCornerShape(14.dp),
    color = Color(0x281B3A4B),
    border = BorderStroke(1.dp, if (eff.isActive) MintAccent.copy(alpha = 0.65f) else Color(0x33FFFFFF)),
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
            text = "Digital Twin Reality Lock (C5)",
            color = MintAccent,
            fontSize = 13.5.sp,
            fontWeight = FontWeight.Bold
          )
          Text(
            text = eff.glassBoxSummary,
            color = if (eff.isActive) TextPrimary else TextMuted,
            fontSize = 11.sp
          )
        }
        Switch(
          checked = prefs.masterEnabled,
          onCheckedChange = onToggleMaster,
          modifier = Modifier
            .defaultMinSize(minWidth = 48.dp, minHeight = 48.dp)
            .semantics { contentDescription = "Toggle Digital Twin Reality Lock" }
        )
      }

      if (prefs.masterEnabled) {
        Text("Chameleon Light Source (+/-18% Cel-Safe)", color = TextMuted, fontSize = 11.5.sp)
        FlowRow(
          horizontalArrangement = Arrangement.spacedBy(6.dp),
          verticalArrangement = Arrangement.spacedBy(4.dp)
        ) {
          listOf(
            ChameleonLightSource.AndroidLightSensorLan to "Phone Light",
            ChameleonLightSource.SplatRoomDerived to "Splat Room",
            ChameleonLightSource.ManualKelvin to "Manual K",
            ChameleonLightSource.Off to "Light Off"
          ).forEach { (src, label) ->
            FilterChip(
              selected = prefs.chameleonLightSource == src.wire,
              onClick = { onSelectLightSource(src) },
              label = { Text(label, fontSize = 11.sp) },
              modifier = Modifier
                .defaultMinSize(minHeight = 48.dp)
                .semantics { contentDescription = "Select Chameleon Light source $label" },
              colors = FilterChipDefaults.filterChipColors(
                selectedContainerColor = RoyalBlue,
                selectedLabelColor = Color.White
              )
            )
          }
        }

        Column {
          Text(
            "Chameleon Tint Strength: ${(prefs.chameleonStrength01 * 100f).roundToInt()}%",
            color = TextPrimary,
            fontSize = 11.5.sp
          )
          Slider(
            value = prefs.chameleonStrength01,
            onValueChange = onStrengthChanged,
            valueRange = 0f..1f
          )
        }

        if (prefs.chameleonLightSource == ChameleonLightSource.ManualKelvin.wire) {
          Column {
            Text(
              "Manual Room Kelvin: ${prefs.manualKelvin.roundToInt()}K",
              color = TextPrimary,
              fontSize = 11.5.sp
            )
            Slider(
              value = prefs.manualKelvin,
              onValueChange = onManualKelvinChanged,
              valueRange = 2400f..9000f
            )
          }
        }

        Text("Whisper-to-Room Acoustics (ASMR-Safe Clamped)", color = TextMuted, fontSize = 11.5.sp)
        FlowRow(
          horizontalArrangement = Arrangement.spacedBy(6.dp),
          verticalArrangement = Arrangement.spacedBy(4.dp)
        ) {
          listOf(
            RoomAcousticPreset.SplatAutoDerived to "Auto Room",
            RoomAcousticPreset.IntimateDesk to "Desk",
            RoomAcousticPreset.CozyBedroom to "Bedroom",
            RoomAcousticPreset.CafeLounge to "Cafe",
            RoomAcousticPreset.OpenHall to "Hall",
            RoomAcousticPreset.Off to "Dry"
          ).forEach { (preset, label) ->
            FilterChip(
              selected = prefs.acousticsPreset == preset.wire,
              onClick = { onSelectAcousticPreset(preset) },
              label = { Text(label, fontSize = 11.sp) },
              modifier = Modifier
                .defaultMinSize(minHeight = 48.dp)
                .semantics { contentDescription = "Select room acoustics preset $label" },
              colors = FilterChipDefaults.filterChipColors(
                selectedContainerColor = RoyalBlue,
                selectedLabelColor = Color.White
              )
            )
          }
        }

        Column {
          Text(
            "Room Wet Mix: ${(prefs.acousticsWetScale01 * 100f).roundToInt()}% (Eff ${(eff.acoustics.wetMix01 * 100f).roundToInt()}%)",
            color = TextPrimary,
            fontSize = 11.5.sp
          )
          Slider(
            value = prefs.acousticsWetScale01,
            onValueChange = onWetScaleChanged,
            valueRange = 0f..1f
          )
        }

        Row(
          modifier = Modifier.fillMaxWidth(),
          verticalAlignment = Alignment.CenterVertically,
          horizontalArrangement = Arrangement.SpaceBetween
        ) {
          Text(
            "Relay Light Scalars to PC over LAN (Zero Pixels)",
            color = TextMuted,
            fontSize = 11.sp,
            modifier = Modifier.weight(1f)
          )
          Switch(
            checked = prefs.lanScalarSyncEnabled,
            onCheckedChange = onToggleLanScalarSync,
            modifier = Modifier
              .defaultMinSize(minWidth = 48.dp, minHeight = 48.dp)
              .semantics { contentDescription = "Toggle LAN light scalar relay" }
          )
        }
      }
    }
  }
}

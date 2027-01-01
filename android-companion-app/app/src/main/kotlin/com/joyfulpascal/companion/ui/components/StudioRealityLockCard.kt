package com.joyfulpascal.companion.ui.components

import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.defaultMinSize
import androidx.compose.material3.Switch
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.joyfulpascal.companion.ai.ChameleonLightSource
import com.joyfulpascal.companion.ai.RoomAcousticPreset
import com.joyfulpascal.companion.ui.main.RealityLockUiState
import com.joyfulpascal.companion.ui.theme.MintAccent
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

  StudioSectionCard(
    containerColor = Color(0x281B3A4B),
    borderColor = if (eff.isActive) MintAccent.copy(alpha = 0.65f) else Color(0x33FFFFFF)
  ) {
    StudioCardHeader(
      title = "Digital Twin Reality Lock (C5)",
      subtitle = eff.glassBoxSummary,
      titleColor = MintAccent,
      subtitleColor = if (eff.isActive) TextPrimary else TextMuted,
      titleFontSize = 13.5.sp,
      trailing = {
        Switch(
          checked = prefs.masterEnabled,
          onCheckedChange = onToggleMaster,
          modifier = Modifier
            .defaultMinSize(minWidth = 48.dp, minHeight = 48.dp)
            .semantics { contentDescription = "Toggle Digital Twin Reality Lock" }
        )
      }
    )

    if (prefs.masterEnabled) {
      StudioChipGroup(label = "Chameleon Light Source (+/-18% Cel-Safe)") {
        listOf(
          ChameleonLightSource.AndroidLightSensorLan to "Phone Light",
          ChameleonLightSource.SplatRoomDerived to "Splat Room",
          ChameleonLightSource.ManualKelvin to "Manual K",
          ChameleonLightSource.Off to "Light Off"
        ).forEach { (src, label) ->
          StudioFilterChip(
            label = label,
            selected = prefs.chameleonLightSource == src.wire,
            onClick = { onSelectLightSource(src) },
            semanticsDescription = "Select Chameleon Light source $label"
          )
        }
      }

      StudioSliderRow(
        label = "Chameleon Tint Strength: ${(prefs.chameleonStrength01 * 100f).roundToInt()}%",
        value = prefs.chameleonStrength01,
        onValueChange = onStrengthChanged
      )

      if (prefs.chameleonLightSource == ChameleonLightSource.ManualKelvin.wire) {
        StudioSliderRow(
          label = "Manual Room Kelvin: ${prefs.manualKelvin.roundToInt()}K",
          value = prefs.manualKelvin,
          onValueChange = onManualKelvinChanged,
          valueRange = 2400f..9000f
        )
      }

      StudioChipGroup(label = "Whisper-to-Room Acoustics (ASMR-Safe Clamped)") {
        listOf(
          RoomAcousticPreset.SplatAutoDerived to "Auto Room",
          RoomAcousticPreset.IntimateDesk to "Desk",
          RoomAcousticPreset.CozyBedroom to "Bedroom",
          RoomAcousticPreset.CafeLounge to "Cafe",
          RoomAcousticPreset.OpenHall to "Hall",
          RoomAcousticPreset.Off to "Dry"
        ).forEach { (preset, label) ->
          StudioFilterChip(
            label = label,
            selected = prefs.acousticsPreset == preset.wire,
            onClick = { onSelectAcousticPreset(preset) },
            semanticsDescription = "Select room acoustics preset $label"
          )
        }
      }

      StudioSliderRow(
        label = "Room Wet Mix: ${(prefs.acousticsWetScale01 * 100f).roundToInt()}% (Eff ${(eff.acoustics.wetMix01 * 100f).roundToInt()}%)",
        value = prefs.acousticsWetScale01,
        onValueChange = onWetScaleChanged
      )

      StudioToggleRow(
        title = "Relay Light Scalars to PC over LAN (Zero Pixels)",
        checked = prefs.lanScalarSyncEnabled,
        onCheckedChange = onToggleLanScalarSync,
        titleColor = TextMuted,
        titleFontSize = 11.sp,
        switchContentDescription = "Toggle LAN light scalar relay"
      )
    }
  }
}

package com.joyfulpascal.companion.ui.components

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.joyfulpascal.companion.data.LookDevShaderLabProfile
import com.joyfulpascal.companion.ui.main.LookDevLabUiState
import com.joyfulpascal.companion.ui.theme.MintAccent
import java.util.Locale

/**
 * Collapsible Live Dual-Style Shader Lab (U4) card mounted inside Studio Tab 0 (Avatar).
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun StudioLookDevLabCard(
  labState: LookDevLabUiState,
  onSelectPreset: (String) -> Unit,
  onUpdateProfile: ((LookDevShaderLabProfile) -> LookDevShaderLabProfile) -> Unit,
  onRebakeSdf: () -> Unit,
  onResetLab: () -> Unit,
  onSelectLumenMirrorTier: (String) -> Unit = {}
) {
  var expanded by rememberSaveable { mutableStateOf(false) }
  val profile = labState.profile

  StudioSectionCard(borderColor = Color.White.copy(alpha = 0.1f)) {
    StudioCollapsibleCardHeader(
      title = "Live Dual-Style Shader Lab",
      subtitle = "SDF: ${labState.sdfSourceLabel} • ${LookDevShaderLabProfile.displayLabel(profile.presetId)} • Lumen: ${LookDevShaderLabProfile.lumenTierDisplayLabel(profile.lumenMirrorTier)}",
      expanded = expanded,
      onToggleExpanded = { expanded = !expanded }
    )

    if (expanded) {
      StudioChipGroup {
        LookDevShaderLabProfile.ORDERED_PRESET_IDS.forEach { presetId ->
          StudioFilterChip(
            label = LookDevShaderLabProfile.displayLabel(presetId),
            selected = profile.presetId.equals(presetId, ignoreCase = true),
            onClick = { onSelectPreset(presetId) },
            enforceMinTouchTarget = false,
            selectedContainerColor = null,
            selectedLabelColor = null
          )
        }
      }

      StudioSliderRow("SDF Softness", profile.sdfSoftness, { v -> onUpdateProfile { it.copy(sdfSoftness = v) } }, valueText = String.format(Locale.US, "%.3f", profile.sdfSoftness), valueRange = 0.005f..0.12f)
      StudioSliderRow("Coral SSS", profile.coralSssStrength, { v -> onUpdateProfile { it.copy(coralSssStrength = v) } }, valueText = String.format(Locale.US, "%.2f", profile.coralSssStrength), valueRange = 0.0f..1.0f)
      StudioSliderRow("PBR Skin SSS", profile.pbrSkinSssStrength, { v -> onUpdateProfile { it.copy(pbrSkinSssStrength = v) } }, valueText = String.format(Locale.US, "%.2f", profile.pbrSkinSssStrength), valueRange = 0.0f..1.0f)
      StudioSliderRow("Rim Scale", profile.rimIntensityScale, { v -> onUpdateProfile { it.copy(rimIntensityScale = v) } }, valueText = String.format(Locale.US, "%.2f", profile.rimIntensityScale), valueRange = 0.0f..2.0f)
      StudioSliderRow("Outline Width", profile.outlineWidthScale, { v -> onUpdateProfile { it.copy(outlineWidthScale = v) } }, valueText = String.format(Locale.US, "%.2f", profile.outlineWidthScale), valueRange = 0.0f..2.0f)
      StudioSliderRow("Hair Aniso", profile.hairAnisoStrength, { v -> onUpdateProfile { it.copy(hairAnisoStrength = v) } }, valueText = String.format(Locale.US, "%.2f", profile.hairAnisoStrength), valueRange = 0.0f..2.0f)
      StudioSliderRow("Micro-Crease", profile.microCreaseStrength, { v -> onUpdateProfile { it.copy(microCreaseStrength = v) } }, valueText = String.format(Locale.US, "%.2f", profile.microCreaseStrength), valueRange = 0.0f..1.5f)
      StudioSliderRow("Tear Meniscus", profile.tearMeniscusBoost, { v -> onUpdateProfile { it.copy(tearMeniscusBoost = v) } }, valueText = String.format(Locale.US, "%.2f", profile.tearMeniscusBoost), valueRange = 0.0f..1.5f)
      StudioSliderRow("Blush Boost", profile.blushBoost, { v -> onUpdateProfile { it.copy(blushBoost = v) } }, valueText = String.format(Locale.US, "%.2f", profile.blushBoost), valueRange = 0.0f..1.5f)

      StudioChipGroup(
        label = "Lumen Mirror Light (SH3 + Cel)",
        labelColor = MintAccent,
        labelFontWeight = FontWeight.SemiBold
      ) {
        LookDevShaderLabProfile.ORDERED_LUMEN_TIERS.forEach { tierId ->
          StudioFilterChip(
            label = LookDevShaderLabProfile.lumenTierDisplayLabel(tierId),
            selected = profile.lumenMirrorTier.equals(tierId, ignoreCase = true),
            onClick = { onSelectLumenMirrorTier(tierId) },
            enforceMinTouchTarget = false,
            selectedContainerColor = null,
            selectedLabelColor = null
          )
        }
      }

      Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.spacedBy(8.dp)
      ) {
        OutlinedButton(
          onClick = onRebakeSdf,
          modifier = Modifier.weight(1f),
          colors = ButtonDefaults.outlinedButtonColors(contentColor = MintAccent)
        ) {
          Text("Re-Bake SDF", fontSize = 11.5.sp)
        }
        OutlinedButton(
          onClick = onResetLab,
          modifier = Modifier.weight(1f)
        ) {
          Text("Reset Defaults", fontSize = 11.5.sp)
        }
      }
    }
  }
}

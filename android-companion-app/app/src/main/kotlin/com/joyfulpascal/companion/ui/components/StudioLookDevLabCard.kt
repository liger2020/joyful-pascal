package com.joyfulpascal.companion.ui.components

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Slider
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.joyfulpascal.companion.data.LookDevShaderLabProfile
import com.joyfulpascal.companion.ui.main.LookDevLabUiState
import com.joyfulpascal.companion.ui.theme.GlassCardBg
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.TextMuted
import com.joyfulpascal.companion.ui.theme.TextPrimary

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

  Surface(
    color = GlassCardBg,
    shape = RoundedCornerShape(14.dp),
    border = BorderStroke(1.dp, Color.White.copy(alpha = 0.1f))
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
          Text(
            text = "Live Dual-Style Shader Lab",
            fontSize = 13.5.sp,
            fontWeight = FontWeight.SemiBold,
            color = MintAccent
          )
          Text(
            text = "SDF: ${labState.sdfSourceLabel} • ${LookDevShaderLabProfile.displayLabel(profile.presetId)} • Lumen: ${LookDevShaderLabProfile.lumenTierDisplayLabel(profile.lumenMirrorTier)}",
            fontSize = 11.sp,
            color = TextMuted
          )
        }
        TextButton(onClick = { expanded = !expanded }) {
          Text(if (expanded) "Hide" else "Open", fontSize = 12.sp, color = MintAccent)
        }
      }

      if (expanded) {
        FlowRow(
          modifier = Modifier.fillMaxWidth(),
          horizontalArrangement = Arrangement.spacedBy(6.dp),
          verticalArrangement = Arrangement.spacedBy(4.dp)
        ) {
          LookDevShaderLabProfile.ORDERED_PRESET_IDS.forEach { presetId ->
            FilterChip(
              selected = profile.presetId.equals(presetId, ignoreCase = true),
              onClick = { onSelectPreset(presetId) },
              label = { Text(LookDevShaderLabProfile.displayLabel(presetId), fontSize = 11.sp) }
            )
          }
        }

        LabSliderRow("SDF Softness", profile.sdfSoftness, 0.005f..0.12f, "%.3f") { v ->
          onUpdateProfile { it.copy(sdfSoftness = v) }
        }
        LabSliderRow("Coral SSS", profile.coralSssStrength, 0.0f..1.0f, "%.2f") { v ->
          onUpdateProfile { it.copy(coralSssStrength = v) }
        }
        LabSliderRow("PBR Skin SSS", profile.pbrSkinSssStrength, 0.0f..1.0f, "%.2f") { v ->
          onUpdateProfile { it.copy(pbrSkinSssStrength = v) }
        }
        LabSliderRow("Rim Scale", profile.rimIntensityScale, 0.0f..2.0f, "%.2f") { v ->
          onUpdateProfile { it.copy(rimIntensityScale = v) }
        }
        LabSliderRow("Outline Width", profile.outlineWidthScale, 0.0f..2.0f, "%.2f") { v ->
          onUpdateProfile { it.copy(outlineWidthScale = v) }
        }
        LabSliderRow("Hair Aniso", profile.hairAnisoStrength, 0.0f..2.0f, "%.2f") { v ->
          onUpdateProfile { it.copy(hairAnisoStrength = v) }
        }
        LabSliderRow("Micro-Crease", profile.microCreaseStrength, 0.0f..1.5f, "%.2f") { v ->
          onUpdateProfile { it.copy(microCreaseStrength = v) }
        }
        LabSliderRow("Tear Meniscus", profile.tearMeniscusBoost, 0.0f..1.5f, "%.2f") { v ->
          onUpdateProfile { it.copy(tearMeniscusBoost = v) }
        }
        LabSliderRow("Blush Boost", profile.blushBoost, 0.0f..1.5f, "%.2f") { v ->
          onUpdateProfile { it.copy(blushBoost = v) }
        }

        Text(
          text = "Lumen Mirror Light (SH3 + Cel)",
          fontSize = 11.5.sp,
          fontWeight = FontWeight.SemiBold,
          color = MintAccent
        )
        FlowRow(
          modifier = Modifier.fillMaxWidth(),
          horizontalArrangement = Arrangement.spacedBy(6.dp),
          verticalArrangement = Arrangement.spacedBy(4.dp)
        ) {
          LookDevShaderLabProfile.ORDERED_LUMEN_TIERS.forEach { tierId ->
            FilterChip(
              selected = profile.lumenMirrorTier.equals(tierId, ignoreCase = true),
              onClick = { onSelectLumenMirrorTier(tierId) },
              label = { Text(LookDevShaderLabProfile.lumenTierDisplayLabel(tierId), fontSize = 11.sp) }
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
}

@Composable
private fun LabSliderRow(
  label: String,
  value: Float,
  range: ClosedFloatingPointRange<Float>,
  fmt: String,
  onValueChange: (Float) -> Unit
) {
  Column(verticalArrangement = Arrangement.spacedBy(2.dp)) {
    Row(
      modifier = Modifier.fillMaxWidth(),
      horizontalArrangement = Arrangement.SpaceBetween
    ) {
      Text(label, fontSize = 11.5.sp, color = TextPrimary)
      Text(String.format(java.util.Locale.US, fmt, value), fontSize = 11.sp, color = MintAccent)
    }
    Slider(
      value = value.coerceIn(range.start, range.endInclusive),
      onValueChange = onValueChange,
      valueRange = range
    )
  }
}

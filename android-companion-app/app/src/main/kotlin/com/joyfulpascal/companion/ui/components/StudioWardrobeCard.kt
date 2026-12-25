package com.joyfulpascal.companion.ui.components

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.defaultMinSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.ExpandLess
import androidx.compose.material.icons.filled.ExpandMore
import androidx.compose.material.icons.filled.FolderOpen
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Slider
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.core.graphics.toColorInt
import com.joyfulpascal.companion.ui.main.WardrobeStudioDelegate
import com.joyfulpascal.companion.ui.main.WardrobeStudioUiState
import com.joyfulpascal.companion.ui.theme.GlassCardBg
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.RoyalBlue
import com.joyfulpascal.companion.ui.theme.TextMuted
import com.joyfulpascal.companion.ui.theme.TextPrimary

/**
 * Collapsible Wardrobe 2.0 & Live Fabric Studio card embedded inside [StudioAvatarTab],
 * keeping all existing 0..8 Studio workspace tabs unchanged.
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun StudioWardrobeCard(
  wardrobeState: WardrobeStudioUiState,
  onSelectFabricPreset: (String) -> Unit,
  onSelectWeaveMode: (String) -> Unit,
  onSelectPrimaryTint: (String) -> Unit,
  onSelectAccentTint: (String) -> Unit,
  onRoughnessChanged: (Float) -> Unit,
  onSheenChanged: (Float) -> Unit,
  onMetallicTrimChanged: (Float) -> Unit,
  onResetFabric: () -> Unit,
  onSelectBuiltInAccessory: (slot: String, accessoryId: String) -> Unit,
  onPickCustomAccessoryGlb: (slot: String) -> Unit,
  onClearModularSlot: (slot: String) -> Unit,
  onToggleDeskChairColliders: (Boolean) -> Unit
) {
  var expanded by rememberSaveable { mutableStateOf(false) }
  val st = wardrobeState.state
  val activeLayerCount = listOf(
    st.eyewearId != "None" || wardrobeState.customSlotUrls.containsKey("Eyewear"),
    st.headwearId != "None" || wardrobeState.customSlotUrls.containsKey("Headwear"),
    st.neckwearId != "None" || wardrobeState.customSlotUrls.containsKey("Neckwear"),
    st.shouldersId != "None" || wardrobeState.customSlotUrls.containsKey("Shoulders")
  ).count { it }

  Surface(
    color = GlassCardBg,
    shape = RoundedCornerShape(14.dp),
    border = BorderStroke(1.dp, MintAccent.copy(alpha = 0.28f))
  ) {
    Column(
      modifier = Modifier.padding(12.dp),
      verticalArrangement = Arrangement.spacedBy(10.dp)
    ) {
      Row(
        modifier = Modifier
          .fillMaxWidth()
          .defaultMinSize(minHeight = 48.dp)
          .clickable(role = Role.Button) { expanded = !expanded }
          .semantics { contentDescription = "Toggle Wardrobe 2.0 and Live Fabric Studio" },
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically
      ) {
        Column(modifier = Modifier.weight(1f)) {
          Text(
            text = "Wardrobe 2.0 & Live Fabric Studio",
            color = TextPrimary,
            fontSize = 13.sp,
            fontWeight = FontWeight.Bold
          )
          Text(
            text = "${st.fabricPresetId} • ${st.weaveMode} • $activeLayerCount layered",
            color = MintAccent,
            fontSize = 11.sp,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis
          )
        }
        Icon(
          imageVector = if (expanded) Icons.Default.ExpandLess else Icons.Default.ExpandMore,
          contentDescription = if (expanded) "Collapse Wardrobe 2.0" else "Expand Wardrobe 2.0",
          tint = MintAccent
        )
      }

      if (expanded) {
        Row(
          modifier = Modifier.fillMaxWidth(),
          horizontalArrangement = Arrangement.SpaceBetween,
          verticalAlignment = Alignment.CenterVertically
        ) {
          Text("Fabric Presets", color = TextMuted, fontSize = 12.sp)
          OutlinedButton(
            onClick = onResetFabric,
            contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp),
            modifier = Modifier.defaultMinSize(minHeight = 48.dp)
          ) {
            Text("Reset Fabric", fontSize = 11.5.sp, color = MintAccent)
          }
        }

        FlowRow(
          horizontalArrangement = Arrangement.spacedBy(6.dp),
          verticalArrangement = Arrangement.spacedBy(6.dp)
        ) {
          WardrobeStudioDelegate.FABRIC_PRESETS.forEach { preset ->
            WardrobeChip(
              label = preset.displayName,
              selected = st.fabricPresetId.equals(preset.presetId, ignoreCase = true),
              semanticsDesc = "Select ${preset.displayName} fabric preset",
              onClick = { onSelectFabricPreset(preset.presetId) }
            )
          }
        }

        Text("Primary Fabric Tint (${st.primaryTintHex})", color = TextMuted, fontSize = 12.sp)
        TintSwatchRow(
          selectedHex = st.primaryTintHex,
          roleLabel = "Primary",
          onSelectHex = onSelectPrimaryTint
        )

        Text("Accent & Ribbon Tint (${st.accentTintHex})", color = TextMuted, fontSize = 12.sp)
        TintSwatchRow(
          selectedHex = st.accentTintHex,
          roleLabel = "Accent",
          onSelectHex = onSelectAccentTint
        )

        Text("Fabric Weave", color = TextMuted, fontSize = 12.sp)
        FlowRow(
          horizontalArrangement = Arrangement.spacedBy(6.dp),
          verticalArrangement = Arrangement.spacedBy(6.dp)
        ) {
          WardrobeStudioDelegate.WEAVE_MODES.forEach { (weaveId, label) ->
            WardrobeChip(
              label = label,
              selected = st.weaveMode.equals(weaveId, ignoreCase = true),
              semanticsDesc = "Select $label fabric weave",
              onClick = { onSelectWeaveMode(weaveId) }
            )
          }
        }

        FabricSliderRow(
          label = "Cloth Roughness",
          value = st.roughness01,
          onValueChange = onRoughnessChanged
        )
        FabricSliderRow(
          label = "Velvet / Silk Sheen",
          value = st.sheen01,
          onValueChange = onSheenChanged
        )
        FabricSliderRow(
          label = "Metallic Trim Boost",
          value = st.metallicTrim01,
          onValueChange = onMetallicTrimChanged
        )

        Text("Modular Accessory Layers", color = TextPrimary, fontSize = 12.5.sp, fontWeight = FontWeight.SemiBold)
        WardrobeStudioDelegate.SLOT_BUILT_INS.forEach { (slot, options) ->
          val activeBuiltIn = when (slot) {
            "Eyewear" -> st.eyewearId
            "Headwear" -> st.headwearId
            "Neckwear" -> st.neckwearId
            "Shoulders" -> st.shouldersId
            else -> "None"
          }
          val customLabel = wardrobeState.customSlotLabels[slot]
          Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
            Row(
              modifier = Modifier.fillMaxWidth(),
              horizontalArrangement = Arrangement.SpaceBetween,
              verticalAlignment = Alignment.CenterVertically
            ) {
              Text(
                text = if (customLabel != null) "$slot (Custom: $customLabel)" else slot,
                color = TextMuted,
                fontSize = 11.5.sp,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
                modifier = Modifier.weight(1f)
              )
              Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                OutlinedButton(
                  onClick = { onPickCustomAccessoryGlb(slot) },
                  enabled = !wardrobeState.isImportingGlb,
                  contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp),
                  modifier = Modifier.defaultMinSize(minHeight = 48.dp)
                ) {
                  Icon(Icons.Default.FolderOpen, contentDescription = null, tint = MintAccent, modifier = Modifier.size(14.dp))
                  Spacer(modifier = Modifier.width(4.dp))
                  Text(".glb", fontSize = 11.sp, color = MintAccent)
                }
                if (activeBuiltIn != "None" || customLabel != null) {
                  OutlinedButton(
                    onClick = { onClearModularSlot(slot) },
                    contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp),
                    modifier = Modifier.defaultMinSize(minHeight = 48.dp)
                  ) {
                    Text("Clear", fontSize = 11.sp, color = TextPrimary)
                  }
                }
              }
            }
            FlowRow(
              horizontalArrangement = Arrangement.spacedBy(6.dp),
              verticalArrangement = Arrangement.spacedBy(4.dp)
            ) {
              options.forEach { (id, label) ->
                val isSelected = customLabel == null && activeBuiltIn.equals(id, ignoreCase = true)
                WardrobeChip(
                  label = label,
                  selected = isSelected,
                  semanticsDesc = "Equip $label on $slot",
                  onClick = { onSelectBuiltInAccessory(slot, id) }
                )
              }
            }
          }
        }

        Row(
          modifier = Modifier.fillMaxWidth(),
          horizontalArrangement = Arrangement.SpaceBetween,
          verticalAlignment = Alignment.CenterVertically
        ) {
          Column(modifier = Modifier.weight(1f)) {
            Text("Seated Desk & Chair Colliders", color = TextPrimary, fontSize = 12.5.sp)
            Text(
              "Prevents skirt & rear hair clipping into desk or chair",
              color = TextMuted,
              fontSize = 10.5.sp
            )
          }
          Switch(
            checked = st.deskChairCollidersEnabled,
            onCheckedChange = onToggleDeskChairColliders,
            colors = SwitchDefaults.colors(checkedThumbColor = MintAccent)
          )
        }
      }
    }
  }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun TintSwatchRow(
  selectedHex: String,
  roleLabel: String,
  onSelectHex: (String) -> Unit
) {
  FlowRow(
    horizontalArrangement = Arrangement.spacedBy(8.dp),
    verticalArrangement = Arrangement.spacedBy(6.dp)
  ) {
    WardrobeStudioDelegate.TINT_SWATCHES.forEach { (hex, label) ->
      val isSelected = selectedHex.equals(hex, ignoreCase = true)
      val swatchColor = runCatching { Color(hex.toColorInt()) }.getOrDefault(Color.White)
      Box(
        contentAlignment = Alignment.Center,
        modifier = Modifier
          .size(48.dp)
          .clip(CircleShape)
          .clickable(role = Role.RadioButton) { onSelectHex(hex) }
          .semantics { contentDescription = "$roleLabel tint $label" }
      ) {
        Box(
          modifier = Modifier
            .size(34.dp)
            .clip(CircleShape)
            .background(swatchColor)
            .border(
              width = if (isSelected) 2.5.dp else 1.dp,
              color = if (isSelected) MintAccent else Color.White.copy(alpha = 0.35f),
              shape = CircleShape
            )
        )
      }
    }
  }
}

@Composable
private fun FabricSliderRow(
  label: String,
  value: Float,
  onValueChange: (Float) -> Unit
) {
  val clamped = if (value.isFinite()) value.coerceIn(0f, 1f) else 0f
  Column(verticalArrangement = Arrangement.spacedBy(2.dp)) {
    Row(
      modifier = Modifier.fillMaxWidth(),
      horizontalArrangement = Arrangement.SpaceBetween
    ) {
      Text(label, color = TextPrimary, fontSize = 12.sp)
      Text("${(clamped * 100).toInt()}%", color = MintAccent, fontSize = 12.sp)
    }
    Slider(
      value = clamped,
      onValueChange = onValueChange,
      valueRange = 0f..1f
    )
  }
}

@Composable
private fun WardrobeChip(
  label: String,
  selected: Boolean,
  semanticsDesc: String,
  onClick: () -> Unit
) {
  FilterChip(
    selected = selected,
    onClick = onClick,
    label = { Text(label, fontSize = 11.sp) },
    modifier = Modifier
      .defaultMinSize(minHeight = 48.dp)
      .semantics { contentDescription = semanticsDesc },
    colors = FilterChipDefaults.filterChipColors(
      selectedContainerColor = RoyalBlue,
      selectedLabelColor = Color.White
    )
  )
}

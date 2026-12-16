package com.joyfulpascal.companion.ui.components

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.layout.Arrangement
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
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.DeleteOutline
import androidx.compose.material.icons.filled.FolderOpen
import androidx.compose.material.icons.filled.RecordVoiceOver
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.joyfulpascal.companion.data.ModPackSummary
import com.joyfulpascal.companion.ui.main.CompanionUiState
import com.joyfulpascal.companion.ui.theme.GlassCardBg
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.RoyalBlue
import com.joyfulpascal.companion.ui.theme.TextMuted
import com.joyfulpascal.companion.ui.theme.TextPrimary
import com.joyfulpascal.companion.voice.VoiceAndLipSyncManager

@OptIn(ExperimentalLayoutApi::class)
@Composable
fun StudioCreatorPacksTab(
  state: CompanionUiState,
  onImportCreatorPack: () -> Unit,
  onSelectVoicePack: (String) -> Unit,
  onApplyCreatorPack: (ModPackSummary) -> Unit,
  onRemoveCreatorPack: (String) -> Unit
) {
  // 1. Import Sandboxed Creator Mod Pack Card
  Surface(
    color = GlassCardBg,
    shape = RoundedCornerShape(14.dp),
    border = BorderStroke(1.dp, MintAccent.copy(alpha = 0.28f))
  ) {
    Column(
      modifier = Modifier.padding(12.dp),
      verticalArrangement = Arrangement.spacedBy(10.dp)
    ) {
      Text(
        text = "Sandboxed Creator Mod Packs",
        color = TextPrimary,
        fontSize = 13.5.sp,
        fontWeight = FontWeight.Bold
      )
      Text(
        text = "Import offline .miyukipack, .zip, or pack.json bundles (voice packs, Gaussian Splat rooms, and companion presets). Validated against zip-slip and strict extension allowlist.",
        color = TextMuted,
        fontSize = 11.5.sp
      )
      Button(
        onClick = onImportCreatorPack,
        colors = ButtonDefaults.buttonColors(containerColor = RoyalBlue),
        modifier = Modifier
          .fillMaxWidth()
          .defaultMinSize(minHeight = 48.dp)
      ) {
        Icon(Icons.Default.FolderOpen, contentDescription = null, modifier = Modifier.size(18.dp))
        Spacer(modifier = Modifier.width(8.dp))
        Text("+ Import Mod Pack (.miyukipack/.zip)", fontSize = 12.sp, fontWeight = FontWeight.SemiBold)
      }
    }
  }

  // 2. Voice Pack Selector (Built-in Desktop-aligned presets + installed Creator Voice Packs)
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
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(8.dp)
      ) {
        Icon(Icons.Default.RecordVoiceOver, contentDescription = null, tint = MintAccent, modifier = Modifier.size(18.dp))
        Text(
          text = "Voice Packs (${state.activeVoicePackId})",
          color = TextPrimary,
          fontSize = 13.sp,
          fontWeight = FontWeight.Bold
        )
      }

      val customVoicePairs = state.installedModPacks
        .filter { it.voicePresetId.isNotBlank() }
        .map { it.voicePresetId to "${it.name} (Pack)" }
      val builtInPairs = VoiceAndLipSyncManager.BUILTIN_VOICE_PACKS.map { it.packId to it.displayName }
      val allVoiceOptions = (builtInPairs + customVoicePairs).distinctBy { it.first.lowercase() }

      FlowRow(
        horizontalArrangement = Arrangement.spacedBy(8.dp),
        verticalArrangement = Arrangement.spacedBy(6.dp)
      ) {
        allVoiceOptions.forEach { (presetId, label) ->
          FilterChip(
            selected = state.activeVoicePackId.equals(presetId, ignoreCase = true),
            onClick = { onSelectVoicePack(presetId) },
            label = { Text(label, fontSize = 11.5.sp) },
            modifier = Modifier
              .defaultMinSize(minHeight = 48.dp)
              .semantics { contentDescription = "Select voice pack $label" },
            colors = FilterChipDefaults.filterChipColors(
              selectedContainerColor = RoyalBlue,
              selectedLabelColor = Color.White
            )
          )
        }
      }
    }
  }

  // 3. Installed Mod Packs List
  Surface(
    color = GlassCardBg,
    shape = RoundedCornerShape(14.dp),
    border = BorderStroke(1.dp, Color.White.copy(alpha = 0.1f))
  ) {
    Column(
      modifier = Modifier.padding(12.dp),
      verticalArrangement = Arrangement.spacedBy(8.dp)
    ) {
      Text(
        text = "Installed Mod Packs (${state.installedModPacks.size})",
        color = TextPrimary,
        fontSize = 13.sp,
        fontWeight = FontWeight.Bold
      )
      if (state.installedModPacks.isEmpty()) {
        Text(
          text = "No creator packs installed yet. Import a .miyukipack or .zip archive above.",
          color = TextMuted,
          fontSize = 11.5.sp
        )
      } else {
        state.installedModPacks.forEach { pack ->
          Surface(
            color = Color(0xFF131D34),
            shape = RoundedCornerShape(10.dp),
            border = BorderStroke(1.dp, Color.White.copy(alpha = 0.08f)),
            modifier = Modifier.fillMaxWidth()
          ) {
            Row(
              modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 10.dp, vertical = 8.dp),
              horizontalArrangement = Arrangement.SpaceBetween,
              verticalAlignment = Alignment.CenterVertically
            ) {
              Column(modifier = Modifier.weight(1f)) {
                Text(
                  text = pack.name,
                  color = TextPrimary,
                  fontSize = 12.5.sp,
                  fontWeight = FontWeight.SemiBold,
                  maxLines = 1,
                  overflow = TextOverflow.Ellipsis
                )
                Text(
                  text = "${pack.kind} • v${pack.version} • by ${pack.author} • ${pack.entryCount} files",
                  color = TextMuted,
                  fontSize = 10.5.sp,
                  maxLines = 1,
                  overflow = TextOverflow.Ellipsis
                )
              }
              Row(
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(4.dp)
              ) {
                OutlinedButton(
                  onClick = { onApplyCreatorPack(pack) },
                  contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp),
                  modifier = Modifier
                    .defaultMinSize(minHeight = 48.dp)
                    .semantics { contentDescription = "Apply pack ${pack.name}" }
                ) {
                  Text("Apply", color = MintAccent, fontSize = 11.5.sp)
                }
                IconButton(
                  onClick = { onRemoveCreatorPack(pack.packId) },
                  modifier = Modifier.defaultMinSize(minWidth = 48.dp, minHeight = 48.dp)
                ) {
                  Icon(
                    imageVector = Icons.Default.DeleteOutline,
                    contentDescription = "Remove pack ${pack.name}",
                    tint = TextMuted,
                    modifier = Modifier.size(18.dp)
                  )
                }
              }
            }
          }
        }
      }
    }
  }

  // 4. Synced Desktop Packs Section
  if (state.syncedRemoteModPacks.isNotEmpty()) {
    Surface(
      color = GlassCardBg,
      shape = RoundedCornerShape(14.dp),
      border = BorderStroke(1.dp, Color.White.copy(alpha = 0.1f))
    ) {
      Column(
        modifier = Modifier.padding(12.dp),
        verticalArrangement = Arrangement.spacedBy(6.dp)
      ) {
        Text(
          text = "Synced Desktop Packs (${state.syncedRemoteModPacks.size})",
          color = MintAccent,
          fontSize = 12.5.sp,
          fontWeight = FontWeight.Bold
        )
        Text(
          text = "Synced via LAN Sync v2 — import the matching .miyukipack archive on Pixel for offline assets.",
          color = TextMuted,
          fontSize = 11.sp
        )
        state.syncedRemoteModPacks.forEach { remote ->
          Text(
            text = "• ${remote.name} (${remote.kind} • v${remote.version} • ${remote.author})",
            color = TextPrimary,
            fontSize = 11.5.sp,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis
          )
        }
      }
    }
  }
}

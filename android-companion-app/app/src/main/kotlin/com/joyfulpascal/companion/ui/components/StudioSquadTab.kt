package com.joyfulpascal.companion.ui.components

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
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
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.Groups
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.Stop
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.core.graphics.toColorInt
import com.joyfulpascal.companion.ai.ConcertRemoteCommandVerb
import com.joyfulpascal.companion.data.RosterStore
import com.joyfulpascal.companion.ui.main.CompanionUiState
import com.joyfulpascal.companion.ui.main.LiveConcertRemoteUiState
import com.joyfulpascal.companion.ui.theme.GlassCardBg
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.RoyalBlue
import com.joyfulpascal.companion.ui.theme.TextMuted
import com.joyfulpascal.companion.ui.theme.TextPrimary

@OptIn(ExperimentalLayoutApi::class)
@Composable
fun StudioSquadTab(
  state: CompanionUiState,
  onSelectCharacter: (String) -> Unit,
  onCloneMixedCharacter: () -> Unit,
  onCycleCharacterStyle: (String) -> Unit,
  onToggleSquadMember: (String) -> Unit,
  onDeleteCharacter: (String) -> Unit,
  onSelectSquadCount: (Int) -> Unit,
  onSelectFormation: (String) -> Unit,
  onSelectSyncPattern: (String) -> Unit,
  onCanonBeatLagChanged: (Float) -> Unit,
  onStartGroupDance: () -> Unit,
  onStopGroupDance: () -> Unit,
  liveConcertState: LiveConcertRemoteUiState = LiveConcertRemoteUiState(),
  onSendConcertCommand: (ConcertRemoteCommandVerb, String) -> Unit = { _, _ -> },
  onPollConcertStatus: () -> Unit = {}
) {
  val roster = state.characterRoster
  val cfg = roster.groupConfig
  val squadCount = cfg.squadCount.coerceIn(2, RosterStore.MAX_MOBILE_LAUNCH_SQUAD)
  val activeFormation = MiyukiBridgeScriptBuilder.normalizeGroupFormation(cfg.formation)
  val activeSyncPattern = MiyukiBridgeScriptBuilder.normalizeGroupSyncPattern(cfg.syncPattern)

  Surface(
    color = GlassCardBg,
    shape = RoundedCornerShape(14.dp),
    border = BorderStroke(1.dp, Color.White.copy(alpha = 0.1f))
  ) {
    Column(
      modifier = Modifier.padding(12.dp),
      verticalArrangement = Arrangement.spacedBy(10.dp)
    ) {
      Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically
      ) {
        Row(
          verticalAlignment = Alignment.CenterVertically,
          horizontalArrangement = Arrangement.spacedBy(6.dp)
        ) {
          Icon(Icons.Default.Groups, contentDescription = null, tint = MintAccent, modifier = Modifier.size(18.dp))
          Text(
            text = "Roster Vault (${roster.characters.size}/${RosterStore.MAX_ROSTER_ANDROID_UI})",
            color = TextPrimary,
            fontSize = 13.sp,
            fontWeight = FontWeight.Bold
          )
        }
        OutlinedButton(
          onClick = onCloneMixedCharacter,
          enabled = roster.characters.size < RosterStore.MAX_ROSTER_ANDROID_UI,
          contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp),
          modifier = Modifier
            .defaultMinSize(minHeight = 48.dp)
            .semantics { contentDescription = "Add mixed-style companion clone to Roster Vault" }
        ) {
          Text("+ Mixed Clone", fontSize = 11.5.sp, color = MintAccent)
        }
      }

      roster.characters.forEach { entry ->
        val isActive = entry.characterId == roster.activeCharacterId
        val inSquad = entry.characterId in cfg.rosterMemberIds
        val accentColor = runCatching { Color(entry.accentColorHex.toColorInt()) }.getOrDefault(MintAccent)
        val canDelete = !entry.isDefault && entry.characterId != RosterStore.PRIMARY_CHARACTER_ID

        Surface(
          color = if (isActive) Color(0xFF172544) else Color(0xFF0F172A),
          shape = RoundedCornerShape(12.dp),
          border = BorderStroke(1.dp, if (isActive) MintAccent.copy(alpha = 0.7f) else Color.White.copy(alpha = 0.1f))
        ) {
          Column(
            modifier = Modifier
              .fillMaxWidth()
              .padding(10.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp)
          ) {
            Row(
              modifier = Modifier.fillMaxWidth(),
              verticalAlignment = Alignment.CenterVertically,
              horizontalArrangement = Arrangement.SpaceBetween
            ) {
              Row(
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                modifier = Modifier.weight(1f)
              ) {
                Box(
                  modifier = Modifier
                    .size(10.dp)
                    .clip(CircleShape)
                    .background(accentColor)
                )
                Column {
                  Text(
                    text = entry.displayName,
                    color = TextPrimary,
                    fontSize = 12.5.sp,
                    fontWeight = FontWeight.SemiBold,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis
                  )
                  Text(
                    text = "${entry.renderStyleMode} • ${entry.vrmPath.ifBlank { "default" }}",
                    color = TextMuted,
                    fontSize = 10.5.sp,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis
                  )
                }
              }
              if (canDelete) {
                IconButton(
                  onClick = { onDeleteCharacter(entry.characterId) },
                  modifier = Modifier.size(48.dp)
                ) {
                  Icon(
                    imageVector = Icons.Default.Delete,
                    contentDescription = "Delete ${entry.displayName}",
                    tint = TextMuted,
                    modifier = Modifier.size(18.dp)
                  )
                }
              }
            }

            FlowRow(
              horizontalArrangement = Arrangement.spacedBy(6.dp),
              verticalArrangement = Arrangement.spacedBy(6.dp)
            ) {
              Button(
                onClick = { onSelectCharacter(entry.characterId) },
                colors = ButtonDefaults.buttonColors(
                  containerColor = if (isActive) MintAccent else RoyalBlue
                ),
                contentPadding = PaddingValues(horizontal = 12.dp, vertical = 6.dp),
                modifier = Modifier
                  .defaultMinSize(minHeight = 48.dp)
                  .semantics { contentDescription = "Activate ${entry.displayName}" }
              ) {
                Text(
                  text = if (isActive) "Active" else "Use",
                  color = if (isActive) Color(0xFF081020) else Color.White,
                  fontSize = 11.5.sp,
                  fontWeight = FontWeight.SemiBold
                )
              }
              OutlinedButton(
                onClick = { onCycleCharacterStyle(entry.characterId) },
                contentPadding = PaddingValues(horizontal = 12.dp, vertical = 6.dp),
                modifier = Modifier
                  .defaultMinSize(minHeight = 48.dp)
                  .semantics { contentDescription = "Cycle render style for ${entry.displayName}" }
              ) {
                Text("Style", fontSize = 11.5.sp, color = TextPrimary)
              }
              OutlinedButton(
                onClick = { onToggleSquadMember(entry.characterId) },
                border = BorderStroke(1.dp, if (inSquad) MintAccent else Color.White.copy(alpha = 0.25f)),
                contentPadding = PaddingValues(horizontal = 12.dp, vertical = 6.dp),
                modifier = Modifier
                  .defaultMinSize(minHeight = 48.dp)
                  .semantics { contentDescription = "Toggle ${entry.displayName} in squad" }
              ) {
                Text(
                  text = if (inSquad) "In Squad" else "+ Squad",
                  fontSize = 11.5.sp,
                  color = if (inSquad) MintAccent else TextMuted
                )
              }
            }
          }
        }
      }
    }
  }

  Surface(
    color = GlassCardBg,
    shape = RoundedCornerShape(14.dp),
    border = BorderStroke(1.dp, Color.White.copy(alpha = 0.1f))
  ) {
    Column(
      modifier = Modifier.padding(12.dp),
      verticalArrangement = Arrangement.spacedBy(10.dp)
    ) {
      Text(
        text = "Mobile Group Dance (2-3 Dancers)",
        color = TextPrimary,
        fontSize = 13.sp,
        fontWeight = FontWeight.Bold
      )

      Text("Squad Count", color = TextMuted, fontSize = 12.sp)
      FlowRow(
        horizontalArrangement = Arrangement.spacedBy(8.dp),
        verticalArrangement = Arrangement.spacedBy(6.dp)
      ) {
        listOf(2 to "2 Dancers", 3 to "3 Dancers").forEach { (count, label) ->
          FilterChip(
            selected = squadCount == count,
            onClick = { onSelectSquadCount(count) },
            label = { Text(label, fontSize = 11.5.sp) },
            modifier = Modifier
              .defaultMinSize(minHeight = 48.dp)
              .semantics { contentDescription = "Select $label squad size" },
            colors = FilterChipDefaults.filterChipColors(
              selectedContainerColor = RoyalBlue,
              selectedLabelColor = Color.White
            )
          )
        }
      }

      Text("Formation", color = TextMuted, fontSize = 12.sp)
      FlowRow(
        horizontalArrangement = Arrangement.spacedBy(8.dp),
        verticalArrangement = Arrangement.spacedBy(6.dp)
      ) {
        listOf("Duo" to "Duo", "Triangle" to "Triangle", "VShape" to "V-Shape").forEach { (id, label) ->
          FilterChip(
            selected = activeFormation == id,
            onClick = { onSelectFormation(id) },
            label = { Text(label, fontSize = 11.5.sp) },
            modifier = Modifier
              .defaultMinSize(minHeight = 48.dp)
              .semantics { contentDescription = "Select $label group formation" },
            colors = FilterChipDefaults.filterChipColors(
              selectedContainerColor = RoyalBlue,
              selectedLabelColor = Color.White
            )
          )
        }
      }

      Text("Sync Pattern", color = TextMuted, fontSize = 12.sp)
      FlowRow(
        horizontalArrangement = Arrangement.spacedBy(8.dp),
        verticalArrangement = Arrangement.spacedBy(6.dp)
      ) {
        listOf(
          "Unison" to "Unison",
          "Mirror" to "Mirror",
          "CanonWave" to "Canon Wave"
        ).forEach { (id, label) ->
          FilterChip(
            selected = activeSyncPattern == id,
            onClick = { onSelectSyncPattern(id) },
            label = { Text(label, fontSize = 11.5.sp) },
            modifier = Modifier
              .defaultMinSize(minHeight = 48.dp)
              .semantics { contentDescription = "Select $label sync pattern" },
            colors = FilterChipDefaults.filterChipColors(
              selectedContainerColor = RoyalBlue,
              selectedLabelColor = Color.White
            )
          )
        }
      }

      ProportionSliderRow(
        label = "Canon Beat Lag",
        value = cfg.canonBeatLag.coerceIn(0f, 2f),
        valueRange = 0f..2f,
        onValueChange = onCanonBeatLagChanged
      )

      Button(
        onClick = if (state.isGroupDanceActive) onStopGroupDance else onStartGroupDance,
        colors = ButtonDefaults.buttonColors(
          containerColor = if (state.isGroupDanceActive) MaterialTheme.colorScheme.error else RoyalBlue
        ),
        modifier = Modifier
          .fillMaxWidth()
          .defaultMinSize(minHeight = 48.dp)
          .semantics {
            contentDescription = if (state.isGroupDanceActive) "Stop Group Dance" else "Start Group Dance"
          }
      ) {
        Icon(
          imageVector = if (state.isGroupDanceActive) Icons.Default.Stop else Icons.Default.PlayArrow,
          contentDescription = null,
          modifier = Modifier.size(18.dp)
        )
        Spacer(modifier = Modifier.width(8.dp))
        Text(
          text = if (state.isGroupDanceActive) "Stop Group Dance" else "Start Group Dance",
          fontSize = 12.5.sp,
          fontWeight = FontWeight.SemiBold
        )
      }
    }
  }

  StudioLiveConcertRemoteCard(
    concertState = liveConcertState,
    onSendCommand = onSendConcertCommand,
    onPollStatus = onPollConcertStatus
  )
}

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
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.Forum
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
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
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.joyfulpascal.companion.data.SocraticDebateState
import com.joyfulpascal.companion.ui.main.SocraticDebateDelegate
import com.joyfulpascal.companion.ui.main.SocraticDebateUiState
import com.joyfulpascal.companion.ui.theme.GlassCardBg
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.RoyalBlue
import com.joyfulpascal.companion.ui.theme.TextMuted
import com.joyfulpascal.companion.ui.theme.TextPrimary

/**
 * Roadmap #5 (C1): Socratic Chalkboard Debate Team launcher card embedded inside Tab 6
 * (Study Coach) so Android's 3-mode 9-tab studio workspace stays strictly within tabs 0..8.
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun SocraticDebateLauncherCard(
  debateState: SocraticDebateUiState,
  onSelectPartnerPreset: (String) -> Unit,
  onToggleBoardVisible: (Boolean) -> Unit,
  onStartDebate: (String) -> Unit,
  onResumeLiveDebate: () -> Unit,
  onDeleteTakeaway: (String) -> Unit
) {
  var topicDraft by rememberSaveable { mutableStateOf("") }
  var showAllTakeaways by rememberSaveable { mutableStateOf(false) }
  val activeTakeaways = debateState.persisted.savedTakeaways.filterNot { it.deleted }

  Surface(
    color = GlassCardBg,
    shape = RoundedCornerShape(14.dp),
    border = BorderStroke(1.dp, MintAccent.copy(alpha = 0.32f))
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
          horizontalArrangement = Arrangement.spacedBy(6.dp),
          modifier = Modifier.weight(1f)
        ) {
          Icon(Icons.Default.Forum, contentDescription = null, tint = MintAccent, modifier = Modifier.size(18.dp))
          Column {
            Text("Socratic Chalkboard Debate", color = TextPrimary, fontSize = 13.sp, fontWeight = FontWeight.Bold)
            Text(
              "Miyuki (PRO) vs ${debateState.partner.shortName} (CON)",
              color = MintAccent,
              fontSize = 11.sp,
              maxLines = 1,
              overflow = TextOverflow.Ellipsis
            )
          }
        }
        Surface(
          color = Color(0xFF0F172A),
          shape = RoundedCornerShape(999.dp),
          border = BorderStroke(1.dp, MintAccent.copy(alpha = 0.5f))
        ) {
          Text(
            text = "Done: ${debateState.persisted.completedDebatesCount}",
            color = MintAccent,
            fontSize = 10.5.sp,
            fontWeight = FontWeight.Bold,
            modifier = Modifier.padding(horizontal = 8.dp, vertical = 3.dp)
          )
        }
      }

      Text("Co-Debater Archetype", color = TextMuted, fontSize = 11.sp, fontWeight = FontWeight.SemiBold)
      FlowRow(
        horizontalArrangement = Arrangement.spacedBy(6.dp),
        verticalArrangement = Arrangement.spacedBy(4.dp)
      ) {
        SocraticDebateDelegate.PARTNER_ARCHETYPES.forEach { preset ->
          val selected = debateState.persisted.activePartnerPresetId.equals(preset.presetId, ignoreCase = true)
          FilterChip(
            selected = selected,
            onClick = { onSelectPartnerPreset(preset.presetId) },
            label = {
              Text(
                text = when (preset.presetId) {
                  "SemiRealProfessor" -> "Prof. Aria (PBR)"
                  "RosterPartner" -> "Roster Co-Host"
                  else -> "Hana (Anime)"
                },
                fontSize = 11.sp
              )
            },
            modifier = Modifier
              .defaultMinSize(minHeight = 48.dp)
              .semantics { contentDescription = "Select debate partner ${preset.displayName}" },
            colors = FilterChipDefaults.filterChipColors(
              selectedContainerColor = RoyalBlue,
              selectedLabelColor = Color.White,
              containerColor = Color(0xFF172544),
              labelColor = TextPrimary
            )
          )
        }
      }

      Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically
      ) {
        Text("Show 3D Holo-Chalk Board", color = TextPrimary, fontSize = 12.sp)
        Switch(
          checked = debateState.persisted.boardVisibleOnDesk,
          onCheckedChange = onToggleBoardVisible,
          modifier = Modifier.semantics { contentDescription = "Toggle 3D Holo-Chalk Board visibility" },
          colors = SwitchDefaults.colors(checkedThumbColor = MintAccent)
        )
      }

      OutlinedTextField(
        value = topicDraft,
        onValueChange = { topicDraft = it.take(140) },
        placeholder = { Text("Topic (blank = auto from Study Vault / built-in)", fontSize = 11.5.sp) },
        singleLine = true,
        modifier = Modifier.fillMaxWidth()
      )

      Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.spacedBy(8.dp)
      ) {
        Button(
          onClick = { onStartDebate(topicDraft) },
          enabled = !debateState.isGenerating,
          colors = ButtonDefaults.buttonColors(containerColor = RoyalBlue),
          modifier = Modifier
            .weight(1f)
            .defaultMinSize(minHeight = 48.dp)
            .semantics { contentDescription = "Start Socratic Chalkboard Debate" }
        ) {
          Icon(Icons.Default.PlayArrow, contentDescription = null, modifier = Modifier.size(17.dp))
          Spacer(modifier = Modifier.width(6.dp))
          Text(
            text = if (debateState.isActive) "New Debate" else "Start Debate",
            fontSize = 12.sp,
            fontWeight = FontWeight.SemiBold
          )
        }

        if (debateState.isActive) {
          OutlinedButton(
            onClick = onResumeLiveDebate,
            contentPadding = PaddingValues(horizontal = 12.dp, vertical = 6.dp),
            modifier = Modifier
              .defaultMinSize(minHeight = 48.dp)
              .semantics { contentDescription = "View active Socratic debate stage card" }
          ) {
            Text("View Live", color = MintAccent, fontSize = 11.5.sp, fontWeight = FontWeight.Bold)
          }
        }
      }

      if (activeTakeaways.isNotEmpty()) {
        Row(
          modifier = Modifier.fillMaxWidth(),
          horizontalArrangement = Arrangement.SpaceBetween,
          verticalAlignment = Alignment.CenterVertically
        ) {
          Text(
            "Saved Takeaways (${activeTakeaways.size}/${SocraticDebateState.MAX_SAVED_TAKEAWAYS})",
            color = TextMuted,
            fontSize = 11.sp,
            fontWeight = FontWeight.SemiBold
          )
          if (activeTakeaways.size > 4) {
            OutlinedButton(
              onClick = { showAllTakeaways = !showAllTakeaways },
              contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp),
              modifier = Modifier
                .defaultMinSize(minHeight = 48.dp)
                .semantics { contentDescription = if (showAllTakeaways) "Show fewer saved takeaways" else "Show all saved takeaways" }
            ) {
              Text(
                text = if (showAllTakeaways) "Show Less" else "Show All (${activeTakeaways.size})",
                color = MintAccent,
                fontSize = 11.sp
              )
            }
          }
        }
        val visibleTakeaways = if (showAllTakeaways) activeTakeaways else activeTakeaways.take(4)
        visibleTakeaways.forEach { tk ->
          Surface(
            color = Color(0xFF0F172A),
            shape = RoundedCornerShape(10.dp),
            border = BorderStroke(1.dp, Color.White.copy(alpha = 0.08f))
          ) {
            Row(
              modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 10.dp, vertical = 7.dp),
              horizontalArrangement = Arrangement.SpaceBetween,
              verticalAlignment = Alignment.CenterVertically
            ) {
              Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                Text(
                  text = tk.topic,
                  color = TextPrimary,
                  fontSize = 11.5.sp,
                  fontWeight = FontWeight.SemiBold,
                  maxLines = 1,
                  overflow = TextOverflow.Ellipsis
                )
                if (tk.synthesis.isNotBlank()) {
                  Text(
                    text = tk.synthesis,
                    color = MintAccent.copy(alpha = 0.9f),
                    fontSize = 10.5.sp,
                    maxLines = 2,
                    overflow = TextOverflow.Ellipsis
                  )
                }
                val firstCite = tk.citations.firstOrNull()
                if (!firstCite.isNullOrBlank()) {
                  Text(firstCite, color = TextMuted, fontSize = 10.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                }
              }
              IconButton(
                onClick = { onDeleteTakeaway(tk.takeawayId) },
                modifier = Modifier.size(48.dp)
              ) {
                Icon(
                  Icons.Default.Delete,
                  contentDescription = "Delete takeaway ${tk.topic}",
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

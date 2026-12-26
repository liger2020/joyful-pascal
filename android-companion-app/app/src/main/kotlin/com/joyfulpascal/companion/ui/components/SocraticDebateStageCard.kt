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
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Close
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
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
import com.joyfulpascal.companion.ui.main.SocraticDebateUiState
import com.joyfulpascal.companion.ui.theme.GlassBg
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.RoyalBlue
import com.joyfulpascal.companion.ui.theme.TextMuted
import com.joyfulpascal.companion.ui.theme.TextPrimary

/**
 * Roadmap #5 (C1): Compact translucent floating A2UI stage card rendered over the live
 * 3D viewport during an active Socratic Chalkboard Debate.
 * Mutually exclusive with the chat overlay, height-bounded & scrollable for IME safety,
 * with >= 48dp accessible touch targets for every interactive action.
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun SocraticDebateStageCard(
  debateState: SocraticDebateUiState,
  onNextRound: () -> Unit,
  onChallengeClaim: (String) -> Unit,
  onAskProof: () -> Unit,
  onVoteWinner: (String) -> Unit,
  onExportFsrs: () -> Unit,
  onSaveTakeaway: () -> Unit,
  onClose: () -> Unit,
  modifier: Modifier = Modifier
) {
  var showChallengeInput by rememberSaveable { mutableStateOf(false) }
  var challengeDraft by rememberSaveable { mutableStateOf("") }

  val proLatest = debateState.proBullets.lastOrNull().orEmpty()
  val conLatest = debateState.conBullets.lastOrNull().orEmpty()
  val goldCite = Color(0xFFFCD34D)
  val proColor = Color(0xFF5CD6F2)
  val conColor = Color(0xFF34D399)

  Surface(
    color = GlassBg.copy(alpha = 0.92f),
    shape = RoundedCornerShape(16.dp),
    border = BorderStroke(1.dp, MintAccent.copy(alpha = 0.55f)),
    modifier = modifier
      .fillMaxWidth()
      .heightIn(max = 336.dp)
  ) {
    Column(
      modifier = Modifier
        .verticalScroll(rememberScrollState())
        .padding(horizontal = 12.dp, vertical = 10.dp),
      verticalArrangement = Arrangement.spacedBy(8.dp)
    ) {
      Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically
      ) {
        Column(modifier = Modifier.weight(1f)) {
          Text(
            text = debateState.topic.ifBlank { "Socratic Debate" },
            color = TextPrimary,
            fontSize = 12.5.sp,
            fontWeight = FontWeight.Bold,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis
          )
          Text(
            text = "R${maxOf(1, debateState.roundIndex)}/${debateState.maxRounds} • Miyuki vs ${debateState.partner.shortName}" +
              if (debateState.isGenerating) " • Generating..." else "",
            color = MintAccent,
            fontSize = 10.5.sp,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis
          )
        }
        IconButton(
          onClick = onClose,
          modifier = Modifier.size(48.dp)
        ) {
          Icon(
            Icons.Default.Close,
            contentDescription = "Close Socratic Debate",
            tint = TextMuted,
            modifier = Modifier.size(20.dp)
          )
        }
      }

      if (proLatest.isNotBlank() || conLatest.isNotBlank()) {
        Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
          if (proLatest.isNotBlank()) {
            Text(
              text = "[PRO] Miyuki: $proLatest",
              color = proColor,
              fontSize = 11.sp,
              lineHeight = 14.5.sp,
              maxLines = 2,
              overflow = TextOverflow.Ellipsis
            )
          }
          if (conLatest.isNotBlank()) {
            Text(
              text = "[CON] ${debateState.partner.shortName}: $conLatest",
              color = conColor,
              fontSize = 11.sp,
              lineHeight = 14.5.sp,
              maxLines = 2,
              overflow = TextOverflow.Ellipsis
            )
          }
        }
      }

      if (debateState.activeCitation.isNotBlank()) {
        Surface(
          color = Color(0xFF0E172A),
          shape = RoundedCornerShape(8.dp),
          border = BorderStroke(1.dp, goldCite.copy(alpha = 0.45f))
        ) {
          Text(
            text = "Evidence: ${debateState.activeCitation}",
            color = goldCite,
            fontSize = 10.5.sp,
            fontWeight = FontWeight.SemiBold,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
            modifier = Modifier.padding(horizontal = 8.dp, vertical = 4.dp)
          )
        }
      }

      if (debateState.synthesisText.isNotBlank()) {
        Text(
          text = "[SYN] ${debateState.synthesisText}",
          color = goldCite,
          fontSize = 11.sp,
          lineHeight = 14.5.sp,
          maxLines = 2,
          overflow = TextOverflow.Ellipsis
        )
      }

      if (showChallengeInput) {
        Row(
          modifier = Modifier.fillMaxWidth(),
          horizontalArrangement = Arrangement.spacedBy(6.dp),
          verticalAlignment = Alignment.CenterVertically
        ) {
          OutlinedTextField(
            value = challengeDraft,
            onValueChange = { challengeDraft = it.take(240) },
            placeholder = { Text("Enter counter-example or challenge...", fontSize = 11.sp) },
            singleLine = true,
            modifier = Modifier.weight(1f)
          )
          Button(
            onClick = {
              onChallengeClaim(challengeDraft)
              challengeDraft = ""
              showChallengeInput = false
            },
            enabled = !debateState.isGenerating,
            colors = ButtonDefaults.buttonColors(containerColor = RoyalBlue),
            contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp),
            modifier = Modifier
              .defaultMinSize(minHeight = 48.dp)
              .semantics { contentDescription = "Send debate claim challenge" }
          ) {
            Text("Send", fontSize = 11.sp, color = Color.White)
          }
        }
      }

      FlowRow(
        horizontalArrangement = Arrangement.spacedBy(6.dp),
        verticalArrangement = Arrangement.spacedBy(6.dp)
      ) {
        if (debateState.roundIndex < debateState.maxRounds) {
          Button(
            onClick = onNextRound,
            enabled = !debateState.isGenerating,
            colors = ButtonDefaults.buttonColors(containerColor = RoyalBlue),
            contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp),
            modifier = Modifier
              .defaultMinSize(minHeight = 48.dp)
              .semantics { contentDescription = "Advance to next Socratic debate round" }
          ) {
            Text("Next Round", fontSize = 11.sp, color = Color.White, fontWeight = FontWeight.SemiBold)
          }
        }

        OutlinedButton(
          onClick = { showChallengeInput = !showChallengeInput },
          enabled = !debateState.isGenerating,
          contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp),
          modifier = Modifier
            .defaultMinSize(minHeight = 48.dp)
            .semantics { contentDescription = "Challenge a Socratic debate claim" }
        ) {
          Text("Challenge", fontSize = 11.sp, color = MintAccent)
        }

        OutlinedButton(
          onClick = onAskProof,
          enabled = !debateState.isGenerating,
          contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp),
          modifier = Modifier
            .defaultMinSize(minHeight = 48.dp)
            .semantics { contentDescription = "Ask Miyuki for source proof" }
        ) {
          Text("Ask Proof", fontSize = 11.sp, color = goldCite)
        }

        OutlinedButton(
          onClick = { onVoteWinner("Pro") },
          enabled = !debateState.isGenerating,
          contentPadding = PaddingValues(horizontal = 9.dp, vertical = 4.dp),
          modifier = Modifier
            .defaultMinSize(minHeight = 48.dp)
            .semantics { contentDescription = "Vote Miyuki PRO as debate winner" }
        ) {
          Text("Vote PRO", fontSize = 10.5.sp, color = proColor)
        }

        OutlinedButton(
          onClick = { onVoteWinner("Con") },
          enabled = !debateState.isGenerating,
          contentPadding = PaddingValues(horizontal = 9.dp, vertical = 4.dp),
          modifier = Modifier
            .defaultMinSize(minHeight = 48.dp)
            .semantics { contentDescription = "Vote partner CON as debate winner" }
        ) {
          Text("Vote CON", fontSize = 10.5.sp, color = conColor)
        }

        OutlinedButton(
          onClick = { onVoteWinner("Draw") },
          enabled = !debateState.isGenerating,
          contentPadding = PaddingValues(horizontal = 9.dp, vertical = 4.dp),
          modifier = Modifier
            .defaultMinSize(minHeight = 48.dp)
            .semantics { contentDescription = "Synthesize both sides of the debate" }
        ) {
          Text("Synthesize", fontSize = 10.5.sp, color = TextPrimary)
        }

        OutlinedButton(
          onClick = onExportFsrs,
          enabled = !debateState.isGenerating,
          contentPadding = PaddingValues(horizontal = 9.dp, vertical = 4.dp),
          modifier = Modifier
            .defaultMinSize(minHeight = 48.dp)
            .semantics { contentDescription = "Export Socratic debate to FSRS flashcards" }
        ) {
          Text(
            text = if (debateState.hasExportedFsrs) "FSRS ✓" else "+FSRS",
            fontSize = 10.5.sp,
            color = MintAccent,
            fontWeight = FontWeight.SemiBold
          )
        }

        OutlinedButton(
          onClick = onSaveTakeaway,
          enabled = !debateState.isGenerating,
          contentPadding = PaddingValues(horizontal = 9.dp, vertical = 4.dp),
          modifier = Modifier
            .defaultMinSize(minHeight = 48.dp)
            .semantics { contentDescription = "Save Socratic debate takeaway" }
        ) {
          Text(
            text = if (debateState.hasSavedTakeaway) "Saved ✓" else "Save",
            fontSize = 10.5.sp,
            color = TextPrimary
          )
        }
      }
    }
  }
}

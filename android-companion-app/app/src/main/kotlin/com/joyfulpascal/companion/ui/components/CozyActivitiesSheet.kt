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
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.joyfulpascal.companion.ai.CozyActivitiesUiState
import com.joyfulpascal.companion.ai.RpsMove
import com.joyfulpascal.companion.ui.main.InteractivePlayUiState
import com.joyfulpascal.companion.ui.theme.GlassCardBg
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.RoyalBlue
import com.joyfulpascal.companion.ui.theme.TextMuted
import com.joyfulpascal.companion.ui.theme.TextPrimary
import kotlinx.coroutines.delay

@OptIn(ExperimentalLayoutApi::class)
@Composable
fun CozyActivitiesSheet(
  activityState: CozyActivitiesUiState,
  onSelectActivityTab: (Int) -> Unit,
  onStartTriviaBlitz: () -> Unit,
  onSubmitTriviaAnswer: (String) -> Unit,
  onStartRpsMatch: () -> Unit,
  onPlayRpsMove: (RpsMove) -> Unit,
  onBackToStudio: () -> Unit,
  onTickTriviaSecond: () -> Unit = {},
  interactivePlayState: InteractivePlayUiState = InteractivePlayUiState(),
  isArDeskMode: Boolean = false,
  onSelectToy: (String) -> Unit = {},
  onSelectProp: (String) -> Unit = {},
  onToggleMotionSensors: (Boolean) -> Unit = {},
  onToggleHaptics: (Boolean) -> Unit = {},
  onToggleGestureMirror: (Boolean) -> Unit = {},
  onCancelArWalk: () -> Unit = {},
  onRequestArDeskMode: (Boolean) -> Unit = {}
) {
  LaunchedEffect(activityState.trivia.isActive, activityState.trivia.isComplete) {
    while (activityState.trivia.isActive && !activityState.trivia.isComplete) {
      delay(1_000L)
      onTickTriviaSecond()
    }
  }
  Column(
    modifier = Modifier.fillMaxWidth(),
    verticalArrangement = Arrangement.spacedBy(12.dp)
  ) {
    Row(
      modifier = Modifier.fillMaxWidth(),
      horizontalArrangement = Arrangement.SpaceBetween,
      verticalAlignment = Alignment.CenterVertically
    ) {
      Column(modifier = Modifier.weight(1f)) {
        Text(
          text = "Play Together • Cozy Activities",
          color = MintAccent,
          fontSize = 14.sp,
          fontWeight = FontWeight.Bold
        )
        Text(
          text = "Quick 30–90s Study Trivia Blitz & Rock-Paper-Scissors",
          color = TextMuted,
          fontSize = 11.sp
        )
      }
      OutlinedButton(
        onClick = onBackToStudio,
        contentPadding = PaddingValues(horizontal = 12.dp, vertical = 6.dp),
        modifier = Modifier
          .defaultMinSize(minHeight = 48.dp)
          .semantics { contentDescription = "Return to Studio tabs" }
      ) {
        Text("Back", fontSize = 11.5.sp, color = TextPrimary)
      }
    }

    FlowRow(
      horizontalArrangement = Arrangement.spacedBy(8.dp),
      verticalArrangement = Arrangement.spacedBy(6.dp)
    ) {
      FilterChip(
        selected = activityState.selectedActivityTab == 0,
        onClick = { onSelectActivityTab(0) },
        label = { Text("RAG Trivia Blitz", fontSize = 12.sp) },
        modifier = Modifier
          .defaultMinSize(minHeight = 48.dp)
          .semantics { contentDescription = "Open RAG Study Trivia Blitz" },
        colors = FilterChipDefaults.filterChipColors(
          selectedContainerColor = RoyalBlue,
          selectedLabelColor = Color.White
        )
      )
      FilterChip(
        selected = activityState.selectedActivityTab == 1,
        onClick = { onSelectActivityTab(1) },
        label = { Text("Rock-Paper-Scissors", fontSize = 12.sp) },
        modifier = Modifier
          .defaultMinSize(minHeight = 48.dp)
          .semantics { contentDescription = "Open Rock-Paper-Scissors mini game" },
        colors = FilterChipDefaults.filterChipColors(
          selectedContainerColor = RoyalBlue,
          selectedLabelColor = Color.White
        )
      )
      FilterChip(
        selected = activityState.selectedActivityTab == 2,
        onClick = { onSelectActivityTab(2) },
        label = { Text("Mobile & AR Play", fontSize = 12.sp) },
        modifier = Modifier
          .defaultMinSize(minHeight = 48.dp)
          .semantics { contentDescription = "Open Mobile Toys, Props, Sensors, AR Walk and Gesture Mirror" },
        colors = FilterChipDefaults.filterChipColors(
          selectedContainerColor = RoyalBlue,
          selectedLabelColor = Color.White
        )
      )
    }

    when (activityState.selectedActivityTab) {
      0 -> TriviaBlitzCard(
        state = activityState,
        onStartTriviaBlitz = onStartTriviaBlitz,
        onSubmitTriviaAnswer = onSubmitTriviaAnswer
      )
      1 -> RpsQuickPlayCard(
        state = activityState,
        onStartRpsMatch = onStartRpsMatch,
        onPlayRpsMove = onPlayRpsMove
      )
      else -> InteractivePlayControlsCard(
        playState = interactivePlayState,
        isArDeskMode = isArDeskMode,
        onSelectToy = onSelectToy,
        onSelectProp = onSelectProp,
        onToggleMotionSensors = onToggleMotionSensors,
        onToggleHaptics = onToggleHaptics,
        onToggleGestureMirror = onToggleGestureMirror,
        onCancelArWalk = onCancelArWalk,
        onRequestArDeskMode = onRequestArDeskMode
      )
    }
  }
}

@Composable
private fun TriviaBlitzCard(
  state: CozyActivitiesUiState,
  onStartTriviaBlitz: () -> Unit,
  onSubmitTriviaAnswer: (String) -> Unit
) {
  val trivia = state.trivia
  Surface(
    color = GlassCardBg,
    shape = RoundedCornerShape(14.dp),
    border = BorderStroke(1.dp, MintAccent.copy(alpha = 0.30f)),
    modifier = Modifier.fillMaxWidth()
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
        val qNum = (trivia.currentQuestionIndex + 1).coerceIn(1, trivia.totalQuestions)
        val remMin = trivia.remainingSeconds / 60
        val remSec = trivia.remainingSeconds % 60
        val remLabel = "%d:%02d".format(remMin, remSec)
        Text(
          text = if (trivia.isComplete) {
            "Score: ${trivia.correctCount}/${trivia.totalQuestions} • Max ${trivia.maxStreak}x"
          } else {
            "Q $qNum/${trivia.totalQuestions} • Streak ${trivia.currentStreak}x • $remLabel"
          },
          color = MintAccent,
          fontSize = 12.sp,
          fontWeight = FontWeight.Bold
        )
        Surface(
          color = Color(0xFF0F172A),
          shape = RoundedCornerShape(999.dp),
          border = BorderStroke(1.dp, MintAccent.copy(alpha = 0.45f))
        ) {
          Text(
            text = if (trivia.usedOfflineFallbackDeck) "Cozy Deck" else "RAG Vault",
            color = MintAccent,
            fontSize = 10.5.sp,
            fontWeight = FontWeight.SemiBold,
            modifier = Modifier.padding(horizontal = 8.dp, vertical = 3.dp)
          )
        }
      }

      val card = trivia.currentCard
      Surface(
        color = Color(0xFF0F172A),
        shape = RoundedCornerShape(10.dp),
        border = BorderStroke(1.dp, Color.White.copy(alpha = 0.12f)),
        modifier = Modifier.fillMaxWidth()
      ) {
        Text(
          text = card?.question ?: if (trivia.isComplete) {
            "Blitz Finished! You got ${trivia.correctCount}/${trivia.totalQuestions} right (+${trivia.bondXpAwarded} Bond XP)!"
          } else {
            "Test yourself with a 5-question rapid flashcard blitz using your Study Vault (or Miyuki's Cozy Study Deck offline)."
          },
          color = TextPrimary,
          fontSize = 12.5.sp,
          lineHeight = 18.sp,
          fontWeight = FontWeight.SemiBold,
          modifier = Modifier.padding(12.dp)
        )
      }

      if (card != null) {
        card.options.forEachIndexed { idx, opt ->
          val prefix = ('A'.code + idx).toChar()
          OutlinedButton(
            onClick = { onSubmitTriviaAnswer(opt) },
            contentPadding = PaddingValues(horizontal = 12.dp, vertical = 10.dp),
            modifier = Modifier
              .fillMaxWidth()
              .defaultMinSize(minHeight = 48.dp)
              .semantics { contentDescription = "Answer choice $prefix: $opt" }
          ) {
            Text(
              text = "$prefix. $opt",
              color = TextPrimary,
              fontSize = 12.sp,
              fontWeight = FontWeight.Medium,
              modifier = Modifier.fillMaxWidth()
            )
          }
        }
      }

      Text(
        text = trivia.lastFeedback,
        color = when (trivia.lastAnswerCorrect) {
          true -> MintAccent
          false -> Color(0xFFFBBF24)
          null -> TextMuted
        },
        fontSize = 11.5.sp,
        lineHeight = 16.sp
      )

      Button(
        onClick = onStartTriviaBlitz,
        colors = ButtonDefaults.buttonColors(containerColor = RoyalBlue),
        modifier = Modifier
          .fillMaxWidth()
          .defaultMinSize(minHeight = 48.dp)
          .semantics { contentDescription = "Start 5-question RAG Study Trivia Blitz" }
      ) {
        Text(
          text = if (trivia.isActive && !trivia.isComplete) "Restart 5-Q Blitz" else "Start 5-Q Trivia Blitz",
          fontSize = 12.5.sp,
          fontWeight = FontWeight.SemiBold
        )
      }
    }
  }
}

@Composable
private fun RpsQuickPlayCard(
  state: CozyActivitiesUiState,
  onStartRpsMatch: () -> Unit,
  onPlayRpsMove: (RpsMove) -> Unit
) {
  val rps = state.rps
  Surface(
    color = GlassCardBg,
    shape = RoundedCornerShape(14.dp),
    border = BorderStroke(1.dp, MintAccent.copy(alpha = 0.30f)),
    modifier = Modifier.fillMaxWidth()
  ) {
    Column(
      modifier = Modifier.padding(12.dp),
      verticalArrangement = Arrangement.spacedBy(10.dp)
    ) {
      Text(
        text = "YOU ${rps.userWins}  —  ${rps.miyukiWins} MIYUKI  (Round ${rps.roundNumber})",
        color = TextPrimary,
        fontSize = 14.sp,
        fontWeight = FontWeight.Bold
      )

      Surface(
        color = Color(0xFF0F172A),
        shape = RoundedCornerShape(10.dp),
        border = BorderStroke(1.dp, Color.White.copy(alpha = 0.12f)),
        modifier = Modifier.fillMaxWidth()
      ) {
        Column(
          modifier = Modifier.padding(10.dp),
          verticalArrangement = Arrangement.spacedBy(4.dp)
        ) {
          Text(
            text = rps.lastMiyukiMove?.let { "Miyuki showed: ${it.displayName}" } ?: "Miyuki is ready!",
            color = Color(0xFFF472B6),
            fontSize = 12.sp,
            fontWeight = FontWeight.Bold
          )
          Text(text = rps.statusLine, color = TextPrimary, fontSize = 12.sp)
          Text(text = rps.japaneseReaction, color = TextMuted, fontSize = 11.sp)
        }
      }

      Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.spacedBy(8.dp)
      ) {
        RpsMove.entries.forEach { move ->
          Button(
            onClick = { onPlayRpsMove(move) },
            colors = ButtonDefaults.buttonColors(containerColor = RoyalBlue),
            contentPadding = PaddingValues(horizontal = 8.dp, vertical = 8.dp),
            modifier = Modifier
              .weight(1f)
              .defaultMinSize(minHeight = 48.dp)
              .semantics { contentDescription = "Play ${move.displayName}" }
          ) {
            Text(move.displayName, fontSize = 12.sp, fontWeight = FontWeight.Bold)
          }
        }
      }

      OutlinedButton(
        onClick = onStartRpsMatch,
        modifier = Modifier
          .fillMaxWidth()
          .defaultMinSize(minHeight = 48.dp)
          .semantics { contentDescription = "Start new Best-of-3 Rock-Paper-Scissors match" }
      ) {
        Text("New Best-of-3 Match", color = MintAccent, fontSize = 12.sp, fontWeight = FontWeight.SemiBold)
      }
    }
  }
}

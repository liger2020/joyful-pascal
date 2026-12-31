package com.joyfulpascal.companion.ui.components

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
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
import androidx.compose.material.icons.automirrored.filled.MenuBook
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.Image
import androidx.compose.material.icons.filled.Quiz
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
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
import com.joyfulpascal.companion.ai.FsrsRating
import com.joyfulpascal.companion.ui.main.CompanionUiState
import com.joyfulpascal.companion.ui.main.BilingualTheaterUiState
import com.joyfulpascal.companion.ui.main.SocraticDebateUiState
import com.joyfulpascal.companion.ui.main.StudyVaultUiState
import com.joyfulpascal.companion.ui.theme.GlassCardBg
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.RoyalBlue
import com.joyfulpascal.companion.ui.theme.TextMuted
import com.joyfulpascal.companion.ui.theme.TextPrimary

@OptIn(ExperimentalLayoutApi::class)
@Composable
fun StudioStudyCoachTab(
  state: CompanionUiState,
  onPickStudyImage: () -> Unit,
  onClearStudyImage: () -> Unit,
  onAskImageInChat: (String) -> Unit,
  onImportStudyDoc: () -> Unit,
  onRemoveStudyDoc: (String) -> Unit,
  onToggleRagChatContext: (Boolean) -> Unit,
  onAskRagQuestion: (String) -> Unit,
  onSummarizeRagDoc: (String) -> Unit,
  onGenerateRagQuiz: (String?) -> Unit,
  onRevealRagQuizAnswer: () -> Unit,
  onRecordRagQuizAttempt: (Boolean) -> Unit,
  onRateRagQuizCard: ((FsrsRating) -> Unit)? = null,
  vaultState: StudyVaultUiState? = null,
  onDrillWeakConcept: (String) -> Unit = {},
  debateState: SocraticDebateUiState? = null,
  onSelectDebatePartner: (String) -> Unit = {},
  onToggleDebateBoard: (Boolean) -> Unit = {},
  onStartDebate: (String) -> Unit = {},
  onResumeLiveDebate: () -> Unit = {},
  onDeleteDebateTakeaway: (String) -> Unit = {},
  theaterState: BilingualTheaterUiState? = null,
  onOpenRoleplayTheater: () -> Unit = {},
  onOpenLyricShadowTheater: () -> Unit = {},
  onDrillDueTheaterFsrs: () -> Unit = {}
) {
  val submitFsrsRating: (FsrsRating) -> Unit = onRateRagQuizCard ?: { rating ->
    onRecordRagQuizAttempt(rating != FsrsRating.AGAIN)
  }
  var questionDraft by rememberSaveable { mutableStateOf("") }
  val hasAttachedImage = state.attachedStudyImageBitmap != null || state.attachedStudyImageLabel != null

  // 1. Zero-Disk Screenshot / Photo Vision Q&A Card
  Surface(color = GlassCardBg, shape = RoundedCornerShape(14.dp), border = BorderStroke(1.dp, MintAccent.copy(alpha = 0.28f))) {
    Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
      Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(6.dp), modifier = Modifier.weight(1f)) {
          Icon(Icons.Default.Image, contentDescription = null, tint = MintAccent, modifier = Modifier.size(18.dp))
          Text("Screenshot / Photo Q&A", color = TextPrimary, fontSize = 13.sp, fontWeight = FontWeight.Bold)
        }
        Surface(color = Color(0xFF0F172A), shape = RoundedCornerShape(999.dp), border = BorderStroke(1.dp, MintAccent.copy(alpha = 0.45f))) {
          Text("RAM-only", color = MintAccent, fontSize = 10.5.sp, fontWeight = FontWeight.SemiBold, modifier = Modifier.padding(horizontal = 8.dp, vertical = 3.dp))
        }
      }

      Button(
        onClick = onPickStudyImage,
        colors = ButtonDefaults.buttonColors(containerColor = RoyalBlue),
        modifier = Modifier.fillMaxWidth().defaultMinSize(minHeight = 48.dp).semantics { contentDescription = "Pick Photo or Screenshot in RAM only" }
      ) {
        Icon(Icons.Default.Image, contentDescription = null, modifier = Modifier.size(18.dp))
        Spacer(modifier = Modifier.width(8.dp))
        Text("Pick Photo / Screenshot", fontSize = 12.sp, fontWeight = FontWeight.SemiBold)
      }

      if (hasAttachedImage) {
        Surface(color = Color(0xFF0F172A), shape = RoundedCornerShape(10.dp), border = BorderStroke(1.dp, MintAccent.copy(alpha = 0.5f))) {
          Row(
            modifier = Modifier.fillMaxWidth().padding(horizontal = 10.dp, vertical = 6.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.SpaceBetween
          ) {
            Text(
              text = state.attachedStudyImageLabel ?: "Image attached (RAM-only)",
              color = MintAccent, fontSize = 11.5.sp, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f)
            )
            OutlinedButton(
              onClick = onClearStudyImage,
              contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp),
              modifier = Modifier.defaultMinSize(minHeight = 48.dp).semantics { contentDescription = "Clear attached study image" }
            ) {
              Text("Clear Image", fontSize = 11.sp, color = TextPrimary)
            }
          }
        }
      }

      FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
        FilterChip(
          selected = false,
          onClick = { onAskImageInChat("Explain this screen clearly and concisely.") },
          label = { Text("Explain this screen", fontSize = 11.5.sp) },
          modifier = Modifier.defaultMinSize(minHeight = 48.dp).semantics { contentDescription = "Ask Miyuki to explain this screen in chat" },
          colors = FilterChipDefaults.filterChipColors(containerColor = Color(0xFF172544), labelColor = TextPrimary)
        )
        OutlinedButton(
          onClick = { onAskImageInChat("") },
          contentPadding = PaddingValues(horizontal = 12.dp, vertical = 6.dp),
          modifier = Modifier.defaultMinSize(minHeight = 48.dp).semantics { contentDescription = "Open Chat with attached image" }
        ) {
          Text(if (hasAttachedImage) "Ask in Chat" else "Open Chat", fontSize = 11.5.sp, color = MintAccent)
        }
      }
    }
  }

  // 2. Offline RAG Study Vault Card
  Surface(color = GlassCardBg, shape = RoundedCornerShape(14.dp), border = BorderStroke(1.dp, Color.White.copy(alpha = 0.1f))) {
    Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
      Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(6.dp), modifier = Modifier.weight(1f)) {
          Icon(Icons.AutoMirrored.Filled.MenuBook, contentDescription = null, tint = MintAccent, modifier = Modifier.size(18.dp))
          Column {
            Text("Offline RAG Study Vault", color = TextPrimary, fontSize = 13.sp, fontWeight = FontWeight.Bold)
            Text("Docs: ${state.ragDocuments.size} • Chunks: ${state.ragTotalChunkCount}", color = MintAccent, fontSize = 11.sp)
          }
        }
        OutlinedButton(
          onClick = onImportStudyDoc,
          enabled = !state.isRagBusy,
          contentPadding = PaddingValues(horizontal = 12.dp, vertical = 6.dp),
          modifier = Modifier.defaultMinSize(minHeight = 48.dp).semantics { contentDescription = "Import study document into offline RAG vault" }
        ) {
          Icon(Icons.Default.Add, contentDescription = null, tint = MintAccent, modifier = Modifier.size(16.dp))
          Spacer(modifier = Modifier.width(4.dp))
          Text("+ Import Doc", fontSize = 11.5.sp, color = MintAccent)
        }
      }

      Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
        Text("Use in Chat", color = TextPrimary, fontSize = 12.5.sp)
        Switch(
          checked = state.ragChatContextEnabled,
          onCheckedChange = onToggleRagChatContext,
          modifier = Modifier.semantics { contentDescription = "Use Study Vault context in Chat" },
          colors = SwitchDefaults.colors(checkedThumbColor = MintAccent)
        )
      }

      if (state.ragDocuments.isEmpty()) {
        Text("Import PDF, Markdown, Text, or code notes (<= 16 MB) to index 100% locally.", color = TextMuted, fontSize = 11.5.sp)
      } else {
        state.ragDocuments.forEach { doc ->
          Surface(color = Color(0xFF0F172A), shape = RoundedCornerShape(10.dp), border = BorderStroke(1.dp, Color.White.copy(alpha = 0.08f))) {
            Column(modifier = Modifier.fillMaxWidth().padding(10.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
              Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
                Column(modifier = Modifier.weight(1f)) {
                  Text(doc.fileName, color = TextPrimary, fontSize = 12.5.sp, fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis)
                  Text("${doc.sourceKind.uppercase()} • ${doc.chunks.size} chunks", color = TextMuted, fontSize = 10.5.sp)
                }
                IconButton(onClick = { onRemoveStudyDoc(doc.docId) }, modifier = Modifier.size(48.dp)) {
                  Icon(Icons.Default.Delete, contentDescription = "Delete ${doc.fileName}", tint = TextMuted, modifier = Modifier.size(18.dp))
                }
              }
              FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                OutlinedButton(
                  onClick = { onSummarizeRagDoc(doc.docId) },
                  enabled = !state.isRagBusy,
                  contentPadding = PaddingValues(horizontal = 12.dp, vertical = 6.dp),
                  modifier = Modifier.defaultMinSize(minHeight = 48.dp).semantics { contentDescription = "Summarize ${doc.fileName}" }
                ) { Text("Summary", fontSize = 11.5.sp, color = MintAccent) }
                OutlinedButton(
                  onClick = { onGenerateRagQuiz(doc.docId) },
                  contentPadding = PaddingValues(horizontal = 12.dp, vertical = 6.dp),
                  modifier = Modifier.defaultMinSize(minHeight = 48.dp).semantics { contentDescription = "Quiz me on ${doc.fileName}" }
                ) { Text("Quiz", fontSize = 11.5.sp, color = TextPrimary) }
              }
            }
          }
        }
      }

      if (state.ragRemoteSummaries.isNotEmpty()) {
        Text("Synced from Desktop (re-import file for offline chunks)", color = TextMuted, fontSize = 11.5.sp, fontWeight = FontWeight.SemiBold)
        state.ragRemoteSummaries.forEach { remote ->
          Text("• ${remote.fileName} (${remote.sourceKind.uppercase()} • ${remote.chunkCount} chunks)", color = TextMuted, fontSize = 11.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
      }

      if (vaultState != null) {
        val vs = vaultState.stats
        Surface(color = Color(0xFF0F172A), shape = RoundedCornerShape(10.dp), border = BorderStroke(1.dp, MintAccent.copy(alpha = 0.25f))) {
          Column(modifier = Modifier.fillMaxWidth().padding(10.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
            val storageLabel = if (vs.isEncryptedSqliteVault) "Encrypted SQLite WAL" else "Encrypted Sharded Vault"
            Text(
              "Vault Capacity: ${vs.documentCount}/${vs.maxDocuments} docs • ${vs.totalChunkCount}/${vs.maxTotalChunks} chunks ($storageLabel)",
              color = MintAccent,
              fontSize = 10.5.sp,
              fontWeight = FontWeight.SemiBold
            )
            Text(
              "Hybrid ${vs.vectorBackendLabel} • ${vs.vectorChunkCount} vectors • ${vs.conceptNodeCount} concepts / ${vs.conceptEdgeCount} edges • ${vs.ocrDiagramChunkCount} OCR diagrams",
              color = TextMuted,
              fontSize = 10.sp
            )
            if (!vaultState.lastOcrNote.isNullOrBlank()) {
              Text(vaultState.lastOcrNote, color = Color(0xFFF59E0B), fontSize = 10.sp)
            }
            if (vaultState.weakestConcepts.isNotEmpty()) {
              Text("Concept Knowledge-Graph • Tap to Drill Weakest", color = TextPrimary, fontSize = 11.sp, fontWeight = FontWeight.SemiBold)
              FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                vaultState.weakestConcepts.take(6).forEach { concept ->
                  val pct = (concept.mastery01 * 100f).toInt().coerceIn(0, 100)
                  val chipTint = when {
                    pct < 40 -> MaterialTheme.colorScheme.error
                    pct < 70 -> Color(0xFFF59E0B)
                    else -> MintAccent
                  }
                  FilterChip(
                    selected = false,
                    onClick = { onDrillWeakConcept(concept.conceptId) },
                    label = { Text("${concept.label} $pct%", fontSize = 10.5.sp, maxLines = 1, overflow = TextOverflow.Ellipsis) },
                    border = FilterChipDefaults.filterChipBorder(enabled = true, selected = false, borderColor = chipTint.copy(alpha = 0.65f)),
                    colors = FilterChipDefaults.filterChipColors(containerColor = Color(0xFF172544), labelColor = chipTint),
                    modifier = Modifier.defaultMinSize(minHeight = 40.dp).semantics { contentDescription = "Drill weak concept ${concept.label}" }
                  )
                }
              }
            }
          }
        }
      }
    }
  }

  // 3. Study Q&A & Flashcard Quiz Card
  Surface(color = GlassCardBg, shape = RoundedCornerShape(14.dp), border = BorderStroke(1.dp, Color.White.copy(alpha = 0.1f))) {
    Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
      Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(6.dp), modifier = Modifier.weight(1f)) {
          Icon(Icons.Default.Quiz, contentDescription = null, tint = MintAccent, modifier = Modifier.size(18.dp))
          Text("Study Q&A & Flashcard Quiz", color = TextPrimary, fontSize = 13.sp, fontWeight = FontWeight.Bold)
        }
        val dueAccent = if (state.ragDueCardCount > 0) Color(0xFFF59E0B) else MintAccent
        Surface(color = Color(0xFF0F172A), shape = RoundedCornerShape(999.dp), border = BorderStroke(1.dp, dueAccent.copy(alpha = 0.65f))) {
          Text(
            "Due Today: ${state.ragDueCardCount}",
            color = dueAccent,
            fontSize = 10.5.sp,
            fontWeight = FontWeight.Bold,
            modifier = Modifier.padding(horizontal = 8.dp, vertical = 3.dp)
          )
        }
      }
      Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
        Text("Score: ${state.ragQuizCorrectCount} / ${state.ragQuizTotalCount}", color = MintAccent, fontSize = 11.5.sp, fontWeight = FontWeight.SemiBold)
        if (!state.ragLastFsrsFeedback.isNullOrBlank()) {
          Text(state.ragLastFsrsFeedback, color = TextMuted, fontSize = 10.5.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
      }

      Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
        OutlinedTextField(
          value = questionDraft,
          onValueChange = { questionDraft = it },
          placeholder = { Text("Ask a question across your docs...", fontSize = 12.sp) },
          singleLine = true,
          modifier = Modifier.weight(1f)
        )
        Button(
          onClick = { if (questionDraft.isNotBlank()) onAskRagQuestion(questionDraft) },
          enabled = !state.isRagBusy && questionDraft.isNotBlank(),
          colors = ButtonDefaults.buttonColors(containerColor = RoyalBlue),
          modifier = Modifier.defaultMinSize(minHeight = 48.dp).semantics { contentDescription = "Ask Docs study question" }
        ) { Text("Ask Docs", fontSize = 11.5.sp) }
      }

      if (!state.ragAnswerPreview.isNullOrBlank()) {
        Column(modifier = Modifier.fillMaxWidth().background(Color(0xFF0B1120), RoundedCornerShape(10.dp)).padding(10.dp)) {
          Text(state.ragAnswerPreview, color = TextPrimary, fontSize = 11.5.sp, lineHeight = 16.sp)
        }
      }

      Button(
        onClick = { onGenerateRagQuiz(null) },
        colors = ButtonDefaults.buttonColors(containerColor = Color(0xFF172544)),
        modifier = Modifier.fillMaxWidth().defaultMinSize(minHeight = 48.dp).semantics { contentDescription = "Generate flashcard quiz from study vault" }
      ) { Text("Quiz Me", fontSize = 12.sp, color = MintAccent, fontWeight = FontWeight.SemiBold) }

      state.activeQuizCard?.let { card ->
        Surface(color = Color(0xFF0F172A), shape = RoundedCornerShape(10.dp), border = BorderStroke(1.dp, MintAccent.copy(alpha = 0.4f))) {
          Column(modifier = Modifier.fillMaxWidth().padding(10.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Text(card.question, color = TextPrimary, fontSize = 12.sp, lineHeight = 17.sp)
            Text(card.hint, color = TextMuted, fontSize = 10.5.sp)
            if (state.isQuizAnswerRevealed) {
              Text("Answer: ${card.answer}", color = MintAccent, fontSize = 12.5.sp, fontWeight = FontWeight.Bold)
            }
            FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
              if (!state.isQuizAnswerRevealed) {
                OutlinedButton(
                  onClick = onRevealRagQuizAnswer,
                  modifier = Modifier.defaultMinSize(minHeight = 48.dp).semantics { contentDescription = "Reveal quiz answer" }
                ) { Text("Reveal", fontSize = 11.5.sp, color = MintAccent) }
              }
              OutlinedButton(
                onClick = { submitFsrsRating(FsrsRating.AGAIN) },
                border = BorderStroke(1.dp, MaterialTheme.colorScheme.error.copy(alpha = 0.75f)),
                contentPadding = PaddingValues(horizontal = 12.dp, vertical = 6.dp),
                modifier = Modifier.defaultMinSize(minHeight = 48.dp).semantics { contentDescription = "Rate flashcard Again" }
              ) { Text("Again", fontSize = 11.5.sp, color = MaterialTheme.colorScheme.error, fontWeight = FontWeight.SemiBold) }
              OutlinedButton(
                onClick = { submitFsrsRating(FsrsRating.HARD) },
                border = BorderStroke(1.dp, Color(0xFFF59E0B).copy(alpha = 0.75f)),
                contentPadding = PaddingValues(horizontal = 12.dp, vertical = 6.dp),
                modifier = Modifier.defaultMinSize(minHeight = 48.dp).semantics { contentDescription = "Rate flashcard Hard" }
              ) { Text("Hard", fontSize = 11.5.sp, color = Color(0xFFF59E0B), fontWeight = FontWeight.SemiBold) }
              Button(
                onClick = { submitFsrsRating(FsrsRating.GOOD) },
                colors = ButtonDefaults.buttonColors(containerColor = MintAccent),
                contentPadding = PaddingValues(horizontal = 14.dp, vertical = 6.dp),
                modifier = Modifier.defaultMinSize(minHeight = 48.dp).semantics { contentDescription = "Rate flashcard Good" }
              ) { Text("Good", fontSize = 11.5.sp, color = Color(0xFF081020), fontWeight = FontWeight.Bold) }
              OutlinedButton(
                onClick = { submitFsrsRating(FsrsRating.EASY) },
                border = BorderStroke(1.dp, Color(0xFF38BDF8).copy(alpha = 0.75f)),
                contentPadding = PaddingValues(horizontal = 12.dp, vertical = 6.dp),
                modifier = Modifier.defaultMinSize(minHeight = 48.dp).semantics { contentDescription = "Rate flashcard Easy" }
              ) { Text("Easy", fontSize = 11.5.sp, color = Color(0xFF38BDF8), fontWeight = FontWeight.SemiBold) }
            }
          }
        }
      }
    }
  }

  // 4. Roadmap #5 (C1): Socratic Chalkboard Debate Team Launcher Card
  if (debateState != null) {
    SocraticDebateLauncherCard(
      debateState = debateState,
      onSelectPartnerPreset = onSelectDebatePartner,
      onToggleBoardVisible = onToggleDebateBoard,
      onStartDebate = onStartDebate,
      onResumeLiveDebate = onResumeLiveDebate,
      onDeleteTakeaway = onDeleteDebateTakeaway
    )
  }

  // 5. Roadmap #20 (C9): Bilingual EN-JA Roleplay & Lyric-Shadowing Theater Launcher Card
  if (theaterState != null) {
    BilingualTheaterLauncherCard(
      theaterState = theaterState,
      onOpenRoleplay = onOpenRoleplayTheater,
      onOpenLyricShadow = onOpenLyricShadowTheater,
      onDrillDueFsrs = onDrillDueTheaterFsrs
    )
  }
}

package com.joyfulpascal.companion.ui.components

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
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
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.OutlinedTextFieldDefaults
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.joyfulpascal.companion.ui.main.LivingScrapbookDelegate
import com.joyfulpascal.companion.ui.main.ScrapbookUiState
import com.joyfulpascal.companion.ui.theme.GlassCardBg
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.RoyalBlue
import com.joyfulpascal.companion.ui.theme.TextMuted
import com.joyfulpascal.companion.ui.theme.TextPrimary

@OptIn(ExperimentalLayoutApi::class)
@Composable
fun StudioScrapbookSection(
  scrapbookState: ScrapbookUiState,
  onAutoCurateDraft: () -> Unit,
  onSelectChapter: (String) -> Unit,
  onSaveApproveChapter: (chapterId: String, title: String, summary: String) -> Unit,
  onRedactChapterMemories: (chapterId: String) -> Unit,
  onDeleteChapter: (chapterId: String) -> Unit,
  onFrameChapterPhoto: (chapterId: String) -> Unit,
  onPlayAnniversaryEpisode: (episodeId: String) -> Unit
) {
  val m = scrapbookState.metrics
  val activeChapters = remember(scrapbookState.state.chapters) {
    scrapbookState.state.chapters.filter { !it.deleted }
  }
  val selected = activeChapters.firstOrNull { it.chapterId.equals(scrapbookState.selectedChapterId, ignoreCase = true) }
    ?: activeChapters.firstOrNull()

  var titleDraft by remember(selected?.chapterId) { mutableStateOf(selected?.title.orEmpty()) }
  var summaryDraft by remember(selected?.chapterId) { mutableStateOf(selected?.summary.orEmpty()) }
  LaunchedEffect(selected?.chapterId, selected?.updatedAtUtcMs) {
    titleDraft = selected?.title.orEmpty()
    summaryDraft = selected?.summary.orEmpty()
  }

  Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
    // 1. Summary banner + Curate Draft
    Surface(
      color = Color(0xFF15223B),
      shape = RoundedCornerShape(14.dp),
      border = BorderStroke(1.dp, MintAccent.copy(alpha = 0.45f))
    ) {
      Column(
        modifier = Modifier.padding(12.dp),
        verticalArrangement = Arrangement.spacedBy(6.dp)
      ) {
        Row(
          modifier = Modifier.fillMaxWidth(),
          horizontalArrangement = Arrangement.SpaceBetween,
          verticalAlignment = Alignment.CenterVertically
        ) {
          Text(
            text = "Living Memory Scrapbook",
            color = MintAccent,
            fontSize = 13.5.sp,
            fontWeight = FontWeight.Bold
          )
          Button(
            onClick = onAutoCurateDraft,
            modifier = Modifier.defaultMinSize(minHeight = 36.dp),
            colors = ButtonDefaults.buttonColors(containerColor = RoyalBlue)
          ) {
            Text("+ Curate Draft", fontSize = 11.5.sp)
          }
        }
        val hrs = m.totalFocusMinutes / 60
        val mins = m.totalFocusMinutes % 60
        Text(
          text = "Day ${m.companionDays} • ${hrs}h ${mins}m focused • Bond Lv.${m.bondLevel} (${m.dailyStreakDays}d streak)\n" +
            "Chapters: ${m.activeChapterCount} (${m.approvedChapterCount} approved) • Watched: ${m.watchedEpisodeCount}/4 • Redacted: ${m.redactedMemoryCount}",
          color = TextPrimary,
          fontSize = 11.sp
        )
      }
    }

    // 2. Anniversary Episodes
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
          text = "3D Anniversary Episodes (Voiced Season Finale)",
          color = TextPrimary,
          fontSize = 12.5.sp,
          fontWeight = FontWeight.Bold
        )
        FlowRow(
          horizontalArrangement = Arrangement.spacedBy(8.dp),
          verticalArrangement = Arrangement.spacedBy(6.dp)
        ) {
          scrapbookState.episodeStatuses.forEach { ep ->
            val icon = when {
              ep.isWatched -> "✓"
              ep.isUnlocked -> "▶"
              else -> "🔒"
            }
            FilterChip(
              selected = ep.isUnlocked,
              onClick = { onPlayAnniversaryEpisode(ep.episodeId) },
              label = { Text("$icon ${ep.title}", fontSize = 11.sp) },
              modifier = Modifier.defaultMinSize(minHeight = 44.dp),
              colors = FilterChipDefaults.filterChipColors(
                selectedContainerColor = Color(0xFF1A2D4F),
                selectedLabelColor = MintAccent,
                containerColor = Color(0xFF0E1525),
                labelColor = TextMuted
              )
            )
          }
        }
      }
    }

    // 3. Editable Preview & 1-Click Redaction Card
    Surface(
      color = GlassCardBg,
      shape = RoundedCornerShape(14.dp),
      border = BorderStroke(1.dp, Color.White.copy(alpha = 0.12f))
    ) {
      Column(
        modifier = Modifier.padding(12.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp)
      ) {
        Text(
          text = if (selected != null) {
            "Editable Preview • ${if (selected.approvedForEpisodes) "Approved" else "Draft"} • ${selected.stagePreset}"
          } else {
            "Editable Preview — Tap '+ Curate Draft' to assemble milestones"
          },
          color = MintAccent,
          fontSize = 12.sp,
          fontWeight = FontWeight.SemiBold
        )
        OutlinedTextField(
          value = titleDraft,
          onValueChange = { titleDraft = it.take(96) },
          label = { Text("Chapter Title", fontSize = 11.sp) },
          singleLine = true,
          modifier = Modifier.fillMaxWidth(),
          colors = OutlinedTextFieldDefaults.colors(
            focusedTextColor = TextPrimary,
            unfocusedTextColor = TextPrimary,
            focusedBorderColor = MintAccent,
            unfocusedBorderColor = Color.White.copy(alpha = 0.2f)
          )
        )
        OutlinedTextField(
          value = summaryDraft,
          onValueChange = { summaryDraft = it.take(360) },
          label = { Text("Memory Summary (edit or remove private details)", fontSize = 11.sp) },
          maxLines = 3,
          modifier = Modifier.fillMaxWidth(),
          colors = OutlinedTextFieldDefaults.colors(
            focusedTextColor = TextPrimary,
            unfocusedTextColor = TextPrimary,
            focusedBorderColor = MintAccent,
            unfocusedBorderColor = Color.White.copy(alpha = 0.2f)
          )
        )
        if (selected != null) {
          Text(
            text = "Sources: ${selected.sourceMemoryIds.size} memory ref(s) • Photo: ${selected.sourcePhotoEntryId.ifBlank { "None" }} • ${selected.focusSummary}",
            color = TextMuted,
            fontSize = 10.5.sp
          )
        }
        FlowRow(
          horizontalArrangement = Arrangement.spacedBy(8.dp),
          verticalArrangement = Arrangement.spacedBy(6.dp)
        ) {
          Button(
            onClick = { onSaveApproveChapter(selected?.chapterId.orEmpty(), titleDraft, summaryDraft) },
            colors = ButtonDefaults.buttonColors(containerColor = RoyalBlue)
          ) {
            Text("Save & Approve", fontSize = 11.sp)
          }
          OutlinedButton(
            enabled = selected != null,
            onClick = { selected?.let { onFrameChapterPhoto(it.chapterId) } }
          ) {
            Text("Frame on Wall", fontSize = 11.sp, color = MintAccent)
          }
          Button(
            onClick = { onPlayAnniversaryEpisode(LivingScrapbookDelegate.EPISODE_SEASON_FINALE_ID) },
            colors = ButtonDefaults.buttonColors(containerColor = Color(0xFF284B6E))
          ) {
            Text("Play Season Finale", fontSize = 11.sp)
          }
          OutlinedButton(
            enabled = selected != null,
            onClick = { selected?.let { onRedactChapterMemories(it.chapterId) } }
          ) {
            Text("1-Click Redact", fontSize = 11.sp, color = Color(0xFFF472B6))
          }
          OutlinedButton(
            enabled = selected != null,
            onClick = { selected?.let { onDeleteChapter(it.chapterId) } }
          ) {
            Text("Delete", fontSize = 11.sp, color = Color(0xFFF87171))
          }
        }
        Text(
          text = scrapbookState.statusMessage,
          color = TextMuted,
          fontSize = 10.5.sp
        )
      }
    }

    // 4. Chronological Scrapbook Chapters
    if (activeChapters.isNotEmpty()) {
      Text(
        text = "Scrapbook Timeline (${activeChapters.size})",
        color = TextPrimary,
        fontSize = 12.sp,
        fontWeight = FontWeight.Bold
      )
      activeChapters.forEach { ch ->
        val isSel = ch.chapterId.equals(selected?.chapterId, ignoreCase = true)
        Surface(
          color = if (isSel) Color(0xFF1B2E4E) else GlassCardBg,
          shape = RoundedCornerShape(12.dp),
          border = BorderStroke(1.dp, if (isSel) MintAccent else Color.White.copy(alpha = 0.08f))
        ) {
          Row(
            modifier = Modifier
              .fillMaxWidth()
              .padding(10.dp),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically
          ) {
            Column(modifier = Modifier.weight(1f)) {
              Text(
                text = "[${if (ch.approvedForEpisodes) "✓" else "Draft"}] ${ch.title}",
                color = TextPrimary,
                fontSize = 11.5.sp,
                fontWeight = FontWeight.SemiBold
              )
              Text(
                text = "${ch.stagePreset} • ${ch.sourceMemoryIds.size} mem • ${ch.focusSummary}",
                color = TextMuted,
                fontSize = 10.5.sp
              )
            }
            OutlinedButton(onClick = { onSelectChapter(ch.chapterId) }) {
              Text(if (isSel) "Editing" else "Preview", fontSize = 10.5.sp)
            }
          }
        }
      }
    }
  }
}
